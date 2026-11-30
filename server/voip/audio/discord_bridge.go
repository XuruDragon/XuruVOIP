package audio

import (
	"fmt"
	"os"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/bwmarrin/discordgo"
	"xuruvoip/server/voip/core"
)

var (
	// bridgeMu guards dgSession, voiceConn, voiceSend and bridgeStop.
	bridgeMu   sync.RWMutex
	dgSession  *discordgo.Session
	voiceConn  *discordgo.VoiceConnection
	voiceSend  chan []byte
	bridgeStop chan struct{}

	discordBridgeChan   string = "General"
	discordBridgeSeq    uint64
	discordBridgeChanMu sync.RWMutex

	ssrcMu      sync.RWMutex
	ssrcToName  = make(map[uint32]string)
	userCacheMu sync.RWMutex
	userCache   = make(map[string]string)

	discordSeq uint32
)

// Discord voice health check settings.
const (
	discordHealthInterval = 5 * time.Second
	// discordStaleTimeout is how long the voice connection may stay not ready before it is rebuilt.
	discordStaleTimeout = 30 * time.Second
)

func SetDiscordBridgeChannel(channel string) {
	discordBridgeChanMu.Lock()
	defer discordBridgeChanMu.Unlock()
	discordBridgeChan = channel
}

func GetDiscordBridgeChannel() string {
	discordBridgeChanMu.RLock()
	defer discordBridgeChanMu.RUnlock()
	return discordBridgeChan
}

// trackDiscordBridgeChannel switches to channel unless a later change (higher seq) was applied and returns the previous channel.
func trackDiscordBridgeChannel(channel string, seq uint64) (string, bool) {
	discordBridgeChanMu.Lock()
	defer discordBridgeChanMu.Unlock()
	old := discordBridgeChan
	if seq <= discordBridgeSeq {
		return old, false
	}
	discordBridgeSeq = seq
	if old == channel {
		return old, false
	}
	discordBridgeChan = channel
	return old, true
}

// StartDiscordBridge initializes the Discord session and joins the voice channel
func StartDiscordBridge() {
	// Bind dynamic tracking callback
	core.OnPlayerChannelChanged = func(name string, profile string, newChannel string, seq uint64) {
		if !core.DiscordDynamicTracking {
			return
		}
		isLeader := (core.DiscordLeaderUsername != "" && strings.EqualFold(name, core.DiscordLeaderUsername)) ||
			strings.EqualFold(profile, "Command") ||
			strings.EqualFold(profile, "Leader")

		if isLeader {
			if oldChan, switched := trackDiscordBridgeChannel(newChannel, seq); switched {
				core.Log(fmt.Sprintf("Discord Bridge: Dynamically tracking leader %s (%s) channel switch: %s -> %s", name, profile, oldChan, newChannel), core.ColorGreen)
			}
		}
	}

	if !core.EnableDiscordBridge {
		core.Log("Discord Bridge: Disabled by config", core.ColorOrange)
		return
	}

	token := os.Getenv("XURUVOIP_DISCORD_TOKEN")
	guildID := os.Getenv("XURUVOIP_DISCORD_GUILD_ID")
	channelID := os.Getenv("XURUVOIP_DISCORD_CHANNEL_ID") // Voice channel ID

	if token == "" || guildID == "" || channelID == "" {
		core.Log("Discord Bridge: Credentials missing, skipping bridge startup", core.ColorOrange)
		return
	}

	if ch := os.Getenv("XURUVOIP_DISCORD_BRIDGE_CHANNEL"); ch != "" {
		SetDiscordBridgeChannel(ch)
	}

	core.Log(fmt.Sprintf("Discord Bridge: Starting for guild %s, channel %s, bridge channel %s", guildID, channelID, GetDiscordBridgeChannel()), core.ColorBlue)

	session, err := discordgo.New("Bot " + token)
	if err != nil {
		core.Log(fmt.Sprintf("Discord Bridge: Failed to create session: %v", err), core.ColorRed)
		return
	}

	// Register speaking update handler
	session.AddHandler(func(s *discordgo.Session, v *discordgo.VoiceSpeakingUpdate) {
		ssrcMu.Lock()
		defer ssrcMu.Unlock()

		// If already mapped and not changed, return
		if _, ok := ssrcToName[uint32(v.SSRC)]; ok {
			return
		}

		// Resolve username in background
		go func(uid string, ssrc uint32) {
			defer core.RecoverPanic("discord username resolution")
			userCacheMu.RLock()
			cachedName, exists := userCache[uid]
			userCacheMu.RUnlock()

			if exists {
				ssrcMu.Lock()
				ssrcToName[ssrc] = cachedName + " (Discord)"
				ssrcMu.Unlock()
				return
			}

			// Fetch member
			name := "Discord User"
			member, err := s.GuildMember(guildID, uid)
			if err == nil && member.User != nil {
				name = member.Nick
				if name == "" {
					name = member.User.Username
				}
			}

			userCacheMu.Lock()
			userCache[uid] = name
			userCacheMu.Unlock()

			ssrcMu.Lock()
			ssrcToName[ssrc] = name + " (Discord)"
			ssrcMu.Unlock()
		}(v.UserID, uint32(v.SSRC))
	})

	err = session.Open()
	if err != nil {
		core.Log(fmt.Sprintf("Discord Bridge: Failed to open session: %v", err), core.ColorRed)
		return
	}

	bridgeMu.Lock()
	dgSession = session
	bridgeStop = make(chan struct{})
	bridgeMu.Unlock()

	core.SafeGo("discord voice loop", func() { connectVoiceLoop(guildID, channelID) })
}

// joinVoice pre-creates the audio channels because discordgo assigns missing ones without synchronization.
func joinVoice(s *discordgo.Session, guildID, channelID string) (*discordgo.VoiceConnection, error) {
	s.Lock()
	if s.VoiceConnections == nil {
		s.VoiceConnections = make(map[string]*discordgo.VoiceConnection)
	}
	if s.VoiceConnections[guildID] == nil {
		s.VoiceConnections[guildID] = &discordgo.VoiceConnection{
			OpusSend: make(chan []byte, 2),
			OpusRecv: make(chan *discordgo.Packet, 2),
		}
	}
	s.Unlock()
	return s.ChannelVoiceJoin(guildID, channelID, false, false)
}

// sleepOrStop waits for d and reports false when stop was closed first.
func sleepOrStop(stop <-chan struct{}, d time.Duration) bool {
	t := time.NewTimer(d)
	defer t.Stop()
	select {
	case <-stop:
		return false
	case <-t.C:
		return true
	}
}

func connectVoiceLoop(guildID, channelID string) {
	for {
		bridgeMu.RLock()
		session, stop := dgSession, bridgeStop
		bridgeMu.RUnlock()
		if session == nil {
			return
		}

		core.Log("Discord Bridge: Attempting to join voice channel...", core.ColorBlue)
		vc, err := joinVoice(session, guildID, channelID)
		if err != nil {
			core.Log(fmt.Sprintf("Discord Bridge: Voice join error: %v. Retrying in 10s...", err), core.ColorRed)
			if !sleepOrStop(stop, 10*time.Second) {
				return
			}
			continue
		}

		bridgeMu.Lock()
		if dgSession != session {
			bridgeMu.Unlock()
			_ = vc.Disconnect()
			return
		}
		voiceConn, voiceSend = vc, vc.OpusSend
		bridgeMu.Unlock()

		core.Log("Discord Bridge: Connected to Discord Voice Channel!", core.ColorGreen)
		if receiveVoice(vc, vc.OpusRecv, stop) {
			return
		}

		bridgeMu.Lock()
		if voiceConn == vc {
			voiceConn, voiceSend = nil, nil
		}
		bridgeMu.Unlock()
		_ = vc.Disconnect()

		core.Log("Discord Bridge: Disconnected from voice channel. Reconnecting in 5s...", core.ColorOrange)
		if !sleepOrStop(stop, 5*time.Second) {
			return
		}
	}
}

// receiveVoice forwards audio until stop is closed (true) or, as discordgo never closes OpusRecv, the link stays not ready (false).
func receiveVoice(vc *discordgo.VoiceConnection, recv <-chan *discordgo.Packet, stop <-chan struct{}) bool {
	ticker := time.NewTicker(discordHealthInterval)
	defer ticker.Stop()
	var notReadySince time.Time
	for {
		select {
		case <-stop:
			return true
		case packet, ok := <-recv:
			if !ok {
				return false
			}
			if packet != nil {
				forwardDiscordPacket(packet)
			}
		case now := <-ticker.C:
			vc.RLock()
			ready := vc.Ready
			vc.RUnlock()
			switch {
			case ready:
				notReadySince = time.Time{}
			case notReadySince.IsZero():
				notReadySince = now
			case now.Sub(notReadySince) >= discordStaleTimeout:
				return false
			}
		}
	}
}

// forwardDiscordPacket relays one Discord audio packet to the players of the bridge channel.
func forwardDiscordPacket(packet *discordgo.Packet) {
	ssrcMu.RLock()
	name, ok := ssrcToName[packet.SSRC]
	ssrcMu.RUnlock()
	if !ok {
		name = "Discord Speaker"
	}
	seq := uint16(atomic.AddUint32(&discordSeq, 1) & 0xFFFF)
	InjectRadioAudio(name, seq, packet.Opus, GetDiscordBridgeChannel())
}

// SendToDiscord forwards Opus audio frames from Go server players to the Discord channel
func SendToDiscord(senderChannel string, opusData []byte) {
	// An empty frame only marks the end of a transmission and is not audio.
	if !core.EnableDiscordBridge || len(opusData) == 0 {
		return
	}
	if senderChannel != GetDiscordBridgeChannel() {
		return
	}

	bridgeMu.RLock()
	send := voiceSend
	bridgeMu.RUnlock()
	if send == nil {
		return
	}

	// Non-blocking send
	select {
	case send <- opusData:
	default:
		// Drop frame if buffer full to prevent blocking the audio server
	}
}

// CloseDiscordBridge closes the Discord connection
func CloseDiscordBridge() {
	bridgeMu.Lock()
	vc, session, stop := voiceConn, dgSession, bridgeStop
	voiceConn, voiceSend, dgSession, bridgeStop = nil, nil, nil, nil
	bridgeMu.Unlock()

	if stop != nil {
		close(stop)
	}
	if vc != nil {
		_ = vc.Disconnect()
	}
	if session != nil {
		_ = session.Close()
	}
	core.Log("Discord Bridge: Closed.", core.ColorOrange)
}
