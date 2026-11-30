package core

import (
	"fmt"
	"os"
	"slices"
	"strings"
	"testing"
	"time"
)

var configEnvKeys = []string{"XURUVOIP_SERVER_PASSWORD", "XURUVOIP_ADMIN_SERVER_PASSWORD", "XURUVOIP_PUBLIC_SERVER"}

// setupConfigDir loads the configuration from an empty data directory.
func setupConfigDir(t *testing.T) {
	t.Helper()
	restoreConfigSnapshot(t)
	t.Setenv("XURUVOIP_DATA_DIR", t.TempDir())
	for _, k := range configEnvKeys {
		t.Setenv(k, "")
	}
	t.Cleanup(cleanupDB)
	reloadConfig(t)
}

// reloadConfig simulates a restart: the configuration is read again from the .env file and the database.
func reloadConfig(t *testing.T) {
	t.Helper()
	cleanupDB()
	for _, k := range configEnvKeys {
		_ = os.Setenv(k, "")
	}
	if err := LoadOrCreateConfig(); err != nil {
		t.Fatalf("LoadOrCreateConfig failed: %v", err)
	}
}

func hailStateOf(h *Hub, name string) (int, string) {
	h.Mu.RLock()
	defer h.Mu.RUnlock()
	p := h.Players[name]
	return p.HailState, p.HailPeer
}

func TestIntercomChannelsAreNotPersisted(t *testing.T) {
	setupConfigDir(t)
	h := newTestHub()
	h.Players["Alice"] = &ActivePlayer{Name: "Alice", ActiveChannel: "General", ListeningChannels: []string{"General"}}
	h.UpdatePosition("Alice", Position{Zone: "Aegis_Avenger_Titan_01", ContainerID: "Ship_persist"})

	intercom := "Intercom_Ship_persist"
	if !slices.Contains(Channels(), intercom) {
		t.Fatalf("Expected the intercom to be listed, got %v", Channels())
	}

	// An admin channel command persists the channel list.
	listed, err := UpdateChannels(func(cur []string) ([]string, error) {
		return append(cur, "Ops"), nil
	})
	if err != nil {
		t.Fatalf("UpdateChannels failed: %v", err)
	}
	if !slices.Contains(listed, intercom) || !slices.Contains(listed, "Ops") {
		t.Errorf("Expected clients to still see the intercom and the new channel, got %v", listed)
	}
	if slices.Contains(PersistedChannels(), intercom) {
		t.Errorf("Expected the intercom outside the persisted list, got %v", PersistedChannels())
	}
	stored, err := DBGetChannels()
	if err != nil {
		t.Fatalf("DBGetChannels failed: %v", err)
	}
	if slices.Contains(stored, intercom) || !slices.Contains(stored, "Ops") {
		t.Errorf("Expected the database to hold Ops but no intercom, got %v", stored)
	}

	// Intercom rows written by older versions are dropped on load.
	if err := DBSaveChannel("Intercom_Legacy"); err != nil {
		t.Fatalf("DBSaveChannel failed: %v", err)
	}
	reloadConfig(t)
	if slices.Contains(Channels(), "Intercom_Legacy") {
		t.Errorf("Expected the legacy intercom to be dropped, got %v", Channels())
	}
	stored, _ = DBGetChannels()
	if slices.Contains(stored, "Intercom_Legacy") || !slices.Contains(stored, "Ops") {
		t.Errorf("Expected the legacy intercom row removed and Ops kept, got %v", stored)
	}
}

func TestIntercomChannelLimits(t *testing.T) {
	restoreConfigSnapshot(t)
	setTestChannels([]string{"General"})
	h := newTestHub()
	alice := &ActivePlayer{Name: "Alice", ActiveChannel: "General", ListeningChannels: []string{"General"}}
	h.Players["Alice"] = alice

	long := strings.Repeat("x", MaxIntercomContainerIDLen+1)
	h.UpdatePosition("Alice", Position{Zone: "aegis_ship", ContainerID: long})
	if slices.Contains(Channels(), IntercomPrefix+long) || slices.Contains(alice.ListeningChannels, IntercomPrefix+long) {
		t.Error("Expected no intercom for an overlong container ID")
	}

	for i := 0; i < MaxIntercomChannels; i++ {
		if _, _, listed := addIntercomChannel(fmt.Sprintf("Intercom_cap_%d", i)); !listed {
			t.Fatalf("Expected intercom %d to be created below the cap", i)
		}
	}
	h.UpdatePosition("Alice", Position{Zone: "aegis_ship", ContainerID: "Overflow"})
	if slices.Contains(Channels(), "Intercom_Overflow") || slices.Contains(alice.ListeningChannels, "Intercom_Overflow") {
		t.Error("Expected no intercom above the cap")
	}
	if n := len(loadConfigSnapshot().intercoms); n != MaxIntercomChannels {
		t.Errorf("Expected %d live intercoms, got %d", MaxIntercomChannels, n)
	}

	// Leaving a container that has no intercom starts no deletion timer.
	h.UpdatePosition("Alice", Position{Zone: "stanton"})
	ActiveIntercoms.mu.Lock()
	_, overflowTimer := ActiveIntercoms.deletions["Intercom_Overflow"]
	_, longTimer := ActiveIntercoms.deletions[IntercomPrefix+long]
	ActiveIntercoms.mu.Unlock()
	if overflowTimer || longTimer {
		t.Error("Expected no deletion timer for containers without an intercom")
	}
}

func TestPublicServerModeSurvivesReload(t *testing.T) {
	setupConfigDir(t)
	if IsPublicServer() {
		t.Fatal("Expected a private server by default")
	}

	if err := SetServerPassword(""); err != nil {
		t.Fatalf("SetServerPassword failed: %v", err)
	}
	if !IsPublicServer() {
		t.Fatal("Expected an empty password to make the server public")
	}
	reloadConfig(t)
	if !IsPublicServer() {
		t.Fatal("Expected public mode to survive a restart")
	}

	if err := SetServerPassword("new-server-token-123"); err != nil {
		t.Fatalf("SetServerPassword failed: %v", err)
	}
	if IsPublicServer() {
		t.Fatal("Expected a password to turn public mode off")
	}
	reloadConfig(t)
	if IsPublicServer() || ServerToken() != "new-server-token-123" {
		t.Errorf("Expected a private server with the new token after restart, got public=%v token=%q", IsPublicServer(), ServerToken())
	}
}

func TestSetAdminTokenEmptyKeepsAdminPlayerPassword(t *testing.T) {
	setupConfigDir(t)
	if ok, _, err := AuthenticatePlayer("admin", "player-secret", "General", "127.0.0.1", "hwid-admin"); err != nil || !ok {
		t.Fatalf("Expected the player account to be registered, got ok=%v err=%v", ok, err)
	}

	if err := SetAdminToken(""); err == nil {
		t.Error("Expected an empty admin token to be rejected")
	}
	if ok, _, _ := AuthenticatePlayer("admin", "adminpass", "General", "127.0.0.1", "hwid-admin"); ok {
		t.Error("The player account 'admin' must not be reset to 'adminpass'")
	}
	if ok, _, _ := AuthenticatePlayer("admin", "player-secret", "General", "127.0.0.1", "hwid-admin"); !ok {
		t.Error("Expected the player password to be unchanged")
	}
}

func TestHailRejectsSelfAndBusySender(t *testing.T) {
	h := newTestHub()
	aliceServer, aliceClient := newWSPair(t)
	bobServer, _ := newWSPair(t)
	h.RegisterPlayer("Alice", aliceServer, "General", "10.0.0.1", "", "en", ProtocolVersion, "test")
	h.RegisterPlayer("Bob", bobServer, "General", "10.0.0.2", "", "en", ProtocolVersion, "test")
	h.Mu.Lock()
	h.Players["Alice"].Pos = &Position{Zone: "stanton"}
	h.Players["Bob"].Pos = &Position{X: 100, Zone: "stanton"}
	h.Mu.Unlock()

	h.HandleHailRequest("Alice", "Alice")
	if state, _ := hailStateOf(h, "Alice"); state != HailStateIdle {
		t.Errorf("Expected Alice idle after hailing herself, got %d", state)
	}

	h.HandleHailRequest("Alice", "Bob")
	// Requests from a sender that is not idle are ignored.
	h.HandleHailRequest("Alice", "Bob")
	h.HandleHailRequest("Bob", "Alice")
	if state, peer := hailStateOf(h, "Alice"); state != HailStateOutgoing || peer != "Bob" {
		t.Errorf("Expected Alice still ringing Bob, got %d/%q", state, peer)
	}
	if state, peer := hailStateOf(h, "Bob"); state != HailStateIncoming || peer != "Alice" {
		t.Errorf("Expected Bob still called by Alice, got %d/%q", state, peer)
	}

	msgs, _ := readMessages(t, aliceClient, 300*time.Millisecond)
	errors := 0
	for _, m := range msgs {
		if m.Type == "hail_error" {
			errors++
			if m.Reason != "target_offline" {
				t.Errorf("Expected target_offline for a self hail, got %q", m.Reason)
			}
		}
	}
	if errors != 1 {
		t.Errorf("Expected exactly one hail_error (self hail), got %+v", msgs)
	}
}

func TestHailRingTimeout(t *testing.T) {
	prev := HailRingTimeout
	HailRingTimeout = 100 * time.Millisecond
	t.Cleanup(func() { HailRingTimeout = prev })

	h := newTestHub()
	aliceServer, aliceClient := newWSPair(t)
	bobServer, bobClient := newWSPair(t)
	h.RegisterPlayer("Alice", aliceServer, "General", "10.0.0.1", "", "en", ProtocolVersion, "test")
	h.RegisterPlayer("Bob", bobServer, "General", "10.0.0.2", "", "en", ProtocolVersion, "test")
	h.Mu.Lock()
	h.Players["Alice"].Pos = &Position{Zone: "stanton"}
	h.Players["Bob"].Pos = &Position{X: 100, Zone: "stanton"}
	h.Mu.Unlock()

	h.HandleHailRequest("Alice", "Bob")
	aliceMsgs, _ := readMessages(t, aliceClient, 500*time.Millisecond)
	bobMsgs, _ := readMessages(t, bobClient, 100*time.Millisecond)
	ended := wsMessage{Type: "hail_disconnected", Reason: "declined_or_ended"}
	if !hasMessage(aliceMsgs, ended) || !hasMessage(bobMsgs, ended) {
		t.Errorf("Expected both sides notified of the ring timeout, got %+v and %+v", aliceMsgs, bobMsgs)
	}
	if state, _ := hailStateOf(h, "Alice"); state != HailStateIdle {
		t.Errorf("Expected Alice idle after the timeout, got %d", state)
	}
	if state, _ := hailStateOf(h, "Bob"); state != HailStateIdle {
		t.Errorf("Expected Bob idle after the timeout, got %d", state)
	}

	// An answered call is not ended by the ring timeout.
	h.HandleHailRequest("Alice", "Bob")
	h.HandleHailAccept("Bob")
	time.Sleep(300 * time.Millisecond)
	if state, _ := hailStateOf(h, "Alice"); state != HailStateConnected {
		t.Errorf("Expected the answered call to stay connected, got %d", state)
	}
}

func TestHailRangeRuleAppliesDuringCall(t *testing.T) {
	h := newTestHub()
	h.Players["Alice"] = &ActivePlayer{Name: "Alice", Pos: &Position{Zone: "stanton"}}
	h.Players["Bob"] = &ActivePlayer{Name: "Bob", Pos: &Position{X: 100, Zone: "stanton"}}
	h.HandleHailRequest("Alice", "Bob")
	h.HandleHailAccept("Bob")
	if state, _ := hailStateOf(h, "Alice"); state != HailStateConnected {
		t.Fatalf("Expected a connected call, got %d", state)
	}

	// Coordinates of different zones are not comparable: leaving the zone ends the call like leaving the range.
	h.UpdatePosition("Alice", Position{X: 0, Zone: "pyro"})
	if state, _ := hailStateOf(h, "Alice"); state != HailStateIdle {
		t.Errorf("Expected the call to end on a zone change, got %d", state)
	}
	if state, _ := hailStateOf(h, "Bob"); state != HailStateIdle {
		t.Errorf("Expected Bob idle after the zone change, got %d", state)
	}
}

func TestAuthLockoutEvictsExpiredEntries(t *testing.T) {
	al := NewAuthLockout(3, 60, 600)
	al.RecordFailure("10.0.0.1")
	for i := 0; i < 3; i++ {
		al.RecordFailure("10.0.0.2")
	}
	if !al.IsBanned("10.0.0.2") || al.Len() != 2 {
		t.Fatalf("Expected one failing IP and one banned IP, got %d entries", al.Len())
	}

	now := time.Now()
	if removed := al.EvictExpired(now.Add(61 * time.Second)); removed != 1 {
		t.Errorf("Expected the stale failure history to be evicted, removed %d", removed)
	}
	if !al.IsBanned("10.0.0.2") {
		t.Error("Expected the active ban to be kept")
	}
	if removed := al.EvictExpired(now.Add(601 * time.Second)); removed != 1 {
		t.Errorf("Expected the expired ban to be evicted, removed %d", removed)
	}
	if al.Len() != 0 {
		t.Errorf("Expected no entries left, got %d", al.Len())
	}
}
