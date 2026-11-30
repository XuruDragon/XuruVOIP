package core

import (
	"encoding/json"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"github.com/gorilla/websocket"
)

// setTestChannels publishes channels without persisting them.
func setTestChannels(channels []string) {
	_, _ = updateConfig(func(next *configSnapshot) error {
		next.channels = channels
		return nil
	}, nil)
}

// restoreConfigSnapshot restores the published configuration when the test ends.
func restoreConfigSnapshot(t *testing.T) {
	prev := configSnap.Load()
	t.Cleanup(func() { configSnap.Store(prev) })
}

func newTestHub() *Hub {
	return &Hub{
		Players: make(map[string]*ActivePlayer),
		Admins:  make(map[*websocket.Conn]*AdminSession),
	}
}

// newWSPair returns the server and client ends of a websocket connection.
func newWSPair(t *testing.T) (*websocket.Conn, *websocket.Conn) {
	t.Helper()
	serverConns := make(chan *websocket.Conn, 1)
	upgrader := websocket.Upgrader{}
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		c, err := upgrader.Upgrade(w, r, nil)
		if err != nil {
			return
		}
		serverConns <- c
	}))
	t.Cleanup(srv.Close)

	client, _, err := websocket.DefaultDialer.Dial("ws"+strings.TrimPrefix(srv.URL, "http"), nil)
	if err != nil {
		t.Fatalf("Dial failed: %v", err)
	}
	server := <-serverConns
	t.Cleanup(func() {
		_ = client.Close()
		_ = server.Close()
	})
	return server, client
}

type wsMessage struct {
	Type    string `json:"type"`
	Name    string `json:"name"`
	Reason  string `json:"reason"`
	Channel string `json:"channel"`
}

// readMessages reads messages until timeout or a read error and returns them.
func readMessages(t *testing.T, conn *websocket.Conn, timeout time.Duration) ([]wsMessage, error) {
	t.Helper()
	var msgs []wsMessage
	_ = conn.SetReadDeadline(time.Now().Add(timeout))
	for {
		_, payload, err := conn.ReadMessage()
		if err != nil {
			return msgs, err
		}
		var m wsMessage
		if err := json.Unmarshal(payload, &m); err != nil {
			t.Fatalf("Invalid JSON %q: %v", payload, err)
		}
		msgs = append(msgs, m)
	}
}

func hasMessage(msgs []wsMessage, want wsMessage) bool {
	for _, m := range msgs {
		if m == want {
			return true
		}
	}
	return false
}

// setupHailPair registers Alice (inside a ship) and Bob in a connected hail call.
func setupHailPair(t *testing.T, h *Hub) (aliceServer, aliceClient, bobClient *websocket.Conn) {
	t.Helper()
	aliceServer, aliceClient = newWSPair(t)
	bobServer, bobClient := newWSPair(t)
	h.RegisterPlayer("Alice", aliceServer, "General", "10.0.0.1", "hwid-a", "en", ProtocolVersion, "test")
	h.RegisterPlayer("Bob", bobServer, "General", "10.0.0.2", "hwid-b", "en", ProtocolVersion, "test")

	restoreConfigSnapshot(t)
	addIntercomChannel("Intercom_Ship_removal")
	h.Mu.Lock()
	alice, bob := h.Players["Alice"], h.Players["Bob"]
	alice.Pos = &Position{Zone: "aegis_avenger_test", ContainerID: "Ship_removal"}
	bob.Pos = &Position{Zone: "stanton"}
	alice.HailState, alice.HailPeer = HailStateConnected, "Bob"
	bob.HailState, bob.HailPeer = HailStateConnected, "Alice"
	h.Mu.Unlock()

	t.Cleanup(func() {
		ActiveIntercoms.mu.Lock()
		if timer, ok := ActiveIntercoms.deletions["Intercom_Ship_removal"]; ok {
			timer.Stop()
			delete(ActiveIntercoms.deletions, "Intercom_Ship_removal")
		}
		ActiveIntercoms.mu.Unlock()
	})
	return aliceServer, aliceClient, bobClient
}

func assertRemovedLikeLeave(t *testing.T, h *Hub, aliceServer, aliceClient, bobClient *websocket.Conn) {
	t.Helper()
	msgs, _ := readMessages(t, bobClient, 500*time.Millisecond)
	if !hasMessage(msgs, wsMessage{Type: "hail_disconnected", Reason: "peer_disconnected"}) {
		t.Errorf("Expected Bob to receive hail_disconnected, got %+v", msgs)
	}
	if !hasMessage(msgs, wsMessage{Type: "leave", Name: "Alice"}) {
		t.Errorf("Expected Bob to receive leave for Alice, got %+v", msgs)
	}

	h.Mu.RLock()
	_, aliceStill := h.Players["Alice"]
	bob := h.Players["Bob"]
	bobState, bobPeer := bob.HailState, bob.HailPeer
	h.Mu.RUnlock()
	if aliceStill {
		t.Error("Expected Alice to be removed")
	}
	if bobState != HailStateIdle || bobPeer != "" {
		t.Errorf("Expected Bob hail state reset, got %d/%q", bobState, bobPeer)
	}

	ActiveIntercoms.mu.Lock()
	_, pending := ActiveIntercoms.deletions["Intercom_Ship_removal"]
	ActiveIntercoms.mu.Unlock()
	if !pending {
		t.Error("Expected the intercom transition of a normal leave (pending channel deletion)")
	}

	if _, err := readMessages(t, aliceClient, 500*time.Millisecond); err == nil {
		t.Error("Expected Alice's connection to be closed")
	} else if ne, ok := err.(net.Error); ok && ne.Timeout() {
		t.Error("Expected Alice's connection to be closed, read timed out instead")
	}

	// A second removal through any path is a no-op.
	if h.KickPlayer("Alice") {
		t.Error("Expected a second kick to report a missing player")
	}
	if _, removed := h.UnregisterPosConn(aliceServer); removed {
		t.Error("Expected the disconnect path to find nothing after the kick")
	}
}

func TestKickBroadcastsLeaveAndResetsHail(t *testing.T) {
	h := newTestHub()
	aliceServer, aliceClient, bobClient := setupHailPair(t, h)

	if !h.KickPlayer("Alice") {
		t.Fatal("Expected kick to find Alice")
	}
	assertRemovedLikeLeave(t, h, aliceServer, aliceClient, bobClient)
}

func TestTimeoutBroadcastsLeaveAndResetsHail(t *testing.T) {
	h := newTestHub()
	aliceServer, aliceClient, bobClient := setupHailPair(t, h)

	h.Mu.Lock()
	h.Players["Alice"].LastSeen = time.Now().Add(-time.Minute)
	h.Mu.Unlock()

	timedOut := h.CleanupTimeouts(30 * time.Second)
	if len(timedOut) != 1 || timedOut[0] != "Alice" {
		t.Fatalf("Expected only Alice to time out, got %v", timedOut)
	}
	assertRemovedLikeLeave(t, h, aliceServer, aliceClient, bobClient)
}

func TestSlowConsumerIsDisconnectedWithoutBlockingOthers(t *testing.T) {
	h := newTestHub()
	slowServer, slowClient := newWSPair(t)
	fastServer, fastClient := newWSPair(t)
	// Small socket buffers make the stalled reader fill the queue quickly.
	if tcp, ok := slowServer.UnderlyingConn().(*net.TCPConn); ok {
		_ = tcp.SetWriteBuffer(4096)
	}
	if tcp, ok := slowClient.UnderlyingConn().(*net.TCPConn); ok {
		_ = tcp.SetReadBuffer(4096)
	}
	h.RegisterPlayer("Slow", slowServer, "General", "10.0.0.3", "", "en", ProtocolVersion, "test")
	h.RegisterPlayer("Fast", fastServer, "General", "10.0.0.4", "", "en", ProtocolVersion, "test")

	bulk := make(chan struct{}, 16)
	leftSlow := make(chan struct{}, 1)
	marker := make(chan struct{}, 1)
	go func() {
		for {
			_, payload, err := fastClient.ReadMessage()
			if err != nil {
				return
			}
			var m wsMessage
			_ = json.Unmarshal(payload, &m)
			switch {
			case m.Type == "bulk":
				bulk <- struct{}{}
			case m.Type == "leave" && m.Name == "Slow":
				leftSlow <- struct{}{}
			case m.Type == "marker":
				marker <- struct{}{}
			}
		}
	}()

	payload := struct {
		Type string `json:"type"`
		Pad  string `json:"pad"`
	}{Type: "bulk", Pad: strings.Repeat("x", 16*1024)}

	removed := false
	var slowest time.Duration
	for i := 0; i < 4000 && !removed; i++ {
		start := time.Now()
		h.BroadcastPosMessage("", payload)
		if d := time.Since(start); d > slowest {
			slowest = d
		}
		select {
		case <-bulk:
		case <-time.After(5 * time.Second):
			t.Fatalf("Fast client stopped receiving at message %d", i)
		}
		h.Mu.RLock()
		_, present := h.Players["Slow"]
		h.Mu.RUnlock()
		removed = !present
	}
	if !removed {
		t.Fatal("Expected the slow consumer to be removed")
	}
	if slowest > time.Second {
		t.Errorf("Broadcast blocked for %v while a consumer was stalled", slowest)
	}

	select {
	case <-leftSlow:
	case <-time.After(3 * time.Second):
		t.Fatal("Expected the fast client to receive leave for the slow consumer")
	}

	h.BroadcastPosMessage("", wsMessage{Type: "marker"})
	select {
	case <-marker:
	case <-time.After(3 * time.Second):
		t.Fatal("Expected the fast client to receive the marker")
	}

	if _, err := slowServer.UnderlyingConn().Write([]byte("x")); err == nil || !strings.Contains(err.Error(), "use of closed network connection") {
		t.Fatalf("Expected the server side of the slow consumer to be closed, got %v", err)
	}
	// Data already in the socket buffers may still arrive, but nothing sent after the removal.
	msgs, _ := readMessages(t, slowClient, 2*time.Second)
	for _, m := range msgs {
		if m.Type == "marker" {
			t.Fatal("Slow consumer received a message after being disconnected")
		}
	}
}

func TestIntercomDeletionNotifiesAndMovesPlayers(t *testing.T) {
	h := newTestHub()
	restoreConfigSnapshot(t)
	setTestChannels([]string{"General"})
	addIntercomChannel("Intercom_Gone")

	server, client := newWSPair(t)
	h.RegisterPlayer("Carol", server, "General", "10.0.0.5", "", "en", ProtocolVersion, "test")
	h.Mu.Lock()
	carol := h.Players["Carol"]
	carol.ActiveChannel = "Intercom_Gone"
	carol.ListeningChannels = []string{"General", "Intercom_Gone"}
	h.Mu.Unlock()

	h.deleteIntercomChannel("Intercom_Gone")

	msgs, _ := readMessages(t, client, 500*time.Millisecond)
	if !hasMessage(msgs, wsMessage{Type: "player_channel", Name: "Carol", Channel: "General"}) {
		t.Errorf("Expected a player_channel move to General, got %+v", msgs)
	}
	h.Mu.RLock()
	active, listening := carol.ActiveChannel, carol.ListeningChannels
	h.Mu.RUnlock()
	if active != "General" || containsStringSlice(listening, "Intercom_Gone") {
		t.Errorf("Expected Carol moved off the intercom, got %q %v", active, listening)
	}
	if containsStringSlice(Channels(), "Intercom_Gone") {
		t.Error("Expected the intercom channel to be removed from the channel list")
	}
}

func TestUDPAddressIndexFollowsBindings(t *testing.T) {
	h := newTestHub()
	addrA := &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: 40001}
	addrB := &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: 40002}

	ticket, sid := h.RegisterPlayer("Dave", nil, "General", "127.0.0.1", "", "en", ProtocolVersion, "test")
	p, result := h.VerifyAudioRegister(sid, ticket, addrA, time.Now())
	if result != AudioRegisterBound {
		t.Fatalf("Expected bind, got %v", result)
	}
	if h.PlayerByUDPAddr(addrA) != p {
		t.Fatal("Expected the index to resolve the bound address")
	}
	// IPv4-mapped IPv6 and plain IPv4 forms are the same address.
	mapped := &net.UDPAddr{IP: net.ParseIP("::ffff:127.0.0.1"), Port: 40001}
	if h.PlayerByUDPAddr(mapped) != p {
		t.Fatal("Expected the IPv4-mapped form to resolve the same player")
	}
	if _, result := h.VerifyAudioRegister(sid, ticket, mapped, time.Now()); result != AudioRegisterKeepalive {
		t.Fatalf("Expected keepalive for the mapped form, got %v", result)
	}

	// Re-join clears the binding, a new register binds the new address.
	ticket2, sid2 := h.RegisterPlayer("Dave", nil, "General", "127.0.0.1", "", "en", ProtocolVersion, "test")
	if h.PlayerByUDPAddr(addrA) != nil {
		t.Fatal("Expected re-join to clear the index entry")
	}
	if _, result := h.VerifyAudioRegister(sid2, ticket2, addrB, time.Now()); result != AudioRegisterBound {
		t.Fatalf("Expected rebind, got %v", result)
	}
	if h.PlayerByUDPAddr(addrB) != p || h.PlayerByUDPAddr(addrA) != nil {
		t.Fatal("Expected the index to follow the rebind")
	}

	if !h.RemovePlayer("Dave") {
		t.Fatal("Expected removal")
	}
	if h.PlayerByUDPAddr(addrB) != nil {
		t.Fatal("Expected removal to clear the index entry")
	}
}

func TestUDPAddressIndexIsBuiltFromExistingBindings(t *testing.T) {
	h := newTestHub()
	addr := &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: 40003}
	p := &ActivePlayer{Name: "Erin", SID: 9}
	p.SafeSetUDPAddr(addr)
	h.Players["Erin"] = p
	if h.PlayerByUDPAddr(addr) != p {
		t.Fatal("Expected the lazily built index to contain existing bindings")
	}
}

func TestRateLimiterEvictsIdleEntries(t *testing.T) {
	rl := NewRateLimiterHub(10, 10)
	rl.Allow("idle")
	rl.Allow("busy")
	now := time.Now()
	rl.mu.Lock()
	rl.limiters["idle"].last = now.Add(-10 * time.Minute)
	rl.mu.Unlock()

	if removed := rl.EvictIdle(now, LimiterMaxIdle); removed != 1 {
		t.Fatalf("Expected 1 eviction, got %d", removed)
	}
	if rl.Len() != 1 {
		t.Fatalf("Expected the recently used entry to remain, got %d entries", rl.Len())
	}
	if removed := rl.EvictIdle(now.Add(LimiterMaxIdle), LimiterMaxIdle); removed != 1 || rl.Len() != 0 {
		t.Fatalf("Expected the remaining entry to be evicted once idle, got %d removed, %d left", removed, rl.Len())
	}
}

func TestLogLimiterAllowsOneLinePerKeyPerWindow(t *testing.T) {
	l := NewLogLimiter(10 * time.Second)
	now := time.Now()
	if !l.Allow("1.2.3.4", now) {
		t.Fatal("Expected the first line to be allowed")
	}
	if l.Allow("1.2.3.4", now.Add(9*time.Second)) {
		t.Fatal("Expected a second line within the window to be suppressed")
	}
	if !l.Allow("5.6.7.8", now.Add(time.Second)) {
		t.Fatal("Expected another key to be allowed")
	}
	if !l.Allow("1.2.3.4", now.Add(10*time.Second)) {
		t.Fatal("Expected the key to be allowed again after the window")
	}

	// The key count stays bounded under a flood of distinct keys.
	for i := 0; i < 2*logLimiterMaxKeys; i++ {
		l.Allow(net.IPv4(10, byte(i>>16), byte(i>>8), byte(i)).String(), now.Add(11*time.Second))
	}
	if n := len(l.last); n > logLimiterMaxKeys {
		t.Fatalf("Expected at most %d keys, got %d", logLimiterMaxKeys, n)
	}
}

func TestConfigSnapshotConsistentUnderConcurrentUpdates(t *testing.T) {
	restoreConfigSnapshot(t)
	setTestChannels([]string{"General"})

	var stop atomic.Bool
	errs := make(chan string, 8)
	done := make(chan struct{})
	for r := 0; r < 4; r++ {
		go func() {
			defer func() { done <- struct{}{} }()
			for !stop.Load() {
				list := Channels()
				snapshot := append([]string(nil), list...)
				seen := make(map[string]bool, len(list))
				for _, c := range list {
					if seen[c] {
						errs <- "duplicate channel " + c
						return
					}
					seen[c] = true
				}
				if len(list) == 0 || list[0] != "General" {
					errs <- "General missing from snapshot"
					return
				}
				for i := range list {
					if list[i] != snapshot[i] {
						errs <- "published snapshot was modified"
						return
					}
				}
			}
		}()
	}

	for i := 0; i < 200; i++ {
		name := "Intercom_C" + string(rune('A'+i%26)) + string(rune('a'+i/26))
		addIntercomChannel(name)
		if i%3 == 0 {
			removeIntercomChannel(name)
		}
	}
	stop.Store(true)
	for r := 0; r < 4; r++ {
		<-done
	}
	select {
	case e := <-errs:
		t.Fatal(e)
	default:
	}
}
