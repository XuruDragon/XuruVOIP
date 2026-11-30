package core

import (
	"crypto/rand"
	"errors"
	"fmt"
	"math/big"
	"os"
	"path/filepath"
	"slices"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
)

var MaxPlayers = 64
var BindIP = "0.0.0.0"
var SpatialAudioEnabled = true
var EnableIntercom = true
var EnableEvaMuting = true
var EnableDiscordBridge = true
var EnableRadioRepeaters = true
var EnableShipPa = true
var EnableAarRecording = false
var DiscordDynamicTracking = false
var DiscordLeaderUsername = ""

// ParseEnvInt parses an integer from the environment
func ParseEnvInt(key string, defaultVal int) int {
	valStr := os.Getenv(key)
	if valStr == "" {
		return defaultVal
	}
	val, err := strconv.Atoi(valStr)
	if err != nil {
		return defaultVal
	}
	return val
}

// ParseEnvFloat parses a float from the environment
func ParseEnvFloat(key string, defaultVal float64) float64 {
	valStr := os.Getenv(key)
	if valStr == "" {
		return defaultVal
	}
	val, err := strconv.ParseFloat(valStr, 64)
	if err != nil {
		return defaultVal
	}
	return val
}

// Config holds the server config values that are not modified at runtime.
// Channels, profiles and the server token live in an immutable snapshot (see Channels, Profiles, ServerToken).
type Config struct {
	DataDir          string
	AdminServerToken string
}

// Global configuration instance
var ServerConfig Config

// configSnapshot holds the runtime-mutable configuration. A published snapshot is never modified.
type configSnapshot struct {
	// channels are persisted; intercoms are runtime-only and never written to the database.
	channels    []string
	intercoms   []string
	listed      []string
	profiles    []string
	serverToken string
	public      bool
}

// Intercom channel limits.
const (
	IntercomPrefix = "Intercom_"
	// MaxIntercomChannels bounds the live intercom channels created from client container IDs.
	MaxIntercomChannels = 256
	// MaxIntercomContainerIDLen bounds the container ID length used to build an intercom channel name.
	MaxIntercomContainerIDLen = 64
)

// IsIntercomChannel reports whether name is reserved for runtime intercom channels.
func IsIntercomChannel(name string) bool {
	return strings.HasPrefix(name, IntercomPrefix)
}

var (
	configSnap atomic.Pointer[configSnapshot]
	// configMu serializes persisted updates so that the database follows the published order.
	configMu sync.Mutex
)

func loadConfigSnapshot() *configSnapshot {
	if s := configSnap.Load(); s != nil {
		return s
	}
	return &configSnapshot{}
}

// Channels returns the channel list sent to clients: persisted channels followed by live intercoms.
// The returned slice must not be modified.
func Channels() []string {
	return loadConfigSnapshot().listed
}

// PersistedChannels returns the channel list stored in the database. The returned slice must not be modified.
func PersistedChannels() []string {
	return loadConfigSnapshot().channels
}

// Profiles returns the current profile list. The returned slice must not be modified.
func Profiles() []string {
	return loadConfigSnapshot().profiles
}

// ServerToken returns the current player server password.
func ServerToken() string {
	return loadConfigSnapshot().serverToken
}

// updateConfig applies edit to a copy of the current snapshot, runs persist on the result and publishes it.
// The edit is retried on a fresh copy when another writer published in between, so edit must have no side effects.
func updateConfig(edit func(next *configSnapshot) error, persist func(next *configSnapshot) error) (*configSnapshot, error) {
	if persist != nil {
		configMu.Lock()
		defer configMu.Unlock()
	}
	for {
		cur := configSnap.Load()
		next := &configSnapshot{}
		if cur != nil {
			*next = *cur
		}
		next.channels = slices.Clone(next.channels)
		next.intercoms = slices.Clone(next.intercoms)
		next.profiles = slices.Clone(next.profiles)
		if err := edit(next); err != nil {
			return nil, err
		}
		// Clipping makes an append by a reader allocate instead of writing into the shared array.
		next.channels = slices.Clip(next.channels)
		next.intercoms = slices.Clip(next.intercoms)
		next.profiles = slices.Clip(next.profiles)
		next.listed = listedChannels(next.channels, next.intercoms)
		if persist != nil {
			if err := persist(next); err != nil {
				return nil, err
			}
		}
		if configSnap.CompareAndSwap(cur, next) {
			return next, nil
		}
	}
}

// listedChannels returns channels followed by the intercoms that are not already listed.
func listedChannels(channels, intercoms []string) []string {
	if len(intercoms) == 0 {
		return channels
	}
	listed := slices.Clone(channels)
	for _, name := range intercoms {
		if !slices.Contains(channels, name) {
			listed = append(listed, name)
		}
	}
	return slices.Clip(listed)
}

// UpdateChannels edits, persists and publishes the persisted channel list, and returns the list sent to clients.
func UpdateChannels(edit func(channels []string) ([]string, error)) ([]string, error) {
	snap, err := updateConfig(func(next *configSnapshot) error {
		list, err := edit(next.channels)
		next.channels = list
		return err
	}, func(next *configSnapshot) error {
		return dbReplaceChannels(next.channels)
	})
	if err != nil {
		return nil, err
	}
	return snap.listed, nil
}

// UpdateProfiles applies edit to a private copy of the profile list, persists the result and publishes it.
func UpdateProfiles(edit func(profiles []string) ([]string, error)) ([]string, error) {
	snap, err := updateConfig(func(next *configSnapshot) error {
		list, err := edit(next.profiles)
		next.profiles = list
		return err
	}, func(next *configSnapshot) error {
		return dbReplaceProfiles(next.profiles)
	})
	if err != nil {
		return nil, err
	}
	return snap.profiles, nil
}

// addIntercomChannel publishes a runtime intercom channel; listed is false when MaxIntercomChannels is reached.
func addIntercomChannel(name string) (channels []string, added, listed bool) {
	snap, _ := updateConfig(func(next *configSnapshot) error {
		added, listed = false, true
		switch {
		case slices.Contains(next.channels, name) || slices.Contains(next.intercoms, name):
		case len(next.intercoms) >= MaxIntercomChannels:
			listed = false
		default:
			next.intercoms = append(next.intercoms, name)
			added = true
		}
		return nil
	}, nil)
	return snap.listed, added, listed
}

// removeIntercomChannel removes the runtime intercom channel name and returns the listed channels.
func removeIntercomChannel(name string) []string {
	snap, _ := updateConfig(func(next *configSnapshot) error {
		next.intercoms = slices.DeleteFunc(next.intercoms, func(c string) bool { return c == name })
		return nil
	}, nil)
	return snap.listed
}

// intercomExists reports whether name is a live runtime intercom channel.
func intercomExists(name string) bool {
	return slices.Contains(loadConfigSnapshot().intercoms, name)
}

// IsPublicServer reports whether players may join without the server password.
func IsPublicServer() bool {
	return loadConfigSnapshot().public
}

var VerboseLogs int = 1

// ResolveDataDir returns the directory where runtime data is stored
func ResolveDataDir() string {
	dir := os.Getenv("XURUVOIP_DATA_DIR")
	if dir != "" {
		_ = os.MkdirAll(dir, 0755)
		return dir
	}
	return "."
}

// GenerateRandomString generates a secure random alphanumeric string
func GenerateRandomString(length int) string {
	const alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"
	result := make([]byte, length)
	for i := 0; i < length; i++ {
		num, err := rand.Int(rand.Reader, big.NewInt(int64(len(alphabet))))
		if err != nil {
			result[i] = alphabet[0]
			continue
		}
		result[i] = alphabet[num.Int64()]
	}
	return string(result)
}

// LoadOrCreateConfig loads the server configurations from the SQLite database
func LoadOrCreateConfig() error {
	LoadEnv()
	dataDir := ResolveDataDir()
	ServerConfig.DataDir = dataDir

	// 1. Initialize SQLite Database (and run migrations / import old files)
	if err := InitDB(); err != nil {
		return err
	}

	// 2. Load settings solely from Env (delete legacy DB settings)
	_, _ = db.Exec("DELETE FROM settings WHERE key = 'server_token'")

	envServerPassword := os.Getenv("XURUVOIP_SERVER_PASSWORD")
	if envServerPassword == "" {
		envServerPassword = GenerateRandomString(32)
		_ = os.Setenv("XURUVOIP_SERVER_PASSWORD", envServerPassword)
		UpdateEnvFile("XURUVOIP_SERVER_PASSWORD", envServerPassword)
	}

	envAdminServerPassword := os.Getenv("XURUVOIP_ADMIN_SERVER_PASSWORD")
	if envAdminServerPassword == "" {
		envAdminServerPassword = GenerateRandomString(32)
		_ = os.Setenv("XURUVOIP_ADMIN_SERVER_PASSWORD", envAdminServerPassword)
		UpdateEnvFile("XURUVOIP_ADMIN_SERVER_PASSWORD", envAdminServerPassword)
	}
	ServerConfig.AdminServerToken = envAdminServerPassword

	publicServerStr := os.Getenv("XURUVOIP_PUBLIC_SERVER")
	if publicServerStr == "" {
		publicServerStr = "0"
		_ = os.Setenv("XURUVOIP_PUBLIC_SERVER", publicServerStr)
		UpdateEnvFile("XURUVOIP_PUBLIC_SERVER", publicServerStr)
	}
	public := publicServerStr == "1" || strings.ToLower(publicServerStr) == "true"
	_, _ = updateConfig(func(next *configSnapshot) error {
		next.serverToken = envServerPassword
		next.public = public
		return nil
	}, nil)

	verboseLogsStr := os.Getenv("XURUVOIP_VERBOSE_LOGS")
	if verboseLogsStr == "" {
		verboseLogsStr = "1"
		_ = os.Setenv("XURUVOIP_VERBOSE_LOGS", verboseLogsStr)
		UpdateEnvFile("XURUVOIP_VERBOSE_LOGS", verboseLogsStr)
	}
	VerboseLogs = ParseEnvInt("XURUVOIP_VERBOSE_LOGS", 1)

	MaxPlayers = ParseEnvInt("XURUVOIP_MAX_PLAYERS", 64)
	BindIP = strings.TrimSpace(os.Getenv("XURUVOIP_SERVER_IP"))
	if BindIP == "" {
		BindIP = "0.0.0.0"
	}

	spatialAudioStr := os.Getenv("XURUVOIP_SPATIAL_AUDIO")
	if spatialAudioStr == "" {
		spatialAudioStr = "1"
		_ = os.Setenv("XURUVOIP_SPATIAL_AUDIO", spatialAudioStr)
		UpdateEnvFile("XURUVOIP_SPATIAL_AUDIO", spatialAudioStr)
	}
	SpatialAudioEnabled = spatialAudioStr == "1" || strings.ToLower(spatialAudioStr) == "true"

	enableIntercomStr := os.Getenv("XURUVOIP_ENABLE_INTERCOM")
	if enableIntercomStr == "" {
		enableIntercomStr = "1"
		_ = os.Setenv("XURUVOIP_ENABLE_INTERCOM", enableIntercomStr)
		UpdateEnvFile("XURUVOIP_ENABLE_INTERCOM", enableIntercomStr)
	}
	EnableIntercom = enableIntercomStr == "1" || strings.ToLower(enableIntercomStr) == "true"

	enableEvaMutingStr := os.Getenv("XURUVOIP_ENABLE_EVA_MUTING")
	if enableEvaMutingStr == "" {
		enableEvaMutingStr = "1"
		_ = os.Setenv("XURUVOIP_ENABLE_EVA_MUTING", enableEvaMutingStr)
		UpdateEnvFile("XURUVOIP_ENABLE_EVA_MUTING", enableEvaMutingStr)
	}
	EnableEvaMuting = enableEvaMutingStr == "1" || strings.ToLower(enableEvaMutingStr) == "true"

	enableDiscordBridgeStr := os.Getenv("XURUVOIP_ENABLE_DISCORD_BRIDGE")
	if enableDiscordBridgeStr == "" {
		enableDiscordBridgeStr = "1"
		_ = os.Setenv("XURUVOIP_ENABLE_DISCORD_BRIDGE", enableDiscordBridgeStr)
		UpdateEnvFile("XURUVOIP_ENABLE_DISCORD_BRIDGE", enableDiscordBridgeStr)
	}
	EnableDiscordBridge = enableDiscordBridgeStr == "1" || strings.ToLower(enableDiscordBridgeStr) == "true"

	enableRadioRepeatersStr := os.Getenv("XURUVOIP_ENABLE_RADIO_REPEATERS")
	if enableRadioRepeatersStr == "" {
		enableRadioRepeatersStr = "1"
		_ = os.Setenv("XURUVOIP_ENABLE_RADIO_REPEATERS", enableRadioRepeatersStr)
		UpdateEnvFile("XURUVOIP_ENABLE_RADIO_REPEATERS", enableRadioRepeatersStr)
	}
	EnableRadioRepeaters = enableRadioRepeatersStr == "1" || strings.ToLower(enableRadioRepeatersStr) == "true"

	enableShipPaStr := os.Getenv("XURUVOIP_ENABLE_SHIP_PA")
	if enableShipPaStr == "" {
		enableShipPaStr = "1"
		_ = os.Setenv("XURUVOIP_ENABLE_SHIP_PA", enableShipPaStr)
		UpdateEnvFile("XURUVOIP_ENABLE_SHIP_PA", enableShipPaStr)
	}
	EnableShipPa = enableShipPaStr == "1" || strings.ToLower(enableShipPaStr) == "true"

	enableAarRecordingStr := os.Getenv("XURUVOIP_ENABLE_AAR_RECORDING")
	if enableAarRecordingStr == "" {
		enableAarRecordingStr = "0"
		_ = os.Setenv("XURUVOIP_ENABLE_AAR_RECORDING", enableAarRecordingStr)
		UpdateEnvFile("XURUVOIP_ENABLE_AAR_RECORDING", enableAarRecordingStr)
	}
	EnableAarRecording = enableAarRecordingStr == "1" || strings.ToLower(enableAarRecordingStr) == "true"

	discordDynamicTrackingStr := os.Getenv("XURUVOIP_DISCORD_DYNAMIC_TRACKING")
	if discordDynamicTrackingStr == "" {
		discordDynamicTrackingStr = "0"
		_ = os.Setenv("XURUVOIP_DISCORD_DYNAMIC_TRACKING", discordDynamicTrackingStr)
		UpdateEnvFile("XURUVOIP_DISCORD_DYNAMIC_TRACKING", discordDynamicTrackingStr)
	}
	DiscordDynamicTracking = discordDynamicTrackingStr == "1" || strings.ToLower(discordDynamicTrackingStr) == "true"

	DiscordLeaderUsername = os.Getenv("XURUVOIP_DISCORD_LEADER_USERNAME")

	// 3. Load Channels
	chList, err := DBGetChannels()
	if err != nil {
		return err
	}
	// Older versions could persist intercom channels: they are runtime-only and dropped here.
	persisted := slices.DeleteFunc(slices.Clone(chList), IsIntercomChannel)
	if len(persisted) != len(chList) {
		_ = dbReplaceChannels(persisted)
	}
	chList = persisted
	if len(chList) == 0 {
		chList = []string{"General"}
		_ = DBSaveChannel("General")
	}
	_, _ = updateConfig(func(next *configSnapshot) error {
		next.channels = chList
		return nil
	}, nil)

	// 4. Load Profiles
	prList, err := DBGetProfiles()
	if err != nil {
		return err
	}
	_, _ = updateConfig(func(next *configSnapshot) error {
		next.profiles = prList
		return nil
	}, nil)

	return nil
}

// SetServerPassword changes the player password; an empty one persists XURUVOIP_PUBLIC_SERVER=1 and keeps the stored password.
func SetServerPassword(pwd string) error {
	pwd = strings.TrimSpace(pwd)
	_, err := updateConfig(func(next *configSnapshot) error {
		next.serverToken = pwd
		next.public = pwd == ""
		return nil
	}, func(next *configSnapshot) error {
		public := "1"
		if !next.public {
			public = "0"
			_ = os.Setenv("XURUVOIP_SERVER_PASSWORD", next.serverToken)
			UpdateEnvFile("XURUVOIP_SERVER_PASSWORD", next.serverToken)
		}
		_ = os.Setenv("XURUVOIP_PUBLIC_SERVER", public)
		UpdateEnvFile("XURUVOIP_PUBLIC_SERVER", public)
		return nil
	})
	return err
}

// SetAdminToken changes the password of the default admin account (legacy endpoint adapter)
func SetAdminToken(pwd string) error {
	pwd = strings.TrimSpace(pwd)
	if pwd == "" {
		return errors.New("empty admin password")
	}
	return DBChangeAdminPassword("admin", pwd)
}

// SaveChannels persists channels as the channel list and publishes it
func SaveChannels(channels []string) error {
	_, err := UpdateChannels(func([]string) ([]string, error) {
		return slices.Clone(channels), nil
	})
	return err
}

// SaveProfiles persists profiles as the profile list and publishes it
func SaveProfiles(profiles []string) error {
	_, err := UpdateProfiles(func([]string) ([]string, error) {
		return slices.Clone(profiles), nil
	})
	return err
}

func dbReplaceChannels(channels []string) error {
	return dbReplaceNames("channels", channels)
}

func dbReplaceProfiles(profiles []string) error {
	return dbReplaceNames("profiles", profiles)
}

// dbReplaceNames replaces the rows of a name table (channels or profiles) in one transaction.
func dbReplaceNames(table string, names []string) error {
	tx, err := db.Begin()
	if err != nil {
		return err
	}
	defer func() { _ = tx.Rollback() }()
	if _, err := tx.Exec("DELETE FROM " + table); err != nil {
		return err
	}
	for _, name := range names {
		if _, err := tx.Exec("INSERT OR IGNORE INTO "+table+" (name) VALUES (?)", name); err != nil {
			return err
		}
	}
	return tx.Commit()
}

// LoadEnv initializes env variables from .env file
func LoadEnv() {
	_ = EnsureEnvFile()
	envMap := LoadEnvFile(filepath.Join(ResolveDataDir(), ".env"))
	for k, v := range envMap {
		if os.Getenv(k) == "" {
			_ = os.Setenv(k, v)
		}
	}
}

// EnsureEnvFile creates a default .env file if none exists
func EnsureEnvFile() error {
	envPath := filepath.Join(ResolveDataDir(), ".env")
	if _, err := os.Stat(envPath); err == nil {
		return nil
	}

	serverPassword := GenerateRandomString(32)
	adminServerPassword := GenerateRandomString(32)

	content := fmt.Sprintf(`# XuruVoip Server Configuration

# Bind address and ports settings
# Leave IP empty to bind to all interfaces (0.0.0.0)
XURUVOIP_SERVER_IP=
XURUVOIP_PORT=8888
XURUVOIP_AUDIO_PORT=8889
XURUVOIP_DATA_DIR=.

# Server Capacity
XURUVOIP_MAX_PLAYERS=64

# Public server setting (1 = server password not required, 0 = required)
XURUVOIP_PUBLIC_SERVER=0

# Verbose logging level (0 = none, 1 = default, 2 = global frames per type, 3 = detailed channels/profiles)
XURUVOIP_VERBOSE_LOGS=1

# Server Password / Token for player connections
XURUVOIP_SERVER_PASSWORD=%s

# Admin Server Password / Token for admin portal connections
XURUVOIP_ADMIN_SERVER_PASSWORD=%s

# Security and Rate Limiting
XURUVOIP_LIMIT_RATE_POS=50.0
XURUVOIP_LIMIT_BURST_POS=100
XURUVOIP_LIMIT_RATE_AUDIO=60.0
XURUVOIP_LIMIT_BURST_AUDIO=120

# Brute-force Lockout settings (failures, window seconds, ban seconds)
XURUVOIP_LOCKOUT_ATTEMPTS=5
XURUVOIP_LOCKOUT_WINDOW=60
XURUVOIP_LOCKOUT_DURATION=600

# Spatial Audio (1 = enabled, 0 = disabled)
XURUVOIP_SPATIAL_AUDIO=1

# Dynamic Intercom and Immersion features (1 = enabled, 0 = disabled)
XURUVOIP_ENABLE_INTERCOM=1
XURUVOIP_ENABLE_EVA_MUTING=1
XURUVOIP_ENABLE_DISCORD_BRIDGE=1
XURUVOIP_ENABLE_RADIO_REPEATERS=1
XURUVOIP_ENABLE_SHIP_PA=1
XURUVOIP_ENABLE_AAR_RECORDING=0

# Discord Voice Bridge Frequency Tracking (1 = enabled, 0 = disabled)
XURUVOIP_DISCORD_DYNAMIC_TRACKING=0
XURUVOIP_DISCORD_LEADER_USERNAME=
`, serverPassword, adminServerPassword)

	return os.WriteFile(envPath, []byte(content), 0600)
}

// LoadEnvFile reads a simple key=value file
func LoadEnvFile(filename string) map[string]string {
	envMap := make(map[string]string)
	data, err := os.ReadFile(filename)
	if err != nil {
		return envMap
	}

	// Normalize line endings
	content := strings.ReplaceAll(string(data), "\r\n", "\n")
	lines := strings.Split(content, "\n")
	for _, line := range lines {
		line = strings.TrimSpace(line)
		if line == "" || strings.HasPrefix(line, "#") {
			continue
		}
		parts := strings.SplitN(line, "=", 2)
		if len(parts) == 2 {
			key := strings.TrimSpace(parts[0])
			val := strings.TrimSpace(parts[1])
			if (strings.HasPrefix(val, "\"") && strings.HasSuffix(val, "\"")) ||
				(strings.HasPrefix(val, "'") && strings.HasSuffix(val, "'")) {
				val = val[1 : len(val)-1]
			}
			envMap[key] = val
		}
	}
	return envMap
}

// UpdateEnvFile changes a variable inside the .env file
func UpdateEnvFile(key, val string) {
	envPath := filepath.Join(ResolveDataDir(), ".env")
	data, err := os.ReadFile(envPath)
	if err != nil {
		return
	}

	content := strings.ReplaceAll(string(data), "\r\n", "\n")
	lines := strings.Split(content, "\n")
	found := false
	for i, line := range lines {
		trimmed := strings.TrimSpace(line)
		if strings.HasPrefix(trimmed, key+"=") {
			lines[i] = fmt.Sprintf("%s=%s", key, val)
			found = true
			break
		}
	}
	if !found {
		lines = append(lines, fmt.Sprintf("%s=%s", key, val))
	}

	_ = os.WriteFile(envPath, []byte(strings.Join(lines, "\n")), 0600)
}
