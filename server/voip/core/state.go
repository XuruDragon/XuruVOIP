package core

import (
	"math"
	"net"
	"strings"
	"sync"
	"time"

	"github.com/gorilla/websocket"
)

var OnPlayerChannelChanged func(name string, profile string, newChannel string)

// ActivePlayer represents the runtime state of a connected player
type ActivePlayer struct {
	Name              string
	SID               uint16 // Session ID used to identify the speaker in relayed audio
	Protocol          int    // Wire protocol version announced in join
	ClientVersion     string // Client application version announced in join
	PosConn           *websocket.Conn
	PosMu             sync.Mutex
	UDPAddr           *net.UDPAddr
	UDPAddrMu         sync.RWMutex
	Pos               *Position
	HelmetOn          bool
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
	IsTalking         bool
	LastTalkTime      time.Time
	IsRadioRepeater   bool
	repeaterMu        sync.RWMutex
	Language          string
	HailState         int
	HailPeer          string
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

// SafeGetUDPAddr returns the player's UDP address in a thread-safe manner
func (p *ActivePlayer) SafeGetUDPAddr() *net.UDPAddr {
	p.UDPAddrMu.RLock()
	defer p.UDPAddrMu.RUnlock()
	return p.UDPAddr
}

// SafeSetUDPAddr sets the player's UDP address in a thread-safe manner
func (p *ActivePlayer) SafeSetUDPAddr(addr *net.UDPAddr) {
	p.UDPAddrMu.Lock()
	defer p.UDPAddrMu.Unlock()
	p.UDPAddr = addr
}

// SafeWritePosJSON writes a JSON message to PosConn in a thread-safe manner
func (p *ActivePlayer) SafeWritePosJSON(msg interface{}) error {
	p.PosMu.Lock()
	defer p.PosMu.Unlock()
	if p.PosConn == nil {
		return websocket.ErrCloseSent
	}
	return p.PosConn.WriteJSON(msg)
}

// AdminSession represents a connected administrator connection
type AdminSession struct {
	Conn        *websocket.Conn
	mu          sync.Mutex
	ConnectedAt time.Time
}

// SafeWriteJSON writes a JSON message to Admin connection in a thread-safe manner
func (a *AdminSession) SafeWriteJSON(msg interface{}) error {
	a.mu.Lock()
	defer a.mu.Unlock()
	if a.Conn == nil {
		return websocket.ErrCloseSent
	}
	return a.Conn.WriteJSON(msg)
}

// Hub manages all connected clients (players & admins) and global server state
type Hub struct {
	Players       map[string]*ActivePlayer
	Admins        map[*websocket.Conn]*AdminSession
	AnonymousMode bool
	Mu            sync.RWMutex
	lastSID       uint16
}

// Global Hub instance
var ActiveHub = Hub{
	Players: make(map[string]*ActivePlayer),
	Admins:  make(map[*websocket.Conn]*AdminSession),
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

	player.UDPAddrMu.Lock()
	defer player.UDPAddrMu.Unlock()
	if player.UDPAddr != nil {
		if player.UDPAddr.String() == addr.String() {
			return player, AudioRegisterKeepalive
		}
		return player, AudioRegisterAddressMismatch
	}
	if now.After(player.TicketExpires) {
		return player, AudioRegisterExpired
	}
	player.UDPAddr = addr
	return player, AudioRegisterBound
}

// RegisterPlayer registers or updates a player upon joining the positions server.
// It issues a new audio ticket, clears any previous UDP address binding and returns
// the ticket along with the player's session ID.
func (h *Hub) RegisterPlayer(name string, conn *websocket.Conn, initialChannel string, ip string, hwid string, language string, protocol int, clientVersion string) (string, uint16) {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	// If player already exists, preserve their existing fields (like position and profile)
	p, exists := h.Players[name]
	ticket := GenerateRandomString(32)
	expires := time.Now().Add(120 * time.Second)

	// Load persistence
	persist, hasPersist := DBGetPlayerState(name)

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
		// Close previous position socket if it exists to avoid leakage
		p.PosMu.Lock()
		if p.PosConn != nil && p.PosConn != conn {
			_ = p.PosConn.Close()
		}
		p.PosConn = conn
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
		p.SafeSetUDPAddr(nil)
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
	_ = DBSavePlayerState(name, pRef.Profile, pRef.ActiveChannel, pRef.ListeningChannels)

	return ticket, pRef.SID
}

// UnregisterPosConn unregisters a player's position socket and cleans up
func (h *Hub) UnregisterPosConn(conn *websocket.Conn) (string, bool) {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	for name, p := range h.Players {
		p.PosMu.Lock()
		isMatch := (p.PosConn == conn)
		if isMatch {
			p.PosConn = nil
		}
		p.PosMu.Unlock()
		if isMatch {
			h.disconnectCallHelperLocked(name)
			if EnableIntercom && p.Pos != nil && p.Pos.ContainerID != "" {
				h.handleIntercomTransition(p, p.Pos.ContainerID, "")
			}
			delete(h.Players, name)
			return name, true // Fully left
		}
	}
	return "", false
}

// KickPlayer forcibly disconnects a player by closing their sockets
func (h *Hub) KickPlayer(name string) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.PosMu.Lock()
	if p.PosConn != nil {
		_ = p.PosConn.Close()
		p.PosConn = nil
	}
	p.PosMu.Unlock()

	delete(h.Players, name)
	return true
}

// KickIP forcibly disconnects any player connecting from the specified IP address
func (h *Hub) KickIP(ip string) {
	h.Mu.Lock()
	defer h.Mu.Unlock()
	ipClean := cleanIP(ip)
	if ipClean == "" {
		return
	}
	for name, p := range h.Players {
		if cleanIP(p.IP) == ipClean {
			p.PosMu.Lock()
			if p.PosConn != nil {
				_ = p.PosConn.Close()
				p.PosConn = nil
			}
			p.PosMu.Unlock()
			delete(h.Players, name)
		}
	}
}

// KickHwid forcibly disconnects any player sharing the specified hardware ID
func (h *Hub) KickHwid(hwid string) {
	h.Mu.Lock()
	defer h.Mu.Unlock()
	hwid = strings.TrimSpace(hwid)
	if hwid == "" {
		return
	}
	for name, p := range h.Players {
		if strings.EqualFold(p.Hwid, hwid) {
			p.PosMu.Lock()
			if p.PosConn != nil {
				_ = p.PosConn.Close()
				p.PosConn = nil
			}
			p.PosMu.Unlock()
			delete(h.Players, name)
		}
	}
}

// UpdatePosition updates a player's coordinate state
func (h *Hub) UpdatePosition(name string, pos Position) bool {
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
			dx := pos.X - peer.Pos.X
			dy := pos.Y - peer.Pos.Y
			dz := pos.Z - peer.Pos.Z
			dist := math.Sqrt(dx*dx + dy*dy + dz*dz)
			if dist > 5000.0 {
				p.HailState = HailStateIdle
				p.HailPeer = ""
				peer.HailState = HailStateIdle
				peer.HailPeer = ""
				_ = p.SafeWritePosJSON(MsgHailDisconnected{
					Type:   "hail_disconnected",
					Reason: "out_of_range",
				})
				_ = peer.SafeWritePosJSON(MsgHailDisconnected{
					Type:   "hail_disconnected",
					Reason: "out_of_range",
				})
			}
		}
	}

	if EnableIntercom {
		h.handleIntercomTransition(p, oldContainerID, pos.ContainerID)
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
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.ActiveChannel = channel
	p.LastSeen = time.Now()
	_ = DBSavePlayerState(name, p.Profile, p.ActiveChannel, p.ListeningChannels)
	if OnPlayerChannelChanged != nil {
		SafeGo("OnPlayerChannelChanged", func() { OnPlayerChannelChanged(name, p.Profile, channel) })
	}
	return true
}

// UpdateListeningChannels updates a player's listening radio channels
func (h *Hub) UpdateListeningChannels(name string, channels []string) bool {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.ListeningChannels = channels
	p.LastSeen = time.Now()
	_ = DBSavePlayerState(name, p.Profile, p.ActiveChannel, p.ListeningChannels)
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
	h.Mu.Lock()
	defer h.Mu.Unlock()

	p, exists := h.Players[name]
	if !exists {
		return false
	}

	p.Profile = profile
	_ = DBSavePlayerState(name, p.Profile, p.ActiveChannel, p.ListeningChannels)
	return true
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
			IsTalking:         p.IsTalking,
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
			IsTalking:         p.IsTalking,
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

		// Calculate 3D Euclidean distance
		dx := sender.Pos.X - p.Pos.X
		dy := sender.Pos.Y - p.Pos.Y
		dz := sender.Pos.Z - p.Pos.Z
		dist := math.Sqrt(dx*dx + dy*dy + dz*dz)

		// Set max audible range (10m if whisper/short is active on either, 50m default)
		maxRange := 50.0
		if sender.ProxShort || p.ProxShort {
			maxRange = 10.0
		}

		if dist <= maxRange {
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

// BroadcastPosMessage sends a JSON message to all position clients except sender
func (h *Hub) BroadcastPosMessage(senderName string, msg interface{}) {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	for name, p := range h.Players {
		if name == senderName || p.PosConn == nil {
			continue
		}
		_ = p.SafeWritePosJSON(msg)
	}
}

// BroadcastPosMessageToAll sends a JSON message to all position clients and all admins
func (h *Hub) BroadcastPosMessageToAll(msg interface{}) {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	for _, p := range h.Players {
		if p.PosConn != nil {
			_ = p.SafeWritePosJSON(msg)
		}
	}
	for _, admin := range h.Admins {
		if admin.Conn != nil {
			_ = admin.SafeWriteJSON(msg)
		}
	}
}

// CleanupTimeouts checks for players who haven't sent coordinates/pings within timeout window
func (h *Hub) CleanupTimeouts(timeout time.Duration) []string {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	var timedOut []string
	now := time.Now()
	for name, p := range h.Players {
		if now.Sub(p.LastSeen) > timeout {
			timedOut = append(timedOut, name)
			h.disconnectCallHelperLocked(name)
			p.PosMu.Lock()
			if p.PosConn != nil {
				_ = p.PosConn.Close()
				p.PosConn = nil
			}
			p.PosMu.Unlock()
			delete(h.Players, name)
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
		ConnectedAt: time.Now(),
	}
	h.Admins[conn] = session
	return session
}

// UnregisterAdmin unregisters an admin session
func (h *Hub) UnregisterAdmin(conn *websocket.Conn) {
	h.Mu.Lock()
	defer h.Mu.Unlock()
	delete(h.Admins, conn)
}

// BroadcastLog sends a push log message to all active admin clients
func (h *Hub) BroadcastLog(msg string, color string) {
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	if len(h.Admins) == 0 {
		return
	}

	payload := MsgLogPush{
		Type:  "log",
		Msg:   msg,
		Color: color,
		TS:    time.Now().Format("15:04:05.000"),
	}

	for _, admin := range h.Admins {
		_ = admin.SafeWriteJSON(payload)
	}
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
	h.Mu.RLock()
	defer h.Mu.RUnlock()

	for _, admin := range h.Admins {
		if admin.Conn != nil {
			_ = admin.SafeWriteJSON(msg)
		}
	}
}

// Shutdown closes all active player connections and admin WebSocket connections cleanly
func (h *Hub) Shutdown() {
	h.Mu.Lock()
	defer h.Mu.Unlock()
	for _, p := range h.Players {
		p.PosMu.Lock()
		if p.PosConn != nil {
			_ = p.PosConn.Close()
			p.PosConn = nil
		}
		p.PosMu.Unlock()
	}
	for conn := range h.Admins {
		_ = conn.Close()
	}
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

// handleIntercomTransition manages player subscription and lifecycle of dynamic ship intercom channels
func (h *Hub) handleIntercomTransition(p *ActivePlayer, oldContainerID, newContainerID string) {
	if oldContainerID == newContainerID {
		return
	}

	// 1. Leave old container intercom if we were in one
	if oldContainerID != "" {
		oldChanName := "Intercom_" + oldContainerID
		p.ListeningChannels = removeStringSlice(p.ListeningChannels, oldChanName)
		if p.ActiveChannel == oldChanName {
			p.ActiveChannel = "General"
		}
		_ = DBSavePlayerState(p.Name, p.Profile, p.ActiveChannel, p.ListeningChannels)

		// Check if anyone else is left in the old ship
		shipEmpty := true
		for _, other := range h.Players {
			if other.Name != p.Name && other.Pos != nil && other.Pos.ContainerID == oldContainerID {
				shipEmpty = false
				break
			}
		}

		if shipEmpty {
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
		newChanName := "Intercom_" + newContainerID

		// Cancel any pending deletion timer
		ActiveIntercoms.mu.Lock()
		if t, ok := ActiveIntercoms.deletions[newChanName]; ok {
			t.Stop()
			delete(ActiveIntercoms.deletions, newChanName)
		}
		ActiveIntercoms.mu.Unlock()

		// Create channel if it doesn't exist
		channelExists := false
		for _, ch := range ServerConfig.ChannelsList {
			if ch == newChanName {
				channelExists = true
				break
			}
		}

		if !channelExists {
			ServerConfig.ChannelsList = append(ServerConfig.ChannelsList, newChanName)
			h.broadcastChannelsListLocked()
		}

		// Add to p's listening channels
		if !containsStringSlice(p.ListeningChannels, newChanName) {
			p.ListeningChannels = append(p.ListeningChannels, newChanName)
			_ = DBSavePlayerState(p.Name, p.Profile, p.ActiveChannel, p.ListeningChannels)
		}
	}
}

func (h *Hub) deleteIntercomChannel(chanName string) {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	// Double check if anyone has re-entered in the meantime
	containerID := strings.TrimPrefix(chanName, "Intercom_")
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

	// Remove from ServerConfig.ChannelsList
	newList := make([]string, 0, len(ServerConfig.ChannelsList))
	for _, ch := range ServerConfig.ChannelsList {
		if ch != chanName {
			newList = append(newList, ch)
		}
	}
	ServerConfig.ChannelsList = newList

	// Clean up from players' active/listening channels in memory
	for _, p := range h.Players {
		p.ListeningChannels = removeStringSlice(p.ListeningChannels, chanName)
		if p.ActiveChannel == chanName {
			p.ActiveChannel = "General"
		}
	}

	ActiveIntercoms.mu.Lock()
	delete(ActiveIntercoms.deletions, chanName)
	ActiveIntercoms.mu.Unlock()

	h.broadcastChannelsListLocked()
}

func (h *Hub) broadcastChannelsListLocked() {
	msg := struct {
		Type     string   `json:"type"`
		Channels []string `json:"channels"`
	}{
		Type:     "channels_list",
		Channels: ServerConfig.ChannelsList,
	}
	for _, p := range h.Players {
		_ = p.SafeWritePosJSON(msg)
	}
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

func (h *Hub) disconnectCallHelperLocked(name string) {
	p, ok := h.Players[name]
	if !ok || p.HailState == HailStateIdle || p.HailPeer == "" {
		return
	}
	peer, ok2 := h.Players[p.HailPeer]
	if ok2 && peer.HailPeer == name {
		peer.HailState = HailStateIdle
		peer.HailPeer = ""
		_ = peer.SafeWritePosJSON(MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "peer_disconnected",
		})
	}
	p.HailState = HailStateIdle
	p.HailPeer = ""
}

func (h *Hub) HandleHailRequest(senderName string, targetName string) {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	sender, ok1 := h.Players[senderName]
	target, ok2 := h.Players[targetName]

	if !ok1 {
		return
	}
	if !ok2 {
		_ = sender.SafeWritePosJSON(MsgHailError{
			Type:   "hail_error",
			Reason: "target_offline",
		})
		return
	}

	// Distance check: within 5,000m
	if sender.Pos == nil || target.Pos == nil || sender.Pos.Zone != target.Pos.Zone {
		_ = sender.SafeWritePosJSON(MsgHailError{
			Type:   "hail_error",
			Reason: "out_of_range",
		})
		return
	}

	dx := sender.Pos.X - target.Pos.X
	dy := sender.Pos.Y - target.Pos.Y
	dz := sender.Pos.Z - target.Pos.Z
	dist := math.Sqrt(dx*dx + dy*dy + dz*dz)

	if dist > 5000.0 {
		_ = sender.SafeWritePosJSON(MsgHailError{
			Type:   "hail_error",
			Reason: "out_of_range",
		})
		return
	}

	// Busy check
	if target.HailState != HailStateIdle {
		_ = sender.SafeWritePosJSON(MsgHailError{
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

	// Send messages
	_ = sender.SafeWritePosJSON(MsgHailRinging{
		Type: "hail_ringing",
		Peer: targetName,
	})
	_ = target.SafeWritePosJSON(MsgHailIncoming{
		Type: "hail_incoming",
		Peer: senderName,
	})
}

func (h *Hub) HandleHailAccept(name string) {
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
		_ = player.SafeWritePosJSON(MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "peer_unavailable",
		})
		return
	}

	// Connect them!
	player.HailState = HailStateConnected
	peer.HailState = HailStateConnected

	_ = player.SafeWritePosJSON(MsgHailConnected{
		Type: "hail_connected",
		Peer: peerName,
	})
	_ = peer.SafeWritePosJSON(MsgHailConnected{
		Type: "hail_connected",
		Peer: name,
	})
}

func (h *Hub) HandleHailDecline(name string) {
	h.Mu.Lock()
	defer h.Mu.Unlock()

	player, ok := h.Players[name]
	if !ok || player.HailState == HailStateIdle {
		return
	}

	peerName := player.HailPeer
	player.HailState = HailStateIdle
	player.HailPeer = ""

	_ = player.SafeWritePosJSON(MsgHailDisconnected{
		Type:   "hail_disconnected",
		Reason: "ended",
	})

	peer, ok2 := h.Players[peerName]
	if ok2 && peer.HailPeer == name {
		peer.HailState = HailStateIdle
		peer.HailPeer = ""
		_ = peer.SafeWritePosJSON(MsgHailDisconnected{
			Type:   "hail_disconnected",
			Reason: "declined_or_ended",
		})
	}
}
