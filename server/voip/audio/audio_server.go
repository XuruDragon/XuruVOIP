package audio

import (
	"encoding/binary"
	"fmt"
	"math"
	"net"
	"os"
	"path/filepath"
	"runtime"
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

func init() {
	// A recording stops when its speaker leaves, even while still talking.
	core.OnPlayerRemoved = stopRecordingSession
}

// RecordingSession is an AAR recording of one speaker; mu guards the files, closed and LastLogTime.
type RecordingSession struct {
	mu          sync.Mutex
	closed      bool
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
	audioPingLimit.StartEviction(core.LimiterSweepInterval, core.LimiterMaxIdle)

	pool := newUDPWorkerPool(runtime.NumCPU(), udpQueueSize, handleUDPPacket)
	defer pool.close()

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
		pool.submit(packet, remoteAddr)
	}
}

// udpQueueSize bounds the datagrams waiting for a worker; extra datagrams are dropped.
const udpQueueSize = 1024

type udpDatagram struct {
	data []byte
	addr *net.UDPAddr
}

// udpWorkerPool processes datagrams on a fixed number of goroutines fed by a bounded queue.
type udpWorkerPool struct {
	queue  chan udpDatagram
	handle func([]byte, *net.UDPAddr)
	wg     sync.WaitGroup
}

// udpDropped counts datagrams dropped because the worker queue was full.
var udpDropped atomic.Uint64

func newUDPWorkerPool(workers, queueSize int, handle func([]byte, *net.UDPAddr)) *udpWorkerPool {
	if workers < 1 {
		workers = 1
	}
	pool := &udpWorkerPool{
		queue:  make(chan udpDatagram, queueSize),
		handle: handle,
	}
	pool.wg.Add(workers)
	for i := 0; i < workers; i++ {
		go pool.work()
	}
	return pool
}

func (wp *udpWorkerPool) work() {
	defer wp.wg.Done()
	for d := range wp.queue {
		wp.process(d)
	}
}

// process handles one datagram so that a panic only loses that packet.
func (wp *udpWorkerPool) process(d udpDatagram) {
	defer core.RecoverPanic("UDP packet")
	wp.handle(d.data, d.addr)
}

// submit queues a datagram without blocking and reports whether it was accepted.
func (wp *udpWorkerPool) submit(data []byte, addr *net.UDPAddr) bool {
	select {
	case wp.queue <- udpDatagram{data: data, addr: addr}:
		return true
	default:
		udpDropped.Add(1)
		return false
	}
}

// close stops the workers once the queued datagrams are handled. Only the reader may call it.
func (wp *udpWorkerPool) close() {
	close(wp.queue)
	wp.wg.Wait()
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

		if dropped := udpDropped.Swap(0); dropped > 0 {
			core.Log(fmt.Sprintf("[STATS] %d UDP datagram(s) dropped (worker queue full)", dropped), core.ColorOrange)
		}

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

// rejectLogLimit keeps UDP rejection logs to one line per source IP per window.
var rejectLogLimit = core.NewLogLimiter(10 * time.Second)

// logReject logs a UDP rejection unless ip was already logged within the rate-limit window.
func logReject(ip, msg, color string) {
	if rejectLogLimit.Allow(ip, time.Now()) {
		core.Log(msg, color)
	}
}

// handleRegisterPacket processes [0x10] [protocol u8] [sid u16 LE] [ticket 32].
// UDP source addresses are spoofable: the audio lockout is separate from the position
// lockout so a forged register can never block a websocket login.
func handleRegisterPacket(packet []byte, remoteAddr *net.UDPAddr) {
	ip := remoteAddr.IP.String()
	if len(packet) < 2 {
		return
	}
	if core.AudioLockout.IsBanned(ip) {
		logReject(ip, fmt.Sprintf("REJECT UDP Audio: IP %s temporarily banned", ip), core.ColorRed)
		return
	}

	protocol := int(packet[1])
	if protocol < core.MinProtocolVersion || protocol > core.MaxProtocolVersion {
		logReject(ip, fmt.Sprintf("REJECT UDP Audio: Unsupported protocol %d from %s", protocol, ip), core.ColorOrange)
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
		// Never log ticket values. Only a wrong ticket for a connected sid counts as a failure.
		if player != nil {
			core.AudioLockout.RecordFailure(ip)
		}
		logReject(ip, fmt.Sprintf("REJECT UDP Audio: Invalid sid or ticket from %s (sid %d)", ip, sid), core.ColorRed)
		sendUDP(core.BuildRegisterReject(core.RejectInvalidTicket), remoteAddr)
	case core.AudioRegisterExpired:
		logReject(ip, fmt.Sprintf("REJECT UDP Audio: Expired ticket from %s (client: %s)", ip, player.Name), core.ColorRed)
		sendUDP(core.BuildRegisterReject(core.RejectInvalidTicket), remoteAddr)
	case core.AudioRegisterAddressMismatch:
		logReject(ip, fmt.Sprintf("REJECT UDP Audio: Ticket of %s already bound to another address (from %s)", player.Name, ip), core.ColorRed)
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
	if sid == 0 {
		size += 1 + min(len(inlineName), 255)
	}
	if audioType == core.AudioTypeProximity {
		size += 1 + 4 + 4
		if prox.Spatial {
			size += 12
		}
	}
	size += len(opus)
	return appendRelayPacket(make([]byte, 0, size), seq, audioType, sid, inlineName, prox, opus)
}

// relayHeaderMax is the largest relay header without an inline name.
const relayHeaderMax = 1 + 2 + 1 + 2 + 1 + 4 + 4 + 12

// appendRelayPacket appends the relayed audio datagram described by buildRelayPacket to pkt.
func appendRelayPacket(pkt []byte, seq uint16, audioType byte, sid uint16, inlineName string, prox *proximityMeta, opus []byte) []byte {
	var nameBytes []byte
	if sid == 0 {
		nameBytes = []byte(inlineName)
		if len(nameBytes) > 255 {
			nameBytes = nameBytes[:255]
		}
	}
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
	sender := core.ActiveHub.PlayerByUDPAddr(remoteAddr)
	if sender == nil || sender.SID == 0 {
		// Drop packets from unregistered UDP addresses
		return
	}
	senderName := sender.Name
	senderSID := sender.SID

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

		if targetKey != "" && len(audioData) > 0 {
			recordAudio(sender, remoteAddr, targetKey, channelVal, audioType, audioData)
		}
	}

	// Update player talking state
	var broadcastTalkingMsg bool
	isTalkingVal := len(audioData) > 0
	if isTalkingVal {
		broadcastTalkingMsg = sender.MarkTalking(time.Now())
	} else {
		broadcastTalkingMsg = sender.MarkSilent()
	}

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
				senderPos := sender.Pos
				for _, p := range core.ActiveHub.Players {
					if p.Name != senderName && p.SafeGetUDPAddr() != nil && p.Pos != nil &&
						p.Pos.ContainerID == senderPos.ContainerID && p.Pos.Zone == senderPos.Zone &&
						core.SameShard(senderPos, p.Pos) {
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
		type proxTarget struct {
			addr  *net.UDPAddr
			pos   core.Position
			short bool
		}
		proxTargets := make([]proxTarget, 0, len(targets))
		core.ActiveHub.Mu.RLock()
		if sender.Pos == nil {
			core.ActiveHub.Mu.RUnlock()
			return
		}
		senderPos := *sender.Pos
		senderProxShort := sender.ProxShort
		for _, targetPlayer := range targets {
			// The position may have been cleared since the proximity query
			if targetPlayer.Pos == nil {
				continue
			}
			proxTargets = append(proxTargets, proxTarget{
				addr:  targetPlayer.SafeGetUDPAddr(),
				pos:   *targetPlayer.Pos,
				short: targetPlayer.ProxShort,
			})
		}
		core.ActiveHub.Mu.RUnlock()

		// WriteToUDP copies the datagram, so one buffer is reused for every recipient.
		buf := make([]byte, 0, relayHeaderMax+len(audioData))
		for i := range proxTargets {
			target := &proxTargets[i]
			if target.addr == nil {
				continue
			}

			// Distance in the shared frame, and the speaker position in the listener's local frame
			// (direction is approximate when the parent frame was used, distance is exact)
			dist, speaker, ok := core.RelativeFrame(&senderPos, &target.pos)
			if !ok {
				continue
			}

			meta := &proximityMeta{
				Spatial:  core.SpatialAudioEnabled,
				Distance: float32(dist),
				MaxRange: float32(core.ProximityRange(senderProxShort, target.short)),
				X:        float32(speaker[0]),
				Y:        float32(speaker[1]),
				Z:        float32(speaker[2]),
			}
			if !meta.finite() {
				continue
			}

			buf = appendRelayPacket(buf[:0], seq, core.AudioTypeProximity, senderSID, "", meta, audioData)
			_, _ = udpConn.WriteToUDP(buf, target.addr)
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

		core.ActiveHub.Mu.RLock()
		now := time.Now()
		for _, player := range core.ActiveHub.Players {
			if player.StopTalkingIfIdle(now, 400*time.Millisecond) {
				timedOutPlayers = append(timedOutPlayers, player.Name)
			}
		}
		core.ActiveHub.Mu.RUnlock()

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

// recordingFor returns the session of sender for an active target, creating its files outside aarMu when needed.
func recordingFor(sender *core.ActivePlayer, remoteAddr *net.UDPAddr, targetKey, channel string, audioType byte) *RecordingSession {
	name := sender.Name
	aarMu.Lock()
	active := activeRecordingTargets[targetKey]
	session := activeRecordings[name]
	aarMu.Unlock()
	if !active {
		return nil
	}
	if session != nil {
		return session
	}

	id := core.GenerateRandomString(16)
	recDir := filepath.Join(core.ResolveDataDir(), "recordings")
	_ = os.MkdirAll(recDir, 0755)
	writer, err := NewOggWriter(filepath.Join(recDir, id+".ogg"))
	if err != nil {
		return nil
	}
	posFile, _ := os.Create(filepath.Join(recDir, id+"_positions.jsonl"))
	created := &RecordingSession{
		Writer:      writer,
		ID:          id,
		PlayerName:  name,
		StartTime:   time.Now(),
		Channel:     channel,
		AudioType:   int(audioType),
		FilePath:    filepath.Join("recordings", id+".ogg"),
		PosFile:     posFile,
		LastLogTime: time.Now().Add(-500 * time.Millisecond),
	}

	aarMu.Lock()
	existing := activeRecordings[name]
	if existing == nil {
		activeRecordings[name] = created
	}
	aarMu.Unlock()
	if existing != nil {
		discardRecording(created)
		return existing
	}
	// The speaker may have left while the files were created: its removal hook could not see this session.
	if core.ActiveHub.PlayerByUDPAddr(remoteAddr) != sender {
		stopRecordingSession(name)
		return nil
	}
	return created
}

// recordAudio appends one Opus frame of sender to its recording, with a position line every 500 ms.
func recordAudio(sender *core.ActivePlayer, remoteAddr *net.UDPAddr, targetKey, channel string, audioType byte, audioData []byte) {
	session := recordingFor(sender, remoteAddr, targetKey, channel, audioType)
	if session == nil {
		return
	}

	core.ActiveHub.Mu.RLock()
	var pos core.Position
	if sender.Pos != nil {
		pos = *sender.Pos
	}
	core.ActiveHub.Mu.RUnlock()

	session.mu.Lock()
	defer session.mu.Unlock()
	if session.closed {
		return
	}
	_ = session.Writer.WriteOpusPacket(audioData)
	if session.PosFile != nil && time.Since(session.LastLogTime) >= 500*time.Millisecond {
		session.LastLogTime = time.Now()
		offsetMs := time.Since(session.StartTime).Milliseconds()
		logLine := fmt.Sprintf("{\"t\": %d, \"x\": %f, \"y\": %f, \"z\": %f, \"zone\": %q}\n", offsetMs, pos.X, pos.Y, pos.Z, pos.Zone)
		_, _ = session.PosFile.WriteString(logLine)
	}
}

// closeFiles closes the session files once and reports whether this call closed them.
func (s *RecordingSession) closeFiles() bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.closed {
		return false
	}
	s.closed = true
	_ = s.Writer.Close()
	if s.PosFile != nil {
		_ = s.PosFile.Close()
	}
	return true
}

// discardRecording closes and deletes the files of a session that was never published.
func discardRecording(s *RecordingSession) {
	s.closeFiles()
	_ = os.Remove(filepath.Join(core.ResolveDataDir(), s.FilePath))
	_ = os.Remove(filepath.Join(core.ResolveDataDir(), "recordings", s.ID+"_positions.jsonl"))
}

func stopRecordingSession(playerName string) {
	aarMu.Lock()
	session, exists := activeRecordings[playerName]
	if exists {
		delete(activeRecordings, playerName)
		aarMu.Unlock()

		if !session.closeFiles() {
			return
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
			discardRecording(session)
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
