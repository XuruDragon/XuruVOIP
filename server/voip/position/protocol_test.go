package position

import (
	"bytes"
	"encoding/json"
	"net"
	"testing"
	"time"

	"github.com/gorilla/websocket"
	"xuruvoip/server/voip/core"
)

// sendJoin dials, sends the join fields and returns the open connection with the first reply.
func sendJoin(t *testing.T, url string, fields map[string]interface{}) (*websocket.Conn, []byte) {
	t.Helper()
	conn := dialPositions(t, url)
	t.Cleanup(func() { _ = conn.Close() })

	join := map[string]interface{}{"type": "join", "token": testServerToken, "password": "secret-pass"}
	for k, v := range fields {
		join[k] = v
	}
	if err := conn.WriteJSON(join); err != nil {
		t.Fatalf("WriteJSON failed: %v", err)
	}
	_ = conn.SetReadDeadline(time.Now().Add(3 * time.Second))
	_, payload, err := conn.ReadMessage()
	if err != nil {
		t.Fatalf("Expected a reply to join, got %v", err)
	}
	return conn, payload
}

func expectVersionRejection(t *testing.T, url string, fields map[string]interface{}, wantReason string) {
	t.Helper()
	conn, payload := sendJoin(t, url, fields)

	var reply core.MsgError
	if err := json.Unmarshal(payload, &reply); err != nil {
		t.Fatalf("Unmarshal failed: %v", err)
	}
	if reply.Type != "error" || reply.Reason != wantReason {
		t.Fatalf("Expected error %s, got %s (%s)", wantReason, reply.Type, reply.Reason)
	}
	if reply.MinProtocol != core.MinProtocolVersion || reply.MaxProtocol != core.MaxProtocolVersion {
		t.Fatalf("Expected protocol range %d..%d, got %d..%d", core.MinProtocolVersion, core.MaxProtocolVersion, reply.MinProtocol, reply.MaxProtocol)
	}
	if reply.ServerVersion != core.ServerVersion || reply.Message == "" {
		t.Fatalf("Expected server_version and message, got %+v", reply)
	}

	_, _, err := conn.ReadMessage()
	ce, ok := err.(*websocket.CloseError)
	if !ok || ce.Code != core.CloseCodeVersionMismatch {
		t.Fatalf("Expected close code %d, got %v", core.CloseCodeVersionMismatch, err)
	}
}

func TestJoinWithOldProtocolIsRejected(t *testing.T) {
	url := setupPositionsTest(t)
	expectVersionRejection(t, url, map[string]interface{}{"name": "Pilot", "protocol": 1}, core.ReasonUnsupportedVersion)
	// A join without protocol is treated as protocol 1.
	expectVersionRejection(t, url, map[string]interface{}{"name": "Pilot"}, core.ReasonUnsupportedVersion)
}

func TestJoinWithNewerProtocolIsRejected(t *testing.T) {
	url := setupPositionsTest(t)
	expectVersionRejection(t, url, map[string]interface{}{"name": "Pilot", "protocol": core.MaxProtocolVersion + 1}, core.ReasonServerOutdated)
}

func TestVersionCheckRunsBeforeAuthentication(t *testing.T) {
	url := setupPositionsTest(t)
	expectVersionRejection(t, url, map[string]interface{}{"name": "Pilot", "protocol": 1, "token": "wrong"}, core.ReasonUnsupportedVersion)
}

func TestInvalidNamesAreRejected(t *testing.T) {
	url := setupPositionsTest(t)
	for _, name := range []string{"", "ab", "bad name", "bad!", "__x", "__reserved", "abcdefghijklmnopqrstuvwxyz0123456"} {
		_, payload := sendJoin(t, url, map[string]interface{}{"name": name, "protocol": core.ProtocolVersion})
		var reply core.MsgError
		_ = json.Unmarshal(payload, &reply)
		if reply.Type != "error" || reply.Reason != core.ReasonInvalidName {
			t.Fatalf("Name %q: expected invalid_name, got %s (%s)", name, reply.Type, reply.Reason)
		}
	}

	// invalid_name does not count towards the lockout (3 attempts in this setup).
	if typ, reason := joinOnce(t, url, "Valid_Name", "secret-pass"); typ != "welcome" {
		t.Fatalf("Expected welcome after invalid names, got %s (%s)", typ, reason)
	}
}

func TestCaseInsensitiveLoginUsesCanonicalName(t *testing.T) {
	url := setupPositionsTest(t)

	first, payload := sendJoin(t, url, map[string]interface{}{"name": "Alice", "protocol": core.ProtocolVersion, "client_version": "1.1.0"})
	var welcome core.MsgWelcome
	if err := json.Unmarshal(payload, &welcome); err != nil || welcome.Type != "welcome" {
		t.Fatalf("Expected welcome, got %s", payload)
	}
	if welcome.MyName != "Alice" || welcome.MySID == 0 || welcome.Protocol != core.ProtocolVersion || welcome.ServerVersion != core.ServerVersion {
		t.Fatalf("Unexpected welcome fields: %+v", welcome)
	}
	_ = first.Close()
	time.Sleep(100 * time.Millisecond)

	_, payload = sendJoin(t, url, map[string]interface{}{"name": "aLiCe", "protocol": core.ProtocolVersion})
	welcome = core.MsgWelcome{}
	if err := json.Unmarshal(payload, &welcome); err != nil || welcome.Type != "welcome" {
		t.Fatalf("Expected welcome for case-insensitive login, got %s", payload)
	}
	if welcome.MyName != "Alice" {
		t.Fatalf("Expected canonical name Alice, got %q", welcome.MyName)
	}

	core.ActiveHub.Mu.RLock()
	_, canonical := core.ActiveHub.Players["Alice"]
	_, lower := core.ActiveHub.Players["aLiCe"]
	core.ActiveHub.Mu.RUnlock()
	if !canonical || lower {
		t.Fatal("Expected the hub to be keyed by the canonical name")
	}
}

func TestJoinBroadcastCarriesSID(t *testing.T) {
	url := setupPositionsTest(t)

	connA, payload := sendJoin(t, url, map[string]interface{}{"name": "Player_A", "protocol": core.ProtocolVersion})
	var welcomeA core.MsgWelcome
	_ = json.Unmarshal(payload, &welcomeA)

	_, payload = sendJoin(t, url, map[string]interface{}{"name": "Player_B", "protocol": core.ProtocolVersion})
	var welcomeB core.MsgWelcome
	_ = json.Unmarshal(payload, &welcomeB)

	if welcomeA.MySID == 0 || welcomeB.MySID == 0 || welcomeA.MySID == welcomeB.MySID {
		t.Fatalf("Expected distinct non-zero sids, got %d and %d", welcomeA.MySID, welcomeB.MySID)
	}
	if len(welcomeB.Players) != 1 || welcomeB.Players[0].Name != "Player_A" || welcomeB.Players[0].SID != welcomeA.MySID {
		t.Fatalf("Expected welcome players to carry Player_A with sid %d, got %+v", welcomeA.MySID, welcomeB.Players)
	}

	_ = connA.SetReadDeadline(time.Now().Add(3 * time.Second))
	for {
		_, msg, err := connA.ReadMessage()
		if err != nil {
			t.Fatalf("Expected join broadcast, got %v", err)
		}
		var join core.MsgPlayerJoin
		if json.Unmarshal(msg, &join) == nil && join.Type == "join" {
			if join.Name != "Player_B" || join.SID != welcomeB.MySID {
				t.Fatalf("Unexpected join broadcast %+v", join)
			}
			return
		}
	}
}

func TestPositionsPortPingPong(t *testing.T) {
	server, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatalf("ListenUDP failed: %v", err)
	}
	go servePings(server, core.NewPingLimiter())
	t.Cleanup(func() { _ = server.Close() })

	client, err := net.DialUDP("udp", nil, server.LocalAddr().(*net.UDPAddr))
	if err != nil {
		t.Fatalf("DialUDP failed: %v", err)
	}
	defer client.Close()

	read := func() []byte {
		_ = client.SetReadDeadline(time.Now().Add(300 * time.Millisecond))
		buf := make([]byte, 2048)
		n, err := client.Read(buf)
		if err != nil {
			return nil
		}
		return buf[:n]
	}

	ping := append([]byte{core.PacketPing}, bytes.Repeat([]byte{0x33}, 64)...)
	_, _ = client.Write(ping)
	if got := read(); len(got) != 65 || got[0] != core.PacketPong || !bytes.Equal(got[1:], ping[1:]) {
		t.Fatalf("Unexpected pong %v", got)
	}

	for _, pkt := range [][]byte{
		append([]byte{core.PacketPing}, make([]byte, 65)...),
		{0xFD, 0x01},
		{0x01, 0x02, 0x03},
	} {
		_, _ = client.Write(pkt)
		if got := read(); got != nil {
			t.Fatalf("Expected packet type 0x%02X (len %d) to be dropped, got %v", pkt[0], len(pkt), got)
		}
	}
}
