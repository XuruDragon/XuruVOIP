package audio

import (
	"encoding/binary"
	"fmt"
	"math"
	"net"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"xuruvoip/server/voip/core"
)

// Statistics counters (using atomic operations)
var (
	udpConn            *net.UDPConn
	audioTotalBytes    uint64
	audioTotalFrames   uint64
	proxFramesTotal    uint64
	radioFramesTotal   uint64
	profileFramesTotal uint64
	statsMu            sync.Mutex
	radioChannelFrames = make(map[string]uint64)
	profileFrames      = make(map[string]uint64)

	audioPingLimit = core.NewPingLimiter()

	activeRecordings       = make(map[string]*RecordingSession)
	activeRecordingTargets = make(map[string]bool)
	aarMu                  sync.Mutex
)

type RecordingSession struct {
	Writer      *OggWriter
	ID          string
	PlayerName  string
	StartTime   time.Time
	Channel     string
	AudioType   int
	FilePath    string
	PosFile     *os.File
	LastLogTime time.Time
}

// StartAudioServer starts the audio server on the specified port
func StartAudioServer(port int, certFile, keyFile string) {
	// TLS certs are not used for raw UDP audio packets, but parameters are kept to preserve main.go interface
	addr, err := net.ResolveUDPAddr("udp", fmt.Sprintf("%s:%d", core.BindIP, port))
	if err != nil {
		core.Log(fmt.Sprintf("Failed to resolve UDP address: %v", err), core.ColorRed)
		return
	}

	conn, err := net.ListenUDP("udp", addr)
	if err != nil {
		core.Log(fmt.Sprintf("Failed to listen on UDP port %d: %v", port, err), core.ColorRed)
		return
	}
	udpConn = conn
	defer conn.Close()

	core.Log(fmt.Sprintf("Starting UDP audio server on %s:%d...", core.BindIP, port), core.ColorBlue)
	core.SafeGoLoop("audio stats", reportStatsLoop)
	core.SafeGoLoop("talking sweep", sweepTalkingLoop)

	buf := make([]byte, 65535)
	for {
		n, remoteAddr, err := conn.ReadFromUDP(buf)
		if err != nil {
			if strings.Contains(err.Error(), "use of closed network connection") {
				break
			}
			continue
		}

		if n < 1 || n > core.MaxAudioPayloadBytes {
			continue
		}

		packet := make([]byte, n)
		copy(packet, buf[:n])
		core.SafeGo("UDP packet", func() { handleUDPPacket(packet, remoteAddr) })
	}
}

func reportStatsLoop() {
	for {
		time.Sleep(5 * time.Second)
		if core.VerboseLogs == 0 {
			atomic.SwapUint64(&audioTotalBytes, 0)
			atomic.SwapUint64(&audioTotalFrames, 0)
			atomic.SwapUint64(&proxFramesTotal, 0)
			atomic.SwapUint64(&radioFramesTotal, 0)
			atomic.SwapUint64(&profileFramesTotal, 0)
			statsMu.Lock()
			radioChannelFrames = make(map[string]uint64)
			profileFrames = make(map[string]uint64)
			statsMu.Unlock()
			continue
		}

		bytes := atomic.SwapUint64(&audioTotalBytes, 0)
		frames := atomic.SwapUint64(&audioTotalFrames, 0)

		kbs := float64(bytes) / 5.0 / 1024.0
		fps := float64(frames) / 5.0

		core.ActiveHub.Mu.RLock()
		clientCount := 0
		for _, p := range core.ActiveHub.Players {
			if p.SafeGetUDPAddr() != nil {
				clientCount++
			}
		}
		core.ActiveHub.Mu.RUnlock()

		if clientCount == 0 && kbs == 0 {
			continue
		}

		if core.VerboseLogs == 1 {
			core.Log(fmt.Sprintf("[STATS] %d audio client(s) | %.1f frames/s | %.1f kB/s", clientCount, fps, kbs), core.ColorPurple)
		} else if core.VerboseLogs == 2 {
			prox := atomic.SwapUint64(&proxFramesTotal, 0)
			rad := atomic.SwapUint64(&radioFramesTotal, 0)
			prof := atomic.SwapUint64(&profileFramesTotal, 0)

			proxFps := float64(prox) / 5.0
			radFps := float64(rad) / 5.0
			profFps := float64(prof) / 5.0

			core.Log(fmt.Sprintf("[STATS] %d audio client(s) | Proximity: %.1f frames/s | Radio (all): %.1f frames/s | Profile (all): %.1f frames/s | %.1f kB/s",
				clientCount, proxFps, radFps, profFps, kbs), core.ColorPurple)
		} else if core.VerboseLogs >= 3 {
			prox := atomic.SwapUint64(&proxFramesTotal, 0)
			atomic.SwapUint64(&radioFramesTotal, 0)
			atomic.SwapUint64(&profileFramesTotal, 0)

			proxFps := float64(prox) / 5.0

			statsMu.Lock()
			channelsSnapshot := radioChannelFrames
			profilesSnapshot := profileFrames
			radioChannelFrames = make(map[string]uint64)
			profileFrames = make(map[string]uint64)
			statsMu.Unlock()

			var details []string
			details = append(details, fmt.Sprintf("Proximity: %.1f frames/s", proxFps))

			if len(channelsSnapshot) > 0 {
				var chDetails []string
				for ch, count := range channelsSnapshot {
					chDetails = append(chDetails, fmt.Sprintf("%s: %.1f frames/s", ch, float64(count)/5.0))
				}
				details = append(details, fmt.Sprintf("Radio (%s)", strings.Join(chDetails, ", ")))
			} else {
				details = append(details, "Radio: 0.0 frames/s")
			}

			if len(profilesSnapshot) > 0 {
				var profDetails []string
				for prof, count := range profilesSnapshot {
					profDetails = append(profDetails, fmt.Sprintf("%s: %.1f frames/s", prof, float64(count)/5.0))
				}
				details = append(details, fmt.Sprintf("Profile (%s)", strings.Join(profDetails, ", ")))
			} else {
				details = append(details, "Profile: 0.0 frames/s")
			}

			core.Log(fmt.Sprintf("[STATS] %d audio client(s) | %s | %.1f kB/s",
				clientCount, strings.Join(details, " | "), kbs), core.ColorPurple)
		}
	}
}

// handleUDPPacket dispatches a datagram received on the audio port by its packet type.
// Oversized datagrams and unknown packet types are dropped silently.
func handleUDPPacket(packet []byte, remoteAddr *net.UDPAddr) {
	if len(packet) < 1 || len(packet) > core.MaxAudioPayloadBytes || remoteAddr == nil {
		return
	}

	switch packet[0] {
	case core.PacketAudio:
		handleAudioPacket(packet, remoteAddr)
	case core.PacketRegister:
		handleRegisterPacket(packet, remoteAddr)
	case core.PacketPing:
		handlePingPacket(packet, remoteAddr)
	}
}

// handlePingPacket answers a diagnostics ping with a pong carrying the same payload.
func handlePingPacket(packet []byte, remoteAddr *net.UDPAddr) {
	reply := core.BuildPong(packet)
	if reply == nil || udpConn == nil {
		return
	}
	if !audioPingLimit.Allow(remoteAddr.IP.String()) {
		return
	}
	_, _ = udpConn.WriteToUDP(reply, remoteAddr)
}

// sendUDP writes a datagram to addr when the audio socket is open.
func sendUDP(data []byte, addr *net.UDPAddr) {
	if udpConn != nil && addr != nil {
		_, _ = udpConn.WriteToUDP(data, addr)
	}
}

// handleRegisterPacket processes [0x10] [protocol u8] [sid u16 LE] [ticket 32].
func handleRegisterPacket(packet []byte, remoteAddr *net.UDPAddr) {
	ip := remoteAddr.IP.String()
	if len(packet) < 2 {
		return
	}
	if core.AudioLockout.IsBanned(ip) {
		core.Log(fmt.Sprintf("REJECT UDP Audio: IP %s temporarily banned", ip), core.ColorRed)
		return
	}

	protocol := int(packet[1])
	if protocol < core.MinProtocolVersion || protocol > core.MaxProtocolVersion {
		core.Log(fmt.Sprintf("REJECT UDP Audio: Unsupported protocol %d from %s", protocol, ip), core.ColorOrange)
		sendUDP(core.BuildRegisterReject(core.RejectUnsupportedProtocol), remoteAddr)
		return
	}

	if len(packet) != core.RegisterPacketSize {
		return
	}
	sid := binary.LittleEndian.Uint16(packet[2:4])
	ticket := string(packet[4 : 4+core.AudioTicketLength])

	player, result := core.ActiveHub.VerifyAudioRegister(sid, ticket, remoteAddr, time.Now())
	switch result {
	case core.AudioRegisterBound:
		core.AudioLockout.RecordSuccess(ip)
		core.Log(fmt.Sprintf("JOIN UDP Audio: %s (%s, sid %d)", player.Name, ip, sid), core.ColorGreen)
		sendUDP([]byte{core.PacketRegisterAck}, remoteAddr)
	case core.AudioRegisterKeepalive:
		sendUDP([]byte{core.PacketRegisterAck}, remoteAddr)
	case core.AudioRegisterInvalid:
		// Never log ticket values.
		core.AudioLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT UDP Audio: Invalid sid or ticket from %s (sid %d)", ip, sid), core.ColorRed)
		sendUDP(core.BuildRegisterReject(core.RejectInvalidTicket), remoteAddr)
	case core.AudioRegisterExpired:
		core.Log(fmt.Sprintf("REJECT UDP Audio: Expired ticket from %s (client: %s)", ip, player.Name), core.ColorRed)
		sendUDP(core.BuildRegisterReject(core.RejectInvalidTicket), remoteAddr)
	case core.AudioRegisterAddressMismatch:
		core.Log(fmt.Sprintf("REJECT UDP Audio: Ticket of %s already bound to another address (from %s)", player.Name, ip), core.ColorRed)
		sendUDP(core.BuildRegisterReject(core.RejectAddressMismatch), remoteAddr)
	}
}

// proximityMeta holds the proximity metadata of a relayed audio packet.
type proximityMeta struct {
	Spatial  bool
	Distance float32
	MaxRange float32
	X, Y, Z  float32
}

// finite reports whether every float field that will be serialized is finite.
func (m *proximityMeta) finite() bool {
	values := []float32{m.Distance, m.MaxRange}
	if m.Spatial {
		values = append(values, m.X, m.Y, m.Z)
	}
	for _, v := range values {
		f := float64(v)
		if math.IsNaN(f) || math.IsInf(f, 0) {
			return false
		}
	}
	return true
}

// buildRelayPacket builds a relayed audio datagram:
// [0x02] [seq u16] [audio_type u8] [sid u16] {sid == 0: [name_len u8] [name]}
// {proximity: [spatial u8] [distance f32] [max_range f32] {spatial: [x f32] [y f32] [z f32]}} [opus].
// All multi-byte fields are little-endian. prox must be non-nil for proximity audio.
func buildRelayPacket(seq uint16, audioType byte, sid uint16, inlineName string, prox *proximityMeta, opus []byte) []byte {
	size := 1 + 2 + 1 + 2
	var nameBytes []byte
	if sid == 0 {
		nameBytes = []byte(inlineName)
		if len(nameBytes) > 255 {
			nameBytes = nameBytes[:255]
		}
		size += 1 + len(nameBytes)
	}
	if audioType == core.AudioTypeProximity {
		size += 1 + 4 + 4
		if prox.Spatial {
			size += 12
		}
	}
	size += len(opus)

	pkt := make([]byte, 0, size)
	pkt = append(pkt, core.PacketRelayedAudio)
	pkt = binary.LittleEndian.AppendUint16(pkt, seq)
	pkt = append(pkt, audioType)
	pkt = binary.LittleEndian.AppendUint16(pkt, sid)
	if sid == 0 {
		pkt = append(pkt, byte(len(nameBytes)))
		pkt = append(pkt, nameBytes...)
	}
	if audioType == core.AudioTypeProximity {
		if prox.Spatial {
			pkt = append(pkt, 1)
		} else {
			pkt = append(pkt, 0)
		}
		pkt = binary.LittleEndian.AppendUint32(pkt, math.Float32bits(prox.Distance))
		pkt = binary.LittleEndian.AppendUint32(pkt, math.Float32bits(prox.MaxRange))
		if prox.Spatial {
			pkt = binary.LittleEndian.AppendUint32(pkt, math.Float32bits(prox.X))
			pkt = binary.LittleEndian.AppendUint32(pkt, math.Float32bits(prox.Y))
			pkt = binary.LittleEndian.AppendUint32(pkt, math.Float32bits(prox.Z))
		}
	}
	return append(pkt, opus...)
}

// handleAudioPacket processes [0x01] [seq u16 LE] [audio_type u8] [opus payload].
// The sender is identified by its bound source address.
func handleAudioPacket(packet []byte, remoteAddr *net.UDPAddr) {
	ip := remoteAddr.IP.String()
	if !core.AudioLimit.Allow(ip) {
		return
	}
	if len(packet) < core.AudioHeaderSize {
		return
	}

	seq := binary.LittleEndian.Uint16(packet[1:3])
	audioType := packet[3]
	audioData := packet[core.AudioHeaderSize:]

	// Resolve sender by bound UDP address
	var senderName string
	var sender *core.ActivePlayer
	var senderSID uint16

	remoteKey := remoteAddr.String()
	core.ActiveHub.Mu.RLock()
	for name, p := range core.ActiveHub.Players {
		addr := p.SafeGetUDPAddr()
		if addr != nil && addr.String() == remoteKey {
			senderName = name
			sender = p
			senderSID = p.SID
			break
		}
	}
	core.ActiveHub.Mu.RUnlock()

	if sender == nil || senderSID == 0 {
		// Drop packets from unregistered UDP addresses
		return
	}

	// 2a. AAR Recording interception
	if core.EnableAarRecording {
		targetKey := ""
		channelVal := ""
		switch audioType {
		case core.AudioTypeProximity:
			targetKey = "proximity"
			channelVal = "Proximity"
		case core.AudioTypeRadio:
			core.ActiveHub.Mu.RLock()
			senderChan := sender.ActiveChannel
			core.ActiveHub.Mu.RUnlock()
			if senderChan != "" {
				targetKey = "radio:" + senderChan
				channelVal = senderChan
			}
		case core.AudioTypeProfile:
			core.ActiveHub.Mu.RLock()
			senderProf := sender.Profile
			core.ActiveHub.Mu.RUnlock()
			if senderProf != "" {
				targetKey = "profile:" + senderProf
				channelVal = senderProf
			}
		case core.AudioTypePA:
			targetKey = "pa"
			channelVal = "PA"
		}

		if targetKey != "" {
			aarMu.Lock()
			isTargetActive := activeRecordingTargets[targetKey]
			if isTargetActive && len(audioData) > 0 {
				session, exists := activeRecordings[senderName]
				if !exists {
					id := core.GenerateRandomString(16)
					dataDir := core.ResolveDataDir()
					recDir := filepath.Join(dataDir, "recordings")
					_ = os.MkdirAll(recDir, 0755)
					filePath := filepath.Join(recDir, id+".ogg")
					writer, err := NewOggWriter(filePath)
					if err == nil {
						posFilePath := filepath.Join(recDir, id+"_positions.jsonl")
						posFile, _ := os.Create(posFilePath)
						session = &RecordingSession{
							Writer:      writer,
							ID:          id,
							PlayerName:  senderName,
							StartTime:   time.Now(),
							Channel:     channelVal,
							AudioType:   int(audioType),
							FilePath:    filepath.Join("recordings", id+".ogg"),
							PosFile:     posFile,
							LastLogTime: time.Now().Add(-500 * time.Millisecond),
						}
						activeRecordings[senderName] = session
					}
				}
				if session != nil {
					_ = session.Writer.WriteOpusPacket(audioData)
					if time.Since(session.LastLogTime) >= 500*time.Millisecond {
						session.LastLogTime = time.Now()
						if session.PosFile != nil {
							core.ActiveHub.Mu.RLock()
							pos := sender.Pos
							var x, y, z float64
							var zone string
							if pos != nil {
								x = pos.X
								y = pos.Y
								z = pos.Z
								zone = pos.Zone
							}
							core.ActiveHub.Mu.RUnlock()

							offsetMs := time.Since(session.StartTime).Milliseconds()
							logLine := fmt.Sprintf("{\"t\": %d, \"x\": %f, \"y\": %f, \"z\": %f, \"zone\": %q}\n", offsetMs, x, y, z, zone)
							_, _ = session.PosFile.WriteString(logLine)
						}
					}
				}
			}
			aarMu.Unlock()
		}
	}

	// Update player talking state
	core.ActiveHub.Mu.Lock()
	var broadcastTalkingMsg bool
	var isTalkingVal bool
	if len(audioData) > 0 {
		if !sender.IsTalking {
			sender.IsTalking = true
			broadcastTalkingMsg = true
			isTalkingVal = true
		}
		sender.LastTalkTime = time.Now()
	} else {
		if sender.IsTalking {
			sender.IsTalking = false
			broadcastTalkingMsg = true
			isTalkingVal = false
		}
	}
	core.ActiveHub.Mu.Unlock()

	if broadcastTalkingMsg {
		core.ActiveHub.BroadcastToAdmins(core.MsgPlayerTalking{
			Type:      "talking",
			Name:      senderName,
			IsTalking: isTalkingVal,
		})
	}

	if len(audioData) == 0 {
		stopRecordingSession(senderName)
	}

	atomic.AddUint64(&audioTotalBytes, uint64(len(packet)))
	atomic.AddUint64(&audioTotalFrames, 1)

	// Resolve recipients
	var targets []*core.ActivePlayer
	switch audioType {
	case core.AudioTypeProximity:
		targets = core.ActiveHub.GetAudioPlayersInProximity(senderName)
		if core.VerboseLogs >= 2 {
			atomic.AddUint64(&proxFramesTotal, 1)
		}
	case core.AudioTypeRadio:
		targets = core.ActiveHub.GetAudioPlayersInRadioChannel(senderName)
		if core.VerboseLogs >= 2 {
			atomic.AddUint64(&radioFramesTotal, 1)
		}
		core.ActiveHub.Mu.RLock()
		senderChan := sender.ActiveChannel
		core.ActiveHub.Mu.RUnlock()
		SendToDiscord(senderChan, audioData)

		if core.VerboseLogs >= 3 {
			if senderChan != "" {
				statsMu.Lock()
				radioChannelFrames[senderChan]++
				statsMu.Unlock()
			}
		}
	case core.AudioTypeProfile:
		targets = core.ActiveHub.GetAudioPlayersInProfile(senderName)
		if core.VerboseLogs >= 2 {
			atomic.AddUint64(&profileFramesTotal, 1)
		}
		if core.VerboseLogs >= 3 {
			core.ActiveHub.Mu.RLock()
			prof := sender.Profile
			core.ActiveHub.Mu.RUnlock()
			if prof != "" {
				statsMu.Lock()
				profileFrames[prof]++
				statsMu.Unlock()
			}
		}
	case core.AudioTypePA:
		if core.EnableShipPa {
			core.ActiveHub.Mu.RLock()
			if sender.Pos != nil && sender.Pos.ContainerID != "" {
				senderContainerID := sender.Pos.ContainerID
				senderZone := sender.Pos.Zone
				for _, p := range core.ActiveHub.Players {
					if p.Name != senderName && p.SafeGetUDPAddr() != nil && p.Pos != nil &&
						p.Pos.ContainerID == senderContainerID && p.Pos.Zone == senderZone {
						targets = append(targets, p)
					}
				}
			}
			core.ActiveHub.Mu.RUnlock()
		}
	case core.AudioTypeHail:
		core.ActiveHub.Mu.RLock()
		if sender.HailState == core.HailStateConnected && sender.HailPeer != "" {
			peer, exists := core.ActiveHub.Players[sender.HailPeer]
			if exists {
				targets = append(targets, peer)
			}
		}
		core.ActiveHub.Mu.RUnlock()
	}

	if len(targets) == 0 {
		return
	}

	if udpConn == nil {
		return
	}

	if audioType == core.AudioTypeProximity {
		// Proximity audio: package sender coordinates and relative distance
		core.ActiveHub.Mu.RLock()
		if sender.Pos == nil {
			core.ActiveHub.Mu.RUnlock()
			return
		}
		senderPos := *sender.Pos
		senderProxShort := sender.ProxShort
		core.ActiveHub.Mu.RUnlock()

		for _, targetPlayer := range targets {
			targetAddr := targetPlayer.SafeGetUDPAddr()
			core.ActiveHub.Mu.RLock()
			targetPos := targetPlayer.Pos
			targetProxShort := targetPlayer.ProxShort
			core.ActiveHub.Mu.RUnlock()

			if targetAddr == nil || targetPos == nil {
				continue
			}

			dx := senderPos.X - targetPos.X
			dy := senderPos.Y - targetPos.Y
			dz := senderPos.Z - targetPos.Z
			dist := math.Sqrt(dx*dx + dy*dy + dz*dz)

			maxRange := 50.0
			if senderProxShort || targetProxShort {
				maxRange = 10.0
			}

			meta := &proximityMeta{
				Spatial:  core.SpatialAudioEnabled,
				Distance: float32(dist),
				MaxRange: float32(maxRange),
				X:        float32(senderPos.X),
				Y:        float32(senderPos.Y),
				Z:        float32(senderPos.Z),
			}
			if !meta.finite() {
				continue
			}

			_, _ = udpConn.WriteToUDP(buildRelayPacket(seq, core.AudioTypeProximity, senderSID, "", meta, audioData), targetAddr)
		}
	} else {
		// Radio / Profile / PA / Hail audio: same packet for every target
		packetToSend := buildRelayPacket(seq, audioType, senderSID, "", nil, audioData)

		for _, targetPlayer := range targets {
			targetAddr := targetPlayer.SafeGetUDPAddr()
			if targetAddr == nil {
				continue
			}
			_, _ = udpConn.WriteToUDP(packetToSend, targetAddr)
		}
	}
}

func sweepTalkingLoop() {
	for {
		time.Sleep(200 * time.Millisecond)
		var timedOutPlayers []string

		core.ActiveHub.Mu.Lock()
		now := time.Now()
		for _, player := range core.ActiveHub.Players {
			if player.IsTalking && now.Sub(player.LastTalkTime) > 400*time.Millisecond {
				player.IsTalking = false
				timedOutPlayers = append(timedOutPlayers, player.Name)
			}
		}
		core.ActiveHub.Mu.Unlock()

		for _, name := range timedOutPlayers {
			core.ActiveHub.BroadcastToAdmins(core.MsgPlayerTalking{
				Type:      "talking",
				Name:      name,
				IsTalking: false,
			})
			stopRecordingSession(name)
		}
	}
}

func stopRecordingSession(playerName string) {
	aarMu.Lock()
	session, exists := activeRecordings[playerName]
	if exists {
		delete(activeRecordings, playerName)
		aarMu.Unlock()

		_ = session.Writer.Close()
		if session.PosFile != nil {
			_ = session.PosFile.Close()
		}
		durationMs := int(time.Since(session.StartTime).Milliseconds())
		if durationMs > 100 {
			rec := core.AarRecording{
				ID:         session.ID,
				PlayerName: session.PlayerName,
				StartTime:  session.StartTime,
				DurationMs: durationMs,
				Channel:    session.Channel,
				AudioType:  session.AudioType,
				FilePath:   session.FilePath,
			}
			_ = core.DBSaveAarRecording(rec)
		} else {
			_ = os.Remove(filepath.Join(core.ResolveDataDir(), session.FilePath))
			if session.PosFile != nil {
				_ = os.Remove(filepath.Join(core.ResolveDataDir(), "recordings", session.ID+"_positions.jsonl"))
			}
		}
	} else {
		aarMu.Unlock()
	}
}

// InjectRadioAudio injects radio audio from an external source (like the Discord bridge).
// The relayed packets use sid 0 and carry senderName inline.
func InjectRadioAudio(senderName string, seq uint16, audioData []byte, channel string) {
	var targets []*core.ActivePlayer
	core.ActiveHub.Mu.RLock()
	for _, p := range core.ActiveHub.Players {
		// check if listening to channel
		listening := false
		for _, ch := range p.ListeningChannels {
			if ch == channel {
				listening = true
				break
			}
		}
		if listening || p.ActiveChannel == channel {
			targets = append(targets, p)
		}
	}
	core.ActiveHub.Mu.RUnlock()

	if len(targets) == 0 {
		return
	}

	// External speakers are not connected players: sid 0 with the name inline
	packetToSend := buildRelayPacket(seq, core.AudioTypeRadio, 0, senderName, nil, audioData)

	if udpConn == nil {
		return
	}

	for _, targetPlayer := range targets {
		targetAddr := targetPlayer.SafeGetUDPAddr()
		if targetAddr == nil {
			continue
		}
		_, _ = udpConn.WriteToUDP(packetToSend, targetAddr)
	}
}

// SetAarRecordingTarget updates the active recording status of a target
func SetAarRecordingTarget(target string, active bool) {
	aarMu.Lock()
	if active {
		activeRecordingTargets[target] = true
	} else {
		delete(activeRecordingTargets, target)
	}
	aarMu.Unlock()
}

// GetAarRecordingStatus returns a copy of the active recording targets
func GetAarRecordingStatus() map[string]bool {
	aarMu.Lock()
	defer aarMu.Unlock()
	status := make(map[string]bool)
	for k, v := range activeRecordingTargets {
		status[k] = v
	}
	return status
}
