package admin

import (
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/gorilla/websocket"
	"xuruvoip/server/voip/core"
)

// newAdminServer serves the web admin handlers.
func newAdminServer(t *testing.T) *httptest.Server {
	t.Helper()
	mux := http.NewServeMux()
	mux.HandleFunc("/admin/logout", handleWebAdminLogout)
	mux.HandleFunc("/admin/ws", handleWebAdminWS)
	srv := httptest.NewServer(mux)
	t.Cleanup(srv.Close)
	return srv
}

// dialAdminWS opens /admin/ws with the given headers and returns the connection and the HTTP status.
func dialAdminWS(t *testing.T, srv *httptest.Server, query string, header http.Header) (*websocket.Conn, int) {
	t.Helper()
	url := "ws" + strings.TrimPrefix(srv.URL, "http") + "/admin/ws" + query
	conn, resp, err := websocket.DefaultDialer.Dial(url, header)
	if err != nil {
		if resp == nil {
			t.Fatalf("Dial failed without response: %v", err)
		}
		return nil, resp.StatusCode
	}
	t.Cleanup(func() { _ = conn.Close() })
	return conn, http.StatusSwitchingProtocols
}

func sessionHeader(srv *httptest.Server, token string) http.Header {
	h := http.Header{}
	h.Set("Origin", srv.URL)
	if token != "" {
		h.Set("Cookie", sessionCookie+"="+token)
	}
	return h
}

func TestAdminSessionsRevokedOnAdminDeleteAndPasswordChange(t *testing.T) {
	setupAdminConfig(t)
	if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "create_admin", Name: "ops", New: "ops-password"}); !ok {
		t.Fatalf("create_admin failed: %s", reason)
	}
	opsToken := CreateSession("ops")
	adminToken := CreateSession("admin")

	if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "change_admin_password", Name: "admin", New: "new-admin-password"}); !ok {
		t.Fatalf("change_admin_password failed: %s", reason)
	}
	if ValidateSession(adminToken) {
		t.Error("Expected the sessions of 'admin' to be revoked after its password change")
	}
	if !ValidateSession(opsToken) {
		t.Error("Expected the sessions of other admins to be kept")
	}

	if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "delete_admin", Name: "OPS"}); !ok {
		t.Fatalf("delete_admin failed: %s", reason)
	}
	if ValidateSession(opsToken) {
		t.Error("Expected the sessions of a deleted admin to be revoked")
	}
}

func TestAdminWSRejectsForeignOriginAndQueryToken(t *testing.T) {
	setupAdminConfig(t)
	srv := newAdminServer(t)
	token := CreateSession("admin")

	foreign := sessionHeader(srv, token)
	foreign.Set("Origin", "https://attacker.example")
	if _, status := dialAdminWS(t, srv, "", foreign); status != http.StatusForbidden {
		t.Errorf("Expected a cross-origin handshake to be rejected with 403, got %d", status)
	}

	noOrigin := sessionHeader(srv, token)
	noOrigin.Del("Origin")
	if _, status := dialAdminWS(t, srv, "", noOrigin); status != http.StatusForbidden {
		t.Errorf("Expected a handshake without Origin to be rejected with 403, got %d", status)
	}

	if _, status := dialAdminWS(t, srv, "?token="+token, sessionHeader(srv, "")); status != http.StatusUnauthorized {
		t.Errorf("Expected a token in the query string to be ignored, got %d", status)
	}

	conn, status := dialAdminWS(t, srv, "", sessionHeader(srv, token))
	if status != http.StatusSwitchingProtocols {
		t.Fatalf("Expected a same-origin handshake with the session cookie to succeed, got %d", status)
	}
	var welcome core.MessageBase
	_ = conn.SetReadDeadline(time.Now().Add(2 * time.Second))
	if err := conn.ReadJSON(&welcome); err != nil || welcome.Type != "admin_welcome" {
		t.Fatalf("Expected admin_welcome, got %+v (%v)", welcome, err)
	}

	// Revoking the session closes its open websocket.
	RevokeAdminSessions("admin")
	_ = conn.SetReadDeadline(time.Now().Add(2 * time.Second))
	for {
		if _, _, err := conn.ReadMessage(); err != nil {
			if ne, ok := err.(interface{ Timeout() bool }); ok && ne.Timeout() {
				t.Fatal("Expected the websocket to be closed after revocation")
			}
			break
		}
	}
}

func TestAdminLogoutRequiresPost(t *testing.T) {
	srv := newAdminServer(t)
	token := CreateSession("admin")
	client := &http.Client{CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}

	req, _ := http.NewRequest(http.MethodGet, srv.URL+"/admin/logout", nil)
	req.AddCookie(&http.Cookie{Name: sessionCookie, Value: token})
	resp, err := client.Do(req)
	if err != nil {
		t.Fatalf("GET logout failed: %v", err)
	}
	_ = resp.Body.Close()
	if resp.StatusCode != http.StatusMethodNotAllowed || !ValidateSession(token) {
		t.Errorf("Expected GET logout to be rejected and keep the session, got %d", resp.StatusCode)
	}

	req, _ = http.NewRequest(http.MethodPost, srv.URL+"/admin/logout", nil)
	req.AddCookie(&http.Cookie{Name: sessionCookie, Value: token})
	resp, err = client.Do(req)
	if err != nil {
		t.Fatalf("POST logout failed: %v", err)
	}
	_ = resp.Body.Close()
	if resp.StatusCode != http.StatusSeeOther || ValidateSession(token) {
		t.Errorf("Expected POST logout to end the session, got %d", resp.StatusCode)
	}
	var cleared *http.Cookie
	for _, c := range resp.Cookies() {
		if c.Name == sessionCookie {
			cleared = c
		}
	}
	if cleared == nil || !cleared.HttpOnly || cleared.SameSite != http.SameSiteLaxMode || cleared.MaxAge >= 0 {
		t.Errorf("Expected an expired HttpOnly SameSite=Lax session cookie, got %+v", cleared)
	}
}
