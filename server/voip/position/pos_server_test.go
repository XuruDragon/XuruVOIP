package position

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"testing"
	"time"

	"github.com/gorilla/websocket"
	"xuruvoip/server/voip/core"
)

const testServerToken = "testsecret32characterlongtokenok"

func setupPositionsTest(t *testing.T) string {
	t.Helper()
	tempDir, err := os.MkdirTemp("", "xuruvoip-pos-test-*")
	if err != nil {
		t.Fatalf("Failed to create temp dir: %v", err)
	}
	t.Cleanup(func() { _ = os.RemoveAll(tempDir) })

	t.Setenv("XURUVOIP_DATA_DIR", tempDir)
	t.Setenv("XURUVOIP_SERVER_PASSWORD", testServerToken)
	t.Setenv("XURUVOIP_ADMIN_SERVER_PASSWORD", "testadminsecret32charstokenok123")
	t.Setenv("XURUVOIP_PUBLIC_SERVER", "0")
	t.Setenv("XURUVOIP_LOCKOUT_ATTEMPTS", "3")

	if err := core.LoadOrCreateConfig(); err != nil {
		t.Fatalf("LoadOrCreateConfig failed: %v", err)
	}
	core.InitSecurityManagers()
	t.Cleanup(core.CloseLogger)

	srv := httptest.NewServer(http.HandlerFunc(handlePositionsWS))
	t.Cleanup(srv.Close)
	return "ws" + strings.TrimPrefix(srv.URL, "http") + "/"
}

func dialPositions(t *testing.T, url string) *websocket.Conn {
	t.Helper()
	conn, _, err := websocket.DefaultDialer.Dial(url, nil)
	if err != nil {
		t.Fatalf("Dial failed: %v", err)
	}
	return conn
}

// joinOnce sends a join message and returns the "type" and "reason" of the first reply.
// A closed connection is reported as type "closed".
func joinOnce(t *testing.T, url, name, password string) (string, string) {
	t.Helper()
	conn := dialPositions(t, url)
	defer conn.Close()

	join := map[string]interface{}{"type": "join", "protocol": core.ProtocolVersion, "token": testServerToken, "name": name, "password": password}
	if err := conn.WriteJSON(join); err != nil {
		t.Fatalf("WriteJSON failed: %v", err)
	}
	_ = conn.SetReadDeadline(time.Now().Add(3 * time.Second))
	_, payload, err := conn.ReadMessage()
	if err != nil {
		if ce, ok := err.(*websocket.CloseError); ok {
			return "closed", ce.Text
		}
		return "closed", err.Error()
	}
	var reply struct {
		Type   string `json:"type"`
		Reason string `json:"reason"`
	}
	_ = json.Unmarshal(payload, &reply)
	return reply.Type, reply.Reason
}

func TestOversizedFirstMessageIsRejected(t *testing.T) {
	url := setupPositionsTest(t)
	conn := dialPositions(t, url)
	defer conn.Close()

	big := make([]byte, core.MaxPlayerMessageBytes+1024)
	for i := range big {
		big[i] = 'a'
	}
	_ = conn.WriteMessage(websocket.TextMessage, big)

	_ = conn.SetReadDeadline(time.Now().Add(3 * time.Second))
	if _, _, err := conn.ReadMessage(); err == nil {
		t.Fatal("Expected the server to close the connection after an oversized message")
	} else if ne, ok := err.(interface{ Timeout() bool }); ok && ne.Timeout() {
		t.Fatal("Server kept the connection open after an oversized message")
	}
}

func TestPlayerPasswordBruteForceTriggersLockout(t *testing.T) {
	url := setupPositionsTest(t)

	// First join auto-registers the account.
	if typ, reason := joinOnce(t, url, "Bob", "correct-password"); typ != "welcome" {
		t.Fatalf("Expected welcome on registration, got %s (%s)", typ, reason)
	}

	// Wrong passwords with a valid server token must accumulate failures.
	for i := 0; i < 3; i++ {
		typ, reason := joinOnce(t, url, "Bob", "wrong-password")
		if typ != "error" || reason != "invalid_password" {
			t.Fatalf("Attempt %d: expected invalid_password, got %s (%s)", i+1, typ, reason)
		}
	}

	// The IP is now locked out, even with the correct password.
	if typ, reason := joinOnce(t, url, "Bob", "correct-password"); typ != "closed" || reason != "banned" {
		t.Fatalf("Expected lockout after repeated failures, got %s (%s)", typ, reason)
	}
}
