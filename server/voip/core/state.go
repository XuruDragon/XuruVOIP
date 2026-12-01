package core

import (
	"fmt"
	"net"
	"net/netip"
	"slices"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/gorilla/websocket"
)

// OnPlayerChannelChanged runs after an active channel change; seq increases so a handler can drop late, older changes.
var OnPlayerChannelChanged func(name string, profile string, newChannel string, seq uint64)

// channelChangeSeq numbers active channel changes; it is incremented under Hub.Mu.
var channelChangeSeq atomic.Uint64

// OnPlayerRemoved runs outside Hub.Mu after each removal and must be set before the servers start.
var OnPlayerRemoved func(name string)

// Hail call settings.
const (
	// HailRange is the maximum distance in meters between two players of the same zone for a hail call.
	HailRange = 5000.0
)

// HailRingTimeout is how long a hail rings before both sides return to idle.
var HailRingTimeout = 30 * time.Second

// intercomLogLimit keeps intercom limit warnings to one line per minute and kind.
var intercomLogLimit = NewLogLimiter(time.Minute)

// ActivePlayer represents the runtime state of a connected player
type ActivePlayer struct {
	Name          string
	SID           uint16 // Session ID used to identify the speaker in relayed audio
	Protocol      int    // Wire protocol version announced in join
	ClientVersion string // Client application version announced in join
	// PosConn and writer are written under both Hub.Mu (write) and PosMu.
	PosConn   *websocket.Conn
	PosMu     sync.Mutex
	writer    *connWriter
	UDPAddr   *net.UDPAddr
	UDPAddrMu sync.RWMutex
	Pos       *Position
	HelmetOn  bool
	// ActiveChannel and ListeningChannels are copy-on-write: never modify a published slice in place.
	ActiveChannel     string
	ListeningChannels []string
	Profile           string
	ProxShort         bool
	ScOnline          bool
	LastSeen          time.Time
	AudioTicket       string
	TicketExpires     time.Time
	IP                string
	Hwid              string
	talking           atomic.Bool
	lastTalkNano      atomic.Int64
	IsRadioRepeater   bool
	repeaterMu        sync.RWMutex
	Language          string
	HailState         int
	HailPeer          string
	// hailGen identifies the current hail call; guarded by Hub.Mu.
	hailGen uint64
}

// GetIsRadioRepeater returns whether the player acts as a radio repeater
func (p *ActivePlayer) GetIsRadioRepeater() bool {
	p.repeaterMu.RLock()
	defer p.repeaterMu.RUnlock()
	return p.IsRadioRepeater
}

// SetIsRadioRepeater sets whether the player acts as a radio repeater
func (p *ActivePlayer) SetIsRadioRepeater(active bool) {
	p.repeaterMu.Lock()
	defer p.repeaterMu.Unlock()
	p.IsRadioRepeater = active
}

// IsTalking reports whether the player is currently sending voice.
func (p *ActivePlayer) IsTalking() bool {
	return p.talking.Load()
}

// MarkTalking records voice activity at now and reports whether the player just started talking.
func (p *ActivePlayer) MarkTalking(now time.Time) bool {
	p.lastTalkNano.Store(now.UnixNano())
	return p.talking.CompareAndSwap(false, true)
}

// MarkSilent reports whether the player just stopped talking.
func (p *ActivePlayer) MarkSilent() bool {
	return p.talking.CompareAndSwap(true, false)
}

// StopTalkingIfIdle stops the talking state when no voice was received for longer than idle.
// It reports whether the state changed.
func (p *ActivePlayer) StopTalkingIfIdle(now time.Time, idle time.Duration) bool {
	if !p.talking.Load() || now.UnixNano()-p.lastTalkNano.Load() <= int64(idle) {
		return false
	}
	return p.talking.CompareAndSwap(true, false)
}

// SafeGetUDPAddr returns the player's UDP address in a thread-safe manner
func (p *ActivePlayer) SafeGetUDPAddr() *net.UDPAddr {
	p.UDPAddrMu.RLock()
	defer p.UDPAddrMu.RUnlock()
	return p.UDPAddr
}

// SafeSetUDPAddr sets the player's UDP address in a thread-safe manner.
// It does not update the hub address index; server code binds addresses through the Hub.
func (p *ActivePlayer) SafeSetUDPAddr(addr *net.UDPAddr) {
	p.UDPAddrMu.Lock()
	defer p.UDPAddrMu.Unlock()
	p.UDPAddr = addr
}

// SafeWritePosJSON queues a JSON message for the player's position connection without blocking
func (p *ActivePlayer) SafeWritePosJSON(msg interface{}) error {
	data, err := encodeJSON(msg)
	if err != nil {
		return err
	}
	return p.sendRaw(data)
}

func (p *ActivePlayer) sendRaw(data []byte) error {
	p.PosMu.Lock()
	w := p.writer
	p.PosMu.Unlock()
	if w == nil || !w.send(data) {
		return websocket.ErrCloseSent
	}
	return nil
}

// AdminSession represents a connected administrator connection
type AdminSession struct {
	Conn        *websocket.Conn
	writer      *connWriter
	ConnectedAt time.Time
}

// SafeWriteJSON queues a JSON message for the admin connection without blocking
func (a *AdminSession) SafeWriteJSON(msg interface{}) error {
	data, err := encodeJSON(msg)
	if err != nil {
		return err
	}
	return a.sendRaw(data)
}

func (a *AdminSession) sendRaw(data []byte) error {
	if a.writer == nil || !a.writer.send(data) {
		return websocket.ErrCloseSent
	}
	return nil
}

// Hub manages all connected clients (players & admins) and global server state
type Hub struct {
	Players       map[string]*ActivePlayer
	Admins        map[*websocket.Conn]*AdminSession
	AnonymousMode bool
	Mu            sync.RWMutex
	lastSID       uint16
	hailGen       uint64

	// udpIndex maps a bound audio address to its player. Lock order: Mu, then udpMu.
	// A nil index is rebuilt from Players on first use.
	udpMu    sync.RWMutex
	udpIndex map[netip.AddrPort]*ActivePlayer
}

// Global Hub instance
var ActiveHub = Hub{
	Players: make(map[string]*ActivePlayer),
	Admins:  make(map[*websocket.Conn]*AdminSession),
}

// directMsg is a message for a single player.
type directMsg struct {
	p   *ActivePlayer
	msg interface{}
}

// playerSave is a player persistence write captured under Hub.Mu.
type playerSave struct {
	seq       uint64
	name      string
	profile   string
	active    string
	listening []string
}

// hubEffects collects the network and database work produced under Hub.Mu so that it runs after unlocking.
type hubEffects struct {
	direct    []directMsg
	toPlayers []interface{}
	toAll     []interface{}
	saves     []playerSave
	writers   []*connWriter
	forget    []*websocket.Conn
	logs      []string
	removed   []string
}

// warn queues a warning log line once per minute for key. Log takes Hub.Mu, so it runs after unlocking.
func (fx *hubEffects) warn(key, msg string) {
	if intercomLogLimit.Allow(key, time.Now()) {
		fx.logs = append(fx.logs, msg)
	}
}

func (fx *hubEffects) send(p *ActivePlayer, msg interface{}) {
	fx.direct = append(fx.direct, directMsg{p: p, msg: msg})
}

// save captures the persisted fields of p. Caller holds Hub.Mu for writing.
func (fx *hubEffects) save(p *ActivePlayer) {
	fx.saves = append(fx.saves, playerSave{
		seq:       playerSaveSeq.Add(1),
		name:      p.Name,
		profile:   p.Profile,
		active:    p.ActiveChannel,
		listening: p.ListeningChannels,
	})
}

// apply runs the collected effects. It must be called without holding Hub.Mu.
func (h *Hub) apply(fx *hubEffects) {
	for _, w := range fx.writers {
		w.close()
	}
	for _, conn := range fx.forget {
		if PosLimit != nil {
			PosLimit.Forget(conn)
		}
	}
	for _, m := range fx.direct {
		_ = m.p.SafeWritePosJSON(m.msg)
	}
	for _, msg := range fx.toPlayers {
		h.broadcastToPlayers("", msg)
	}
	for _, msg := range fx.toAll {
		h.BroadcastPosMessageToAll(msg)
	}
	for _, s := range fx.saves {
		persistPlayerSave(s)
	}
	if hook := OnPlayerRemoved; hook != nil {
		for _, name := range fx.removed {
			hook(name)
		}
	}
	for _, msg := range fx.logs {
		Log(msg, ColorOrange)
	}
}

var (
	playerSaveSeq atomic.Uint64
	persistMu     sync.Mutex
	persistedSeq  = make(map[string]uint64)
)

// persistPlayerSave writes s unless a later capture for the same player was already written.
func persistPlayerSave(s playerSave) {
	persistMu.Lock()
	defer persistMu.Unlock()
	if s.seq <= persistedSeq[s.name] {
		return
	}
	persistedSeq[s.name] = s.seq
	_ = DBSavePlayerState(s.name, s.profile, s.active, s.listening)
}

// udpKey normalizes addr so that IPv4 and IPv4-mapped IPv6 forms of the same address match.
func udpKey(addr *net.UDPAddr) netip.AddrPort {
	ap := addr.AddrPort()
	return netip.AddrPortFrom(ap.Addr().Unmap(), ap.Port())
}

// ensureUDPIndexLocked builds the address index when missing. Caller holds Mu (read or write) and udpMu for writing.
func (h *Hub) ensureUDPIndexLocked() {
	if h.udpIndex != nil {
		return
	}
	h.udpIndex = make(map[netip.AddrPort]*ActivePlayer, len(h.Players))
	for _, p := range h.Players {
		if addr := p.SafeGetUDPAddr(); addr != nil {
			h.udpIndex[udpKey(addr)] = p
		}
	}
}

// setUDPAddrLocked binds p to addr (nil clears the binding) and updates the address index. Caller holds Mu.
func (h *Hub) setUDPAddrLocked(p *ActivePlayer, addr *net.UDPAddr) {
	p.UDPAddrMu.Lock()
	old := p.UDPAddr
	p.UDPAddr = addr
	p.UDPAddrMu.Unlock()
	h.updateUDPIndex(p, old, addr)
}

// updateUDPIndex moves p from old to addr in the address index. Caller holds Mu.
func (h *Hub) updateUDPIndex(p *ActivePlayer, old, addr *net.UDPAddr) {
	h.udpMu.Lock()
	defer h.udpMu.Unlock()
	h.ensureUDPIndexLocked()
	if old != nil {
		if k := udpKey(old); h.udpIndex[k] == p {
			delete(h.udpIndex, k)
		}
	}
	if addr != nil {
		h.udpIndex[udpKey(addr)] = p
	}
}

// PlayerByUDPAddr returns the player bound to addr, or nil. It does not take Hub.Mu once the index exists.
func (h *Hub) PlayerByUDPAddr(addr *net.UDPAddr) *ActivePlayer {
	if addr == nil {
		return nil
	}
	key := udpKey(addr)
	h.udpMu.RLock()
	built := h.udpIndex != nil
	p := h.udpIndex[key]
	h.udpMu.RUnlock()
	if built {
		return p
	}
	h.Mu.RLock()
	defer h.Mu.RUnlock()
	h.udpMu.Lock()
	defer h.udpMu.Unlock()
	h.ensureUDPIndexLocked()
	return h.udpIndex[key]
}

// allocateSIDLocked returns a session ID in 1..65535 not used by any connected player.
// IDs are handed out in rotating order so that a freed ID is not reused immediately.
// Returns 0 if every ID is taken. Caller must hold h.Mu for writing.
func (h *Hub) allocateSIDLocked() uint16 {
	used := make(map[uint16]bool, len(h.Players))
	for _, p := range h.Players {
		if p.SID != 0 {
			used[p.SID] = true
		}
	}
	candidate := h.lastSID
	for i := 0; i < 65535; i++ {
		candidate++
		if candidate == 0 {
			candidate = 1
		}
		if !used[candidate] {
			h.lastSID = candidate
			return candidate
		}
	}
	return 0
}

// GetPlayerBySID returns the connected player owning the given session ID, or nil.
func (h *Hub) GetPlayerBySID(sid uint16) *ActivePlayer {
	if sid == 0 {
		return nil
	}
	h.Mu.RLock()
	defer h.Mu.RUnlock()
	for _, p := range h.Players {
		if p.SID == sid {
			return p
		}
	}
	return nil
}

// AudioRegisterResult is the outcome of an audio Register validation.
type AudioRegisterResult int

const (
	// AudioRegisterBound means the ticket was valid and the source address is now bound.
	AudioRegisterBound AudioRegisterResult = iota
	// AudioRegisterKeepalive means the source address was already bound to this session.
	AudioRegisterKeepalive
	// AudioRegisterInvalid means the sid is unknown or the ticket does not match.
	AudioRegisterInvalid
	// AudioRegisterExpired means the ticket is valid but expired and not bound yet.
	AudioRegisterExpired
	// AudioRegisterAddressMismatch means the ticket is already bound to another address.
	AudioRegisterAddressMismatch
)

// VerifyAudioRegister validates an audio Register (sid + ticket) coming from addr and
// binds the ticket to addr when allowed. The first valid Register binds the address
// while the ticket has not expired; afterwards only the bound address is accepted,
// even after expiry (keepalive). Never log ticket values.
func (h *Hub) VerifyAudioRegister(sid uint16, ticket string, addr *net.UDPAddr, now time.Time) (*ActivePlayer, AudioRegisterResult) {
	if sid == 0 || addr == nil {
		return nil, AudioRegisterInvalid
	}
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	var player *ActivePlayer
	for _, p := range h.Players {
		if p.SID == sid {
			player = p
			break
		}
	}
	if player == nil || player.AudioTicket == "" || !ConstantTimeCompare(ticket, player.AudioTicket) {
		return player, AudioRegisterInvalid
	}

	key := udpKey(addr)
	player.UDPAddrMu.Lock()
	if player.UDPAddr != nil {
		bound := udpKey(player.UDPAddr) == key
		player.UDPAddrMu.Unlock()
		if bound {
			return player, AudioRegisterKeepalive
		}
		return player, AudioRegisterAddressMismatch
	}
	if now.After(player.TicketExpires) {
		player.UDPAddrMu.Unlock()
		return player, AudioRegisterExpired
	}
	player.UDPAddr = addr
	player.UDPAddrMu.Unlock()
	// Clearing a binding needs Mu for writing, so the address cannot change before the index update.
	h.updateUDPIndex(player, nil, addr)
	return player, AudioRegisterBound
}

// RegisterPlayer registers or updates a player upon joining the positions server.
// It issues a new audio ticket, clears any previous UDP address binding and returns
// the ticket along with the player's session ID.
func (h *Hub) RegisterPlayer(name string, conn *websocket.Conn, initialChannel string, ip string, hwid string, language string, protocol int, clientVersion string) (string, uint16) {
	// Load persistence before locking the hub.
	persist, hasPersist := DBGetPlayerState(name)

	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	// If player already exists, preserve their existing fields (like position and profile)
	p, exists := h.Players[name]
	ticket := GenerateRandomString(32)
	expires := time.Now().Add(120 * time.Second)

	activeChan := initialChannel
	var listenChans []string
	profile := ""

	if hasPersist {
		if persist.ActiveChannel != "" {
			activeChan = persist.ActiveChannel
		}
		listenChans = persist.ListeningChannels
		profile = persist.Profile
	}

	if len(listenChans) == 0 {
		listenChans = []string{"General"}
	}

	if exists {
		// Replace the previous position socket to avoid leakage
		p.PosMu.Lock()
		if p.PosConn != conn {
			if p.writer != nil {
				fx.writers = append(fx.writers, p.writer)
			} else if p.PosConn != nil {
				_ = p.PosConn.Close()
			}
			if p.PosConn != nil {
				fx.forget = append(fx.forget, p.PosConn)
			}
			p.PosConn = conn
			p.writer = h.newPlayerWriter(conn)
		}
		p.PosMu.Unlock()
		// Keep current runtime active channel, listening channels, and profile if they are already set
		// But if they are empty, we can use the persistent/initial ones.
		if p.ActiveChannel == "" {
			p.ActiveChannel = activeChan
		}
		if len(p.ListeningChannels) == 0 {
			p.ListeningChannels = listenChans
		}
		if p.Profile == "" {
			p.Profile = profile
		}
		p.LastSeen = time.Now()
		p.AudioTicket = ticket
		p.TicketExpires = expires
		p.ScOnline = true
		p.IP = ip
		p.Hwid = hwid
		p.Language = language
		p.Protocol = protocol
		p.ClientVersion = clientVersion
		// A new join issues a new ticket and clears the UDP address binding.
		h.setUDPAddrLocked(p, nil)
		if p.SID == 0 {
			p.SID = h.allocateSIDLocked()
		}
	} else {
		h.Players[name] = &ActivePlayer{
			Name:              name,
			SID:               h.allocateSIDLocked(),
			Protocol:          protocol,
			ClientVersion:     clientVersion,
			PosConn:           conn,
			writer:            h.newPlayerWriter(conn),
			ActiveChannel:     activeChan,
			ListeningChannels: listenChans,
			Profile:           profile,
			LastSeen:          time.Now(),
			AudioTicket:       ticket,
			TicketExpires:     expires,
			ScOnline:          true,
			IP:                ip,
			Hwid:              hwid,
			Language:          language,
		}
	}

	pRef := h.Players[name]
	fx.save(pRef)

	return ticket, pRef.SID
}

// newPlayerWriter starts the writer of a player connection; a slow consumer leaves through the normal removal path.
func (h *Hub) newPlayerWriter(conn *websocket.Conn) *connWriter {
	if conn == nil {
		return nil
	}
	return newConnWriter(conn, PingInterval, func() {
		if name, ok := h.UnregisterPosConn(conn); ok {
			Log(fmt.Sprintf("LEAVE: %s (connection too slow)", name), ColorOrange)
		}
	})
}

// removePlayerLocked removes a connected player: hail and intercom cleanup, connection close,
// rate limiter and UDP binding release, and a "leave" broadcast once unlocked.
// Caller holds h.Mu for writing. It reports whether the player existed.
func (h *Hub) removePlayerLocked(name string, fx *hubEffects) bool {
	p, ok := h.Players[name]
	if !ok {
		return false
	}
	h.disconnectCallHelperLocked(name, fx)
	if EnableIntercom && p.Pos != nil && p.Pos.ContainerID != "" {
		h.handleIntercomTransition(p, p.Pos.ContainerID, "", fx)
	}
	delete(h.Players, name)

	p.PosMu.Lock()
	conn, w := p.PosConn, p.writer
	p.PosConn, p.writer = nil, nil
	p.PosMu.Unlock()
	if w != nil {
		fx.writers = append(fx.writers, w)
	} else if conn != nil {
		_ = conn.Close()
	}
	if conn != nil {
		fx.forget = append(fx.forget, conn)
	}
	h.setUDPAddrLocked(p, nil)
	fx.toAll = append(fx.toAll, MsgPlayerLeave{Type: "leave", Name: name})
	fx.removed = append(fx.removed, name)
	return true
}

// RemovePlayer removes a connected player through the common leave path and reports whether it existed.
func (h *Hub) RemovePlayer(name string) bool {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()
	return h.removePlayerLocked(name, &fx)
}

// UnregisterPosConn removes the player owning the given position socket.
// It returns the player name and true when a player was removed.
func (h *Hub) UnregisterPosConn(conn *websocket.Conn) (string, bool) {
	if conn == nil {
		return "", false
	}
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	for name, p := range h.Players {
		p.PosMu.Lock()
		isMatch := p.PosConn == conn
		p.PosMu.Unlock()
		if isMatch {
			h.removePlayerLocked(name, &fx)
			return name, true
		}
	}
	return "", false
}

// KickPlayer forcibly disconnects a player
func (h *Hub) KickPlayer(name string) bool {
	return h.RemovePlayer(name)
}

// KickIP forcibly disconnects any player connecting from the specified IP address
func (h *Hub) KickIP(ip string) {
	ipClean := cleanIP(ip)
	if ipClean == "" {
		return
	}
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()
	for name, p := range h.Players {
		if cleanIP(p.IP) == ipClean {
			h.removePlayerLocked(name, &fx)
		}
	}
}

// KickHwid forcibly disconnects any player sharing the specified hardware ID
func (h *Hub) KickHwid(hwid string) {
	hwid = strings.TrimSpace(hwid)
	if hwid == "" {
		return
	}
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()
	for name, p := range h.Players {
		if strings.EqualFold(p.Hwid, hwid) {
			h.removePlayerLocked(name, &fx)
		}
	}
}

// UpdatePosition updates a player's coordinate state
func (h *Hub) UpdatePosition(name string, pos Position) bool {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	oldContainerID := ""
	if p.Pos != nil {
		oldContainerID = p.Pos.ContainerID
	}

	p.Pos = &pos
	p.LastSeen = time.Now()

	if p.HailState == HailStateConnected && p.HailPeer != "" {
		peer, ok := h.Players[p.HailPeer]
		if ok && peer.HailState == HailStateConnected && peer.Pos != nil {
			if !hailInRange(&pos, peer.Pos) {
				endHailOutOfRangeLocked(p, peer, &fx)
			}
		}
	}

	if EnableIntercom {
		h.handleIntercomTransition(p, oldContainerID, pos.ContainerID, &fx)
	}

	return true
}

// endHailOutOfRangeLocked ends the connected call between p and peer. Caller holds h.Mu for writing.
func endHailOutOfRangeLocked(p, peer *ActivePlayer, fx *hubEffects) {
	p.HailState = HailStateIdle
	p.HailPeer = ""
	peer.HailState = HailStateIdle
	peer.HailPeer = ""
	fx.send(p, MsgHailDisconnected{
		Type:   "hail_disconnected",
		Reason: "out_of_range",
	})
	fx.send(peer, MsgHailDisconnected{
		Type:   "hail_disconnected",
		Reason: "out_of_range",
	})
}

// ClearPosition forgets a player's position (the player left the game world): the player is removed from
// proximity, a connected hail call ends and the ship intercom is left. Radio is unaffected.
// Returns false when the player is unknown or had no position.
func (h *Hub) ClearPosition(name string) bool {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}
	p.LastSeen = time.Now()
	if p.Pos == nil {
		return false
	}

	oldContainerID := p.Pos.ContainerID
	p.Pos = nil

	if p.HailState == HailStateConnected && p.HailPeer != "" {
		if peer, ok := h.Players[p.HailPeer]; ok && peer.HailState == HailStateConnected {
			endHailOutOfRangeLocked(p, peer, &fx)
		}
	}

	if EnableIntercom {
		h.handleIntercomTransition(p, oldContainerID, "", &fx)
	}

	return true
}

// UpdateActivity updates a player's last seen timestamp to prevent timeouts
func (h *Hub) UpdateActivity(name string) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}
	p.LastSeen = time.Now()
	return true
}

// UpdateHelmet updates a player's helmet state
func (h *Hub) UpdateHelmet(name string, helmetOn bool) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.HelmetOn = helmetOn
	p.LastSeen = time.Now()
	return true
}

// UpdateChannel updates a player's radio channel
func (h *Hub) UpdateChannel(name string, channel string) bool {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.ActiveChannel = channel
	p.LastSeen = time.Now()
	fx.save(p)
	if hook := OnPlayerChannelChanged; hook != nil {
		profile := p.Profile
		seq := channelChangeSeq.Add(1)
		SafeGo("OnPlayerChannelChanged", func() { hook(name, profile, channel, seq) })
	}
	return true
}

// UpdateListeningChannels updates a player's listening radio channels
func (h *Hub) UpdateListeningChannels(name string, channels []string) bool {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.ListeningChannels = channels
	p.LastSeen = time.Now()
	fx.save(p)
	return true
}

// UpdateProxShort updates a player's proximity short status
func (h *Hub) UpdateProxShort(name string, active bool) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.ProxShort = active
	p.LastSeen = time.Now()
	return true
}

// UpdateRadioRepeater updates a player's radio repeater status
func (h *Hub) UpdateRadioRepeater(name string, active bool) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.SetIsRadioRepeater(active)
	p.LastSeen = time.Now()
	return true
}

// UpdateScOnline updates a player's Star Citizen online status
func (h *Hub) UpdateScOnline(name string, online bool) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.ScOnline = online
	p.LastSeen = time.Now()
	return true
}

// AssignProfile sets a player's profile (role)
func (h *Hub) AssignProfile(name string, profile string) bool {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.Profile = profile
	fx.save(p)
	return true
}

// RenameChannel moves every player from channel oldName to newName, persists them and notifies everyone.
func (h *Hub) RenameChannel(oldName, newName string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	for _, p := range h.Players {
		modified := false
		if p.ActiveChannel == oldName {
			p.ActiveChannel = newName
			modified = true
			fx.toAll = append(fx.toAll, MsgPlayerChannel{
				Type:    "player_channel",
				Name:    p.Name,
				Channel: newName,
			})
		}
		if slices.Contains(p.ListeningChannels, oldName) {
			listening := slices.Clone(p.ListeningChannels)
			for idx, ch := range listening {
				if ch == oldName {
					listening[idx] = newName
				}
			}
			p.ListeningChannels = listening
			modified = true
		}
		if modified {
			fx.save(p)
		}
	}
}

// RemoveChannel moves players of channel name to General, drops it from listening lists, persists and notifies.
func (h *Hub) RemoveChannel(name string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	for _, p := range h.Players {
		modified := false
		if p.ActiveChannel == name {
			p.ActiveChannel = "General"
			modified = true
			fx.toAll = append(fx.toAll, MsgPlayerChannel{
				Type:    "player_channel",
				Name:    p.Name,
				Channel: "General",
			})
		}
		var remaining []string
		for _, ch := range p.ListeningChannels {
			if ch != name {
				remaining = append(remaining, ch)
			} else {
				modified = true
			}
		}
		if modified {
			p.ListeningChannels = remaining
			fx.save(p)
		}
	}
}

// RenameProfile moves every player from profile oldName to newName, persists them and notifies everyone.
func (h *Hub) RenameProfile(oldName, newName string) {
	h.replaceProfile(oldName, newName)
}

// ClearProfile removes profile name from every player holding it, persists them and notifies everyone.
func (h *Hub) ClearProfile(name string) {
	h.replaceProfile(name, "")
}

func (h *Hub) replaceProfile(oldName, newName string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	for _, p := range h.Players {
		if p.Profile == oldName {
			p.Profile = newName
			fx.save(p)
			fx.toAll = append(fx.toAll, MsgPlayerProfile{
				Type:    "player_profile",
				Name:    p.Name,
				Profile: newName,
			})
		}
	}
}

// GetPlayerStateList returns the states of all players except the sender
func (h *Hub) GetPlayerStateList(excludeName string) []PlayerState {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	var states []PlayerState
	for name, p := range h.Players {
		if name == excludeName {
			continue
		}
		states = append(states, PlayerState{
			Name:              p.Name,
			SID:               p.SID,
			Pos:               p.Pos,
			HelmetOn:          p.HelmetOn,
			ActiveChannel:     p.ActiveChannel,
			ListeningChannels: p.ListeningChannels,
			Profile:           p.Profile,
			ProxShort:         p.ProxShort,
			ScOnline:          p.ScOnline,
			IsTalking:         p.IsTalking(),
			IsRadioRepeater:   p.GetIsRadioRepeater(),
			Language:          p.Language,
		})
	}
	return states
}

// GetAllPlayerStates returns the states of all registered players
func (h *Hub) GetAllPlayerStates() []PlayerState {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	var states []PlayerState
	for _, p := range h.Players {
		states = append(states, PlayerState{
			Name:              p.Name,
			SID:               p.SID,
			Pos:               p.Pos,
			HelmetOn:          p.HelmetOn,
			ActiveChannel:     p.ActiveChannel,
			ListeningChannels: p.ListeningChannels,
			Profile:           p.Profile,
			ProxShort:         p.ProxShort,
			ScOnline:          p.ScOnline,
			IsTalking:         p.IsTalking(),
			IsRadioRepeater:   p.GetIsRadioRepeater(),
			Language:          p.Language,
			ClientVersion:     p.ClientVersion,
		})
	}
	return states
}

func isEvaZone(zone string) bool {
	lower := strings.ToLower(zone)
	if lower == "planetary_system_stanton" {
		return true
	}
	if strings.Contains(lower, "space") || strings.Contains(lower, "orbit") || strings.Contains(lower, "void") {
		excluded := []string{"ship", "facility", "station", "hangar", "interior", "cabin", "deck", "chamber", "room", "corridor", "airlock", "cockpit", "habitation", "hab"}
		for _, ex := range excluded {
			if strings.Contains(lower, ex) {
				return false
			}
		}
		return true
	}
	return false
}

// GetAudioPlayersInProximity returns the players within proximity of sender
func (h *Hub) GetAudioPlayersInProximity(senderName string) []*ActivePlayer {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	sender, exists := h.Players[senderName]
	if !exists || sender.Pos == nil {
		return nil
	}

	if EnableEvaMuting && isEvaZone(sender.Pos.Zone) {
		return nil
	}

	var players []*ActivePlayer
	for name, p := range h.Players {
		if name == senderName || p.SafeGetUDPAddr() == nil || p.Pos == nil {
			continue
		}

		if EnableEvaMuting && isEvaZone(p.Pos.Zone) {
			continue
		}

		// Proximity filtering: must be in same container
		if sender.Pos.ContainerID != p.Pos.ContainerID {
			continue
		}

		// Same shard, then same local zone or same parent frame (see RelativeFrame)
		dist, _, ok := RelativeFrame(sender.Pos, p.Pos)
		if !ok {
			continue
		}

		// Max audible range (10m if whisper/short is active on either, 50m default)
		if dist <= ProximityRange(sender.ProxShort, p.ProxShort) {
			players = append(players, p)
		}
	}
	return players
}

// GetAudioPlayersInRadioChannel returns the players listening to the sender's active channel
func (h *Hub) GetAudioPlayersInRadioChannel(senderName string) []*ActivePlayer {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	sender, exists := h.Players[senderName]
	if !exists || sender.ActiveChannel == "" {
		return nil
	}

	var players []*ActivePlayer
	for name, p := range h.Players {
		if name == senderName || p.SafeGetUDPAddr() == nil {
			continue
		}

		isListening := (p.ActiveChannel == sender.ActiveChannel)
		if !isListening {
			for _, ch := range p.ListeningChannels {
				if ch == sender.ActiveChannel {
					isListening = true
					break
				}
			}
		}

		if isListening {
			players = append(players, p)
		}
	}
	return players
}

// GetAudioPlayersInProfile returns the players sharing the sender's profile
func (h *Hub) GetAudioPlayersInProfile(senderName string) []*ActivePlayer {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	sender, exists := h.Players[senderName]
	if !exists || sender.Profile == "" {
		return nil
	}

	var players []*ActivePlayer
	for name, p := range h.Players {
		if name == senderName || p.SafeGetUDPAddr() == nil {
			continue
		}
		if p.Profile == sender.Profile {
			players = append(players, p)
		}
	}
	return players
}

// playerTargets returns the players other than excludeName. Network writes happen after the lock is released.
func (h *Hub) playerTargets(excludeName string) []*ActivePlayer {
	h.Mu.RLock()
	defer h.Mu.RUnlock()
	targets := make([]*ActivePlayer, 0, len(h.Players))
	for name, p := range h.Players {
		if name != excludeName {
			targets = append(targets, p)
		}
	}
	return targets
}

func (h *Hub) adminTargets() []*AdminSession {
	h.Mu.RLock()
	defer h.Mu.RUnlock()
	targets := make([]*AdminSession, 0, len(h.Admins))
	for _, a := range h.Admins {
		targets = append(targets, a)
	}
	return targets
}

func (h *Hub) broadcastToPlayers(excludeName string, msg interface{}) {
	data, err := encodeJSON(msg)
	if err != nil {
		return
	}
	for _, p := range h.playerTargets(excludeName) {
		_ = p.sendRaw(data)
	}
}

func (h *Hub) broadcastToAdmins(msg interface{}) {
	data, err := encodeJSON(msg)
	if err != nil {
		return
	}
	for _, a := range h.adminTargets() {
		_ = a.sendRaw(data)
	}
}

// BroadcastPosMessage sends a JSON message to all position clients except sender
func (h *Hub) BroadcastPosMessage(senderName string, msg interface{}) {
	h.broadcastToPlayers(senderName, msg)
}

// BroadcastPosMessageToAll sends a JSON message to all position clients and all admins
func (h *Hub) BroadcastPosMessageToAll(msg interface{}) {
	data, err := encodeJSON(msg)
	if err != nil {
		return
	}
	for _, p := range h.playerTargets("") {
		_ = p.sendRaw(data)
	}
	for _, a := range h.adminTargets() {
		_ = a.sendRaw(data)
	}
}

// CleanupTimeouts removes players who haven't sent coordinates/pings within the timeout window
// through the common leave path and returns their names.
func (h *Hub) CleanupTimeouts(timeout time.Duration) []string {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	var timedOut []string
	now := time.Now()
	for name, p := range h.Players {
		if now.Sub(p.LastSeen) > timeout {
			timedOut = append(timedOut, name)
			h.removePlayerLocked(name, &fx)
		}
	}
	return timedOut
}

// Admin actions

// RegisterAdmin registers a new admin session and returns it.
// All writes to the connection after registration must go through the returned session.
func (h *Hub) RegisterAdmin(conn *websocket.Conn) *AdminSession {
	h.Mu.Lock()
	defer h.Mu.Unlock()
	session := &AdminSession{
		Conn:        conn,
		writer:      newConnWriter(conn, 0, nil),
		ConnectedAt: time.Now(),
	}
	h.Admins[conn] = session
	return session
}

// UnregisterAdmin unregisters an admin session and stops its writer
func (h *Hub) UnregisterAdmin(conn *websocket.Conn) {
	h.Mu.Lock()
	session := h.Admins[conn]
	delete(h.Admins, conn)
	h.Mu.Unlock()
	if session != nil && session.writer != nil {
		session.writer.close()
	}
}

// BroadcastLog sends a push log message to all active admin clients
func (h *Hub) BroadcastLog(msg string, color string) {
	h.Mu.RLock()
	empty := len(h.Admins) == 0
	h.Mu.RUnlock()
	if empty {
		return
	}

	h.broadcastToAdmins(MsgLogPush{
		Type:  "log",
		Msg:   msg,
		Color: color,
		TS:    time.Now().Format("15:04:05.000"),
	})
}

// GetAnonymousMode returns current anonymous mode state
func (h *Hub) GetAnonymousMode() bool {
	h.Mu.RLock()
	defer h.Mu.RUnlock()
	return h.AnonymousMode
}

// SetAnonymousMode sets global anonymous mode and broadcasts to all clients
func (h *Hub) SetAnonymousMode(active bool) {
	h.Mu.Lock()
	h.AnonymousMode = active
	h.Mu.Unlock()

	h.BroadcastPosMessageToAll(MsgAnonymousMode{
		Type:   "anonymous_mode",
		Active: active,
	})
}

// BroadcastToAdmins sends a JSON message to all active admin clients
func (h *Hub) BroadcastToAdmins(msg interface{}) {
	h.broadcastToAdmins(msg)
}

// Shutdown closes all active player connections and admin WebSocket connections
func (h *Hub) Shutdown() {
	var fx hubEffects
	h.Mu.Lock()
	for _, p := range h.Players {
		p.PosMu.Lock()
		if p.writer != nil {
			fx.writers = append(fx.writers, p.writer)
		} else if p.PosConn != nil {
			_ = p.PosConn.Close()
		}
		p.PosConn = nil
		p.writer = nil
		p.PosMu.Unlock()
	}
	for conn, session := range h.Admins {
		if session.writer != nil {
			fx.writers = append(fx.writers, session.writer)
		} else {
			_ = conn.Close()
		}
	}
	h.Mu.Unlock()
	h.apply(&fx)
}

// IntercomManager keeps track of dynamic ship intercom channel deletion countdown timers
type IntercomManager struct {
	mu        sync.Mutex
	deletions map[string]*time.Timer
}

var ActiveIntercoms = IntercomManager{
	deletions: make(map[string]*time.Timer),
}

func isShipZone(zone string) bool {
	lower := strings.ToLower(zone)
	shipKeywords := []string{
		"aegis", "anvil", "drake", "misc", "rsi", "origin", "crusader", "argo", "banu", "esperia", "consolidated", "gatac",
		"carrack", "reclaimer", "hammerhead", "starfarer", "freelancer", "caterpillar", "cutlass", "constellation", "avenger",
		"gladius", "arrow", "sabre", "valkyrie", "prowler", "vanguard", "buccaneer", "herald", "prospector", "mole",
		"ship_", "vehicle_",
	}
	for _, kw := range shipKeywords {
		if strings.Contains(lower, kw) {
			return true
		}
	}
	return false
}

// handleIntercomTransition manages player subscription and lifecycle of dynamic ship intercom channels.
// Caller holds h.Mu for writing.
func (h *Hub) handleIntercomTransition(p *ActivePlayer, oldContainerID, newContainerID string, fx *hubEffects) {
	if oldContainerID == newContainerID {
		return
	}

	// 1. Leave old container intercom if we were in one
	if oldContainerID != "" {
		oldChanName := IntercomPrefix + oldContainerID
		p.ListeningChannels = removeStringSlice(p.ListeningChannels, oldChanName)
		if p.ActiveChannel == oldChanName {
			p.ActiveChannel = "General"
		}
		fx.save(p)

		// Check if anyone else is left in the old ship
		shipEmpty := true
		for _, other := range h.Players {
			if other.Name != p.Name && other.Pos != nil && other.Pos.ContainerID == oldContainerID {
				shipEmpty = false
				break
			}
		}

		if shipEmpty && intercomExists(oldChanName) {
			// Start 5-minute countdown to delete the intercom channel
			ActiveIntercoms.mu.Lock()
			if t, ok := ActiveIntercoms.deletions[oldChanName]; ok {
				t.Stop()
			}
			ActiveIntercoms.deletions[oldChanName] = time.AfterFunc(5*time.Minute, func() {
				defer RecoverPanic("intercom deletion timer")
				h.deleteIntercomChannel(oldChanName)
			})
			ActiveIntercoms.mu.Unlock()
		}
	}

	// 2. Join new container intercom if we are entering one and it's a ship
	if newContainerID != "" && isShipZone(p.Pos.Zone) {
		if len(newContainerID) > MaxIntercomContainerIDLen {
			fx.warn("intercom_id", fmt.Sprintf("Intercom not created: container ID longer than %d characters (player %s)", MaxIntercomContainerIDLen, p.Name))
			return
		}
		newChanName := IntercomPrefix + newContainerID

		// Cancel any pending deletion timer
		ActiveIntercoms.mu.Lock()
		if t, ok := ActiveIntercoms.deletions[newChanName]; ok {
			t.Stop()
			delete(ActiveIntercoms.deletions, newChanName)
		}
		ActiveIntercoms.mu.Unlock()

		// Create channel if it doesn't exist
		channels, added, listed := addIntercomChannel(newChanName)
		if !listed {
			fx.warn("intercom_cap", fmt.Sprintf("Intercom not created: limit of %d live intercom channels reached", MaxIntercomChannels))
			return
		}
		if added {
			fx.toPlayers = append(fx.toPlayers, MsgChannelsList{
				Type:     "channels_list",
				Channels: channels,
			})
		}

		// Add to p's listening channels
		if !containsStringSlice(p.ListeningChannels, newChanName) {
			p.ListeningChannels = append(slices.Clip(p.ListeningChannels), newChanName)
			fx.save(p)
		}
	}
}

func (h *Hub) deleteIntercomChannel(chanName string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	// Double check if anyone has re-entered in the meantime
	containerID := strings.TrimPrefix(chanName, IntercomPrefix)
	shipEmpty := true
	for _, p := range h.Players {
		if p.Pos != nil && p.Pos.ContainerID == containerID {
			shipEmpty = false
			break
		}
	}

	if !shipEmpty {
		// Someone re-entered, cancel deletion
		ActiveIntercoms.mu.Lock()
		delete(ActiveIntercoms.deletions, chanName)
		ActiveIntercoms.mu.Unlock()
		return
	}

	channels := removeIntercomChannel(chanName)

	// Move players off the deleted channel, notify and persist them
	for _, p := range h.Players {
		modified := containsStringSlice(p.ListeningChannels, chanName)
		p.ListeningChannels = removeStringSlice(p.ListeningChannels, chanName)
		if p.ActiveChannel == chanName {
			p.ActiveChannel = "General"
			modified = true
			fx.toAll = append(fx.toAll, MsgPlayerChannel{
				Type:    "player_channel",
				Name:    p.Name,
				Channel: "General",
			})
		}
		if modified {
			fx.save(p)
		}
	}

	ActiveIntercoms.mu.Lock()
	delete(ActiveIntercoms.deletions, chanName)
	ActiveIntercoms.mu.Unlock()

	fx.toPlayers = append(fx.toPlayers, MsgChannelsList{
		Type:     "channels_list",
		Channels: channels,
	})
}

func removeStringSlice(slice []string, s string) []string {
	res := make([]string, 0, len(slice))
	for _, x := range slice {
		if x != s {
			res = append(res, x)
		}
	}
	return res
}

func containsStringSlice(slice []string, s string) bool {
	for _, x := range slice {
		if x == s {
			return true
		}
	}
	return false
}

// disconnectCallHelperLocked resets the hail state of name and its peer. Caller holds h.Mu for writing.
func (h *Hub) disconnectCallHelperLocked(name string, fx *hubEffects) {
	p, ok := h.Players[name]
	if !ok || p.HailState == HailStateIdle || p.HailPeer == "" {
		return
	}
	peer, ok2 := h.Players[p.HailPeer]
	if ok2 && peer.HailPeer == name {
		peer.HailState = HailStateIdle
		peer.HailPeer = ""
		fx.send(peer, MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "peer_disconnected",
		})
	}
	p.HailState = HailStateIdle
	p.HailPeer = ""
}

func (h *Hub) HandleHailRequest(senderName string, targetName string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	sender, ok1 := h.Players[senderName]
	target, ok2 := h.Players[targetName]

	if !ok1 {
		return
	}
	// A sender already ringing or in a call is ignored: a hail_error would reset its client to idle.
	if sender.HailState != HailStateIdle {
		return
	}
	if !ok2 || strings.EqualFold(senderName, targetName) {
		fx.send(sender, MsgHailError{
			Type:   "hail_error",
			Reason: "target_offline",
		})
		return
	}

	if !hailInRange(sender.Pos, target.Pos) {
		fx.send(sender, MsgHailError{
			Type:   "hail_error",
			Reason: "out_of_range",
		})
		return
	}

	// Busy check
	if target.HailState != HailStateIdle {
		fx.send(sender, MsgHailError{
			Type:   "hail_error",
			Reason: "busy",
		})
		return
	}

	// Set states
	sender.HailState = HailStateOutgoing
	sender.HailPeer = targetName
	target.HailState = HailStateIncoming
	target.HailPeer = senderName
	h.hailGen++
	gen := h.hailGen
	sender.hailGen = gen
	target.hailGen = gen
	time.AfterFunc(HailRingTimeout, func() {
		defer RecoverPanic("hail ring timeout")
		h.expireHail(senderName, targetName, gen)
	})

	// Send messages
	fx.send(sender, MsgHailRinging{
		Type: "hail_ringing",
		Peer: targetName,
	})
	fx.send(target, MsgHailIncoming{
		Type: "hail_incoming",
		Peer: senderName,
	})
}

// hailInRange applies to call setup and calls in progress: comparable positions (same shard, same local zone
// or same parent frame, see RelativeFrame) within HailRange.
func hailInRange(a, b *Position) bool {
	dist, _, ok := RelativeFrame(a, b)
	return ok && dist <= HailRange
}

// expireHail ends the hail call gen when it is still ringing.
func (h *Hub) expireHail(callerName, targetName string, gen uint64) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	caller, ok := h.Players[callerName]
	if !ok || caller.hailGen != gen || caller.HailState != HailStateOutgoing || caller.HailPeer != targetName {
		return
	}
	caller.HailState = HailStateIdle
	caller.HailPeer = ""
	fx.send(caller, MsgHailDisconnected{
		Type:   "hail_disconnected",
		Reason: "declined_or_ended",
	})
	target, ok := h.Players[targetName]
	if ok && target.hailGen == gen && target.HailState == HailStateIncoming && target.HailPeer == callerName {
		target.HailState = HailStateIdle
		target.HailPeer = ""
		fx.send(target, MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "declined_or_ended",
		})
	}
}

func (h *Hub) HandleHailAccept(name string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	player, ok := h.Players[name]
	if !ok || player.HailState != HailStateIncoming {
		return
	}

	peerName := player.HailPeer
	peer, ok2 := h.Players[peerName]
	if !ok2 || peer.HailState != HailStateOutgoing || peer.HailPeer != name {
		// peer disconnected or canceled
		player.HailState = HailStateIdle
		player.HailPeer = ""
		fx.send(player, MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "peer_unavailable",
		})
		return
	}

	// Connect them!
	player.HailState = HailStateConnected
	peer.HailState = HailStateConnected

	fx.send(player, MsgHailConnected{
		Type: "hail_connected",
		Peer: peerName,
	})
	fx.send(peer, MsgHailConnected{
		Type: "hail_connected",
		Peer: name,
	})
}

func (h *Hub) HandleHailDecline(name string) {
	var fx hubEffects
	defer h.apply(&fx)
	h.Mu.Lock()
	defer h.Mu.Unlock()

	player, ok := h.Players[name]
	if !ok || player.HailState == HailStateIdle {
		return
	}

	peerName := player.HailPeer
	player.HailState = HailStateIdle
	player.HailPeer = ""

	fx.send(player, MsgHailDisconnected{
		Type:   "hail_disconnected",
		Reason: "ended",
	})

	peer, ok2 := h.Players[peerName]
	if ok2 && peer.HailPeer == name {
		peer.HailState = HailStateIdle
		peer.HailPeer = ""
		fx.send(peer, MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "declined_or_ended",
		})
	}
}
