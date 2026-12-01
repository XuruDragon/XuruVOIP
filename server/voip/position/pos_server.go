package position

import (
	"encoding/json"
	"fmt"
	"math"
	"net"
	"net/http"
	"slices"
	"strings"
	"time"

	"github.com/gorilla/websocket"
	"xuruvoip/server/voip/admin"
	"xuruvoip/server/voip/core"
)

var upgrader = websocket.Upgrader{
	CheckOrigin: func(r *http.Request) bool {
		return true // Allow all origins for local gaming networks
	},
}

// StartPositionsServer starts the position server on the specified port
func StartPositionsServer(port int, certFile, keyFile string) {
	mux := http.NewServeMux()
	admin.RegisterWebAdminHandlers(mux)
	mux.HandleFunc("/", handlePositionsWS)

	server := &http.Server{
		Addr:              fmt.Sprintf("%s:%d", core.BindIP, port),
		Handler:           mux,
		ReadHeaderTimeout: 10 * time.Second,
		IdleTimeout:       120 * time.Second,
	}

	// Start auxiliary UDP ping listener on same port for connection diagnostics
	core.SafeGo("positions UDP ping", func() {
		addr, err := net.ResolveUDPAddr("udp", fmt.Sprintf("%s:%d", core.BindIP, port))
		if err != nil {
			core.Log(fmt.Sprintf("Failed to resolve UDP positions ping address: %v", err), core.ColorRed)
			return
		}
		conn, err := net.ListenUDP("udp", addr)
		if err != nil {
			core.Log(fmt.Sprintf("Failed to listen on UDP positions ping port %d: %v", port, err), core.ColorRed)
			return
		}
		defer conn.Close()
		core.Log(fmt.Sprintf("Starting auxiliary UDP ping listener on positions port %d...", port), core.ColorBlue)
		limiter := core.NewPingLimiter()
		limiter.StartEviction(core.LimiterSweepInterval, core.LimiterMaxIdle)
		servePings(conn, limiter)
	})

	core.Log(fmt.Sprintf("Starting positions server on %s:%d (WSS)...", core.BindIP, port), core.ColorBlue)
	var err error
	if certFile != "" && keyFile != "" {
		err = server.ListenAndServeTLS(certFile, keyFile)
	} else {
		err = server.ListenAndServe()
	}

	if err != nil {
		core.Log(fmt.Sprintf("Positions server error: %v", err), core.ColorRed)
	}
}

func handlePositionsWS(w http.ResponseWriter, r *http.Request) {
	conn, err := upgrader.Upgrade(w, r, nil)
	if err != nil {
		return
	}
	defer conn.Close()
	conn.SetReadLimit(core.MaxPlayerMessageBytes)

	ip := core.ExtractIP(r.RemoteAddr)

	// Check brute force lockout
	if core.PosLockout.IsBanned(ip) {
		core.Log(fmt.Sprintf("REJECT Positions: IP %s temporarily banned", ip), core.ColorRed)
		_ = conn.WriteControl(
			websocket.CloseMessage,
			websocket.FormatCloseMessage(websocket.ClosePolicyViolation, "banned"),
			time.Now().Add(time.Second),
		)
		return
	}

	// 1. Read first authentication/join message (bounded in time)
	_ = conn.SetReadDeadline(time.Now().Add(core.JoinTimeout))
	_, payload, err := conn.ReadMessage()
	if err != nil {
		return
	}
	_ = conn.SetReadDeadline(time.Time{})

	var base core.MessageBase
	if err := json.Unmarshal(payload, &base); err != nil {
		return
	}

	switch base.Type {
	case "auth_admin":
		var msg core.MsgAuthAdmin
		if err := json.Unmarshal(payload, &msg); err != nil {
			return
		}
		handleAdminAuth(conn, ip, msg)

	case "join":
		var msg core.MsgJoin
		if err := json.Unmarshal(payload, &msg); err != nil {
			return
		}
		handlePlayerJoin(conn, ip, msg)

	default:
		_ = conn.WriteControl(
			websocket.CloseMessage,
			websocket.FormatCloseMessage(websocket.ClosePolicyViolation, "invalid_initial_message"),
			time.Now().Add(time.Second),
		)
	}
}

// servePings answers ping datagrams (0x20) with pong (0x21) and drops everything else.
func servePings(conn *net.UDPConn, limiter *core.RateLimiterHub) {
	buf := make([]byte, 2048)
	for {
		n, remoteAddr, err := conn.ReadFromUDP(buf)
		if err != nil {
			if strings.Contains(err.Error(), "use of closed network connection") {
				return
			}
			continue
		}
		reply := core.BuildPong(buf[:n])
		if reply == nil || !limiter.Allow(remoteAddr.IP.String()) {
			continue
		}
		_, _ = conn.WriteToUDP(reply, remoteAddr)
	}
}

// rejectProtocolVersion checks the client protocol version. When it is outside the
// accepted range it sends a version error, closes the connection with code 4001 and
// returns true.
func rejectProtocolVersion(conn *websocket.Conn, ip string, msg core.MsgJoin) bool {
	protocol := msg.EffectiveProtocol()
	var reason, message string
	switch {
	case protocol < core.MinProtocolVersion:
		reason = core.ReasonUnsupportedVersion
		message = fmt.Sprintf("Client protocol %d is not supported (server accepts %d to %d). Please update XuruVoip.",
			protocol, core.MinProtocolVersion, core.MaxProtocolVersion)
	case protocol > core.MaxProtocolVersion:
		reason = core.ReasonServerOutdated
		message = fmt.Sprintf("Client protocol %d is newer than this server supports (server accepts %d to %d). The server must be updated.",
			protocol, core.MinProtocolVersion, core.MaxProtocolVersion)
	default:
		return false
	}

	core.Log(fmt.Sprintf("REJECT: %s from %s (client: %q, protocol %d, client version %q)", reason, ip, msg.Name, protocol, msg.ClientVersion), core.ColorOrange)
	_ = conn.WriteJSON(core.MsgError{
		Type:          "error",
		Reason:        reason,
		Message:       message,
		MinProtocol:   core.MinProtocolVersion,
		MaxProtocol:   core.MaxProtocolVersion,
		ServerVersion: core.ServerVersion,
	})
	_ = conn.WriteControl(
		websocket.CloseMessage,
		websocket.FormatCloseMessage(core.CloseCodeVersionMismatch, reason),
		time.Now().Add(time.Second),
	)
	return true
}

func handleAdminAuth(conn *websocket.Conn, ip string, msg core.MsgAuthAdmin) {
	if core.ServerConfig.AdminServerToken != "" && !core.ConstantTimeCompare(msg.ServerPassword, core.ServerConfig.AdminServerToken) {
		core.PosLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT Admin: Incorrect server password from %s (user: %s)", ip, msg.Username), core.ColorRed)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "invalid_server_password",
			Message: "Incorrect server password",
		})
		return
	}

	ok, err := core.AuthenticateAdmin(msg.Username, msg.Password)
	if err != nil || !ok {
		core.PosLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT Admin: Invalid credentials from %s (user: %s)", ip, msg.Username), core.ColorRed)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "invalid_admin_credentials",
			Message: "Invalid administrator credentials",
		})
		return
	}

	// Send admin welcome state
	welcome := core.MsgAdminWelcome{
		Type:          "admin_welcome",
		Channels:      core.Channels(),
		Profiles:      core.Profiles(),
		Players:       core.ActiveHub.GetAllPlayerStates(),
		AnonymousMode: core.ActiveHub.GetAnonymousMode(),
	}
	if err := conn.WriteJSON(welcome); err != nil {
		return
	}

	core.PosLockout.RecordSuccess(ip)
	conn.SetReadLimit(core.MaxAdminMessageBytes)
	session := core.ActiveHub.RegisterAdmin(conn)
	defer core.ActiveHub.UnregisterAdmin(conn)

	core.Log(fmt.Sprintf("ADMIN connected from %s", ip), core.ColorGreen)

	// Admin Command Loop
	for {
		_, payload, err := conn.ReadMessage()
		if err != nil {
			break
		}

		var cmd core.AdminCommand
		if err := json.Unmarshal(payload, &cmd); err != nil {
			continue
		}

		ok, reason := admin.ExecuteAdminCommand(cmd)
		val := admin.ExecuteAdminQuery(cmd)
		response := core.MsgAdminResponse{
			Type:   "admin_response",
			ReqID:  cmd.ReqID,
			Cmd:    cmd.Cmd,
			Ok:     ok,
			Reason: reason,
			Value:  val,
		}
		// Broadcasts write through the session concurrently; never write to conn directly here.
		_ = session.SafeWriteJSON(response)
	}

	core.Log("ADMIN disconnected", core.ColorOrange)
}

func handlePlayerJoin(conn *websocket.Conn, ip string, msg core.MsgJoin) {
	// Protocol version check runs before any authentication.
	if rejectProtocolVersion(conn, ip, msg) {
		return
	}

	if serverToken := core.ServerToken(); !core.IsPublicServer() && serverToken != "" && !core.ConstantTimeCompare(msg.Token, serverToken) {
		core.PosLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT: Invalid token from %s (client: %s)", ip, msg.Name), core.ColorRed)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "invalid_token",
			Message: "Invalid server token",
		})
		return
	}

	// Validate the player name (not counted as an authentication failure)
	name := strings.TrimSpace(msg.Name)
	if !core.IsValidPlayerName(name) {
		core.Log(fmt.Sprintf("REJECT: Invalid player name %q from %s", name, ip), core.ColorOrange)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  core.ReasonInvalidName,
			Message: "Invalid player name: use 3 to 32 characters among letters, digits, '_' and '-', not starting with '__'",
		})
		return
	}

	// Limit capacity
	core.ActiveHub.Mu.RLock()
	playerCount := len(core.ActiveHub.Players)
	core.ActiveHub.Mu.RUnlock()

	if playerCount >= core.MaxPlayers {
		core.Log(fmt.Sprintf("REJECT: Server full from %s (client: %s)", ip, msg.Name), core.ColorOrange)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "server_full",
			Message: fmt.Sprintf("Server full (%d players max)", core.MaxPlayers),
		})
		return
	}

	// Validate channel
	channel := strings.TrimSpace(msg.Channel)
	validCh := "General"
	if core.EnableIntercom && strings.HasPrefix(channel, "Intercom_") {
		validCh = channel
	} else if slices.Contains(core.Channels(), channel) {
		validCh = channel
	}

	if strings.TrimSpace(msg.Password) == "" {
		core.PosLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT: Empty password for player '%s' from %s", name, ip), core.ColorRed)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "invalid_password",
			Message: "User password is required to secure account",
		})
		return
	}

	// Authenticate or auto-register player account
	ok, isBanned, err := core.AuthenticatePlayer(name, msg.Password, validCh, ip, msg.Hwid)
	if err != nil {
		core.PosLockout.RecordFailure(ip)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "db_error",
			Message: "Internal database error",
		})
		return
	}
	if isBanned {
		core.PosLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT: Player '%s' banned (IP: %s, HWID: %s)", name, ip, msg.Hwid), core.ColorOrange)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "player_banned",
			Message: "This player account, IP, or HWID is banned from this server",
		})
		return
	}
	if !ok {
		core.PosLockout.RecordFailure(ip)
		core.Log(fmt.Sprintf("REJECT: Incorrect password for player '%s' from %s", name, ip), core.ColorRed)
		_ = conn.WriteJSON(core.MsgError{
			Type:    "error",
			Reason:  "invalid_password",
			Message: "Incorrect player password",
		})
		return
	}

	// Fully authenticated: clear failure history only now
	core.PosLockout.RecordSuccess(ip)

	// Names are case-insensitive: use the name stored in the database from now on
	if canonical, err := core.DBGetCanonicalUsername(name); err == nil && canonical != "" {
		name = canonical
	} else if err != nil {
		core.Log(fmt.Sprintf("Canonical name lookup failed for '%s': %v", name, err), core.ColorOrange)
	}

	// Register player and issue ticket
	lang := strings.TrimSpace(msg.Language)
	if lang == "" {
		lang = "en"
	}
	protocol := msg.EffectiveProtocol()
	ticket, sid := core.ActiveHub.RegisterPlayer(name, conn, validCh, ip, msg.Hwid, lang, protocol, msg.ClientVersion)

	core.Log(fmt.Sprintf("JOIN Positions: %s (%s, sid %d, protocol %d, client %q)", name, ip, sid, protocol, msg.ClientVersion), core.ColorGreen)

	// Send welcome packet
	core.ActiveHub.Mu.RLock()
	myPlayer, myPlayerExists := core.ActiveHub.Players[name]
	var myActiveChan string
	var myListeningChs []string
	var myProfile string
	if myPlayerExists {
		myActiveChan = myPlayer.ActiveChannel
		myListeningChs = myPlayer.ListeningChannels
		myProfile = myPlayer.Profile
	} else {
		myActiveChan = validCh
	}
	core.ActiveHub.Mu.RUnlock()

	welcome := core.MsgWelcome{
		Type:                  "welcome",
		Players:               core.ActiveHub.GetPlayerStateList(name),
		AnonymousMode:         core.ActiveHub.GetAnonymousMode(),
		Channels:              core.Channels(),
		Profiles:              core.Profiles(),
		MyActiveChannel:       myActiveChan,
		MyListeningChs:        myListeningChs,
		MyProfile:             myProfile,
		AudioTicket:           ticket,
		SpatialAudioSupported: core.SpatialAudioEnabled,
		Protocol:              protocol,
		ServerVersion:         core.ServerVersion,
		MyName:                name,
		MySID:                 sid,
	}

	// The player can only be missing if it was already removed (kick, slow consumer): its connection is closed.
	if !myPlayerExists {
		return
	}
	if err := myPlayer.SafeWritePosJSON(welcome); err != nil {
		core.ActiveHub.UnregisterPosConn(conn)
		return
	}

	isRepeater := myPlayer.GetIsRadioRepeater()
	joinMsg := core.MsgPlayerJoin{
		Type:              "join",
		Name:              name,
		SID:               sid,
		ActiveChannel:     myActiveChan,
		ListeningChannels: myListeningChs,
		Profile:           myProfile,
		ProxShort:         false,
		IsRadioRepeater:   isRepeater,
		Language:          lang,
	}
	core.ActiveHub.BroadcastPosMessage(name, joinMsg)
	core.ActiveHub.BroadcastToAdmins(joinMsg)

	// Keepalive: the writer pings, and any message or pong extends the read deadline.
	extendReadDeadline := func() error {
		return conn.SetReadDeadline(time.Now().Add(core.PlayerReadTimeout))
	}
	_ = extendReadDeadline()
	conn.SetPongHandler(func(string) error { return extendReadDeadline() })

	// Message Loop for this player
	for {
		_, payload, err := conn.ReadMessage()
		if err != nil {
			break
		}
		_ = extendReadDeadline()

		// Rate Limiting
		if !core.PosLimit.Allow(conn) {
			continue
		}

		var base core.MessageBase
		if err := json.Unmarshal(payload, &base); err != nil {
			continue
		}

		switch base.Type {
		case "pos":
			var m core.MsgPos
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			if !validPosition(m.Pos) {
				continue
			}

			if ok := core.ActiveHub.UpdatePosition(name, m.Pos); ok {
				posMsg := core.MsgPlayerPos{
					Type:      "pos",
					Name:      name,
					Pos:       m.Pos,
					TsCapture: m.TsCapture,
				}
				core.ActiveHub.BroadcastPosMessage(name, posMsg)
				core.ActiveHub.BroadcastToAdmins(posMsg)
			}

		case "position_clear":
			if ok := core.ActiveHub.ClearPosition(name); ok {
				clearMsg := core.MsgPositionClear{
					Type: "position_clear",
					Name: name,
				}
				core.ActiveHub.BroadcastPosMessage(name, clearMsg)
				core.ActiveHub.BroadcastToAdmins(clearMsg)
			}

		case "ping":
			core.ActiveHub.UpdateActivity(name)
			core.ActiveHub.Mu.RLock()
			p, ok := core.ActiveHub.Players[name]
			core.ActiveHub.Mu.RUnlock()
			if ok {
				_ = p.SafeWritePosJSON(core.MsgPong{Type: "pong"})
			}

		case "sc_offline":
			if ok := core.ActiveHub.UpdateScOnline(name, false); ok {
				core.Log(fmt.Sprintf("%s: Game closed (OCR inactive)", name), core.ColorOrange)
				core.ActiveHub.BroadcastPosMessage(name, core.MsgScStatus{
					Type: "sc_offline",
					Name: name,
				})
			}

		case "sc_online":
			if ok := core.ActiveHub.UpdateScOnline(name, true); ok {
				core.Log(fmt.Sprintf("%s: Game detected (OCR active)", name), core.ColorGreen)
				core.ActiveHub.BroadcastPosMessage(name, core.MsgScStatus{
					Type: "sc_online",
					Name: name,
				})
			}

		case "helmet":
			var m core.MsgHelmet
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			if ok := core.ActiveHub.UpdateHelmet(name, m.HelmetOn); ok {
				status := "OFF"
				if m.HelmetOn {
					status = "ON"
				}
				core.Log(fmt.Sprintf("%s: Helmet %s", name, status), core.ColorBlue)
				core.ActiveHub.BroadcastPosMessage(name, core.MsgPlayerHelmet{
					Type:     "helmet",
					Name:     name,
					HelmetOn: m.HelmetOn,
				})
			}

		case "set_channel":
			var m core.MsgSetChannel
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			ch := strings.TrimSpace(m.Channel)
			valid := ""
			if ch != "" {
				if core.EnableIntercom && strings.HasPrefix(ch, "Intercom_") {
					valid = ch
				} else if slices.Contains(core.Channels(), ch) {
					valid = ch
				}
			}
			if ok := core.ActiveHub.UpdateChannel(name, valid); ok {
				core.Log(fmt.Sprintf("%s: Radio -> %s", name, valid), core.ColorBlue)
				core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerChannel{
					Type:    "player_channel",
					Name:    name,
					Channel: valid,
				})
			}

		case "listen_channels":
			var m core.MsgListenChannels
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			var valid []string
			channels := core.Channels()
			for _, ch := range m.Channels {
				trimmed := strings.TrimSpace(ch)
				if core.EnableIntercom && strings.HasPrefix(trimmed, "Intercom_") {
					valid = append(valid, trimmed)
				} else if slices.Contains(channels, trimmed) {
					valid = append(valid, trimmed)
				}
			}
			if ok := core.ActiveHub.UpdateListeningChannels(name, valid); ok {
				core.Log(fmt.Sprintf("%s: Listening -> %v", name, valid), core.ColorBlue)
				core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerListening{
					Type:     "player_listening",
					Name:     name,
					Channels: valid,
				})
			}

		case "prox_short":
			var m core.MsgProxShort
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			if ok := core.ActiveHub.UpdateProxShort(name, m.Active); ok {
				status := "50m"
				if m.Active {
					status = "10m"
				}
				core.Log(fmt.Sprintf("%s: Proximity -> %s", name, status), core.ColorBlue)
				core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerProxShort{
					Type:   "player_prox_short",
					Name:   name,
					Active: m.Active,
				})
			}

		case "toggle_repeater":
			var m core.MsgToggleRepeater
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			if core.EnableRadioRepeaters {
				if ok := core.ActiveHub.UpdateRadioRepeater(name, m.Active); ok {
					status := "OFF"
					if m.Active {
						status = "ON"
					}
					core.Log(fmt.Sprintf("%s: Repeater %s", name, status), core.ColorBlue)
					core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerRepeater{
						Type:   "player_repeater",
						Name:   name,
						Active: m.Active,
					})
				}
			}

		case "hail_request":
			var m core.MsgHailRequest
			if err := json.Unmarshal(payload, &m); err != nil {
				continue
			}
			core.ActiveHub.HandleHailRequest(name, m.Target)

		case "hail_accept":
			core.ActiveHub.HandleHailAccept(name)

		case "hail_decline":
			core.ActiveHub.HandleHailDecline(name)
		}
	}

	// Disconnection cleanup: the removal path broadcasts "leave" and releases the rate limiter.
	if leftName, removed := core.ActiveHub.UnregisterPosConn(conn); removed {
		core.Log(fmt.Sprintf("LEAVE: %s (disconnected)", leftName), core.ColorOrange)
	}
}

// MaxCoordinate bounds each axis in meters; 1e12 m (about 6.7 AU) covers a Star Citizen star system.
const MaxCoordinate = 1e12

// MaxPositionLabelLen bounds the shard and parent zone names of a position.
const MaxPositionLabelLen = 256

// validPosition reports whether every coordinate (local and parent) is finite and within MaxCoordinate,
// and the shard and parent zone names are not longer than MaxPositionLabelLen.
func validPosition(p core.Position) bool {
	for _, v := range [...]float64{p.X, p.Y, p.Z, p.ParentX, p.ParentY, p.ParentZ} {
		if math.IsNaN(v) || math.IsInf(v, 0) || math.Abs(v) > MaxCoordinate {
			return false
		}
	}
	if len(p.Shard) > MaxPositionLabelLen || len(p.ParentZone) > MaxPositionLabelLen {
		return false
	}
	return true
}
