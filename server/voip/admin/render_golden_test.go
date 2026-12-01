package admin

import (
	"bufio"
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"flag"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"testing"

	"xuruvoip/server/voip/core"
)

// updateGolden rewrites the golden hash file: go test ./voip/admin -run TestAdminPagesGolden -update
var updateGolden = flag.Bool("update", false, "rewrite testdata/golden.sha256 from the current rendered admin pages")

const goldenHashFile = "testdata/golden.sha256"

var goldenLanguages = []string{"en", "fr", "de", "es", "pt-BR", "pt-PT", "zh", "ja"}

// loginErrors lists every message serveLogin is called with.
var loginErrors = []string{
	"Incorrect server password.",
	"Incorrect admin username or password.",
	"Too many login attempts. IP temporarily banned.",
	"Invalid request.",
}

// renderAdmin serves /admin through the real handler and returns the body.
func renderAdmin(t *testing.T, lang string, cookies ...*http.Cookie) []byte {
	t.Helper()
	req := httptest.NewRequest(http.MethodGet, "/admin?lang="+lang, nil)
	for _, c := range cookies {
		req.AddCookie(c)
	}
	rec := httptest.NewRecorder()
	handleWebAdmin(rec, req)
	if rec.Code != http.StatusOK {
		t.Fatalf("GET /admin?lang=%s: status %d", lang, rec.Code)
	}
	if ct := rec.Header().Get("Content-Type"); ct != "text/html; charset=utf-8" {
		t.Fatalf("GET /admin?lang=%s: content type %q", lang, ct)
	}
	return rec.Body.Bytes()
}

// renderAdminPages renders the login and dashboard pages for every language.
// Each login case concatenates every login variant of that language.
func renderAdminPages(t *testing.T) map[string][]byte {
	t.Helper()
	prevToken := core.ServerConfig.AdminServerToken
	t.Cleanup(func() { core.ServerConfig.AdminServerToken = prevToken })

	session := &http.Cookie{Name: sessionCookie, Value: CreateSession("golden-admin")}
	t.Cleanup(func() { RevokeAdminSessions("golden-admin") })

	pages := make(map[string][]byte)
	for _, lang := range goldenLanguages {
		// Login page through the /admin handler, with and without a server password.
		var login bytes.Buffer
		for _, token := range []string{"", "server-token"} {
			core.ServerConfig.AdminServerToken = token
			login.WriteString("===== GET /admin token=" + token + " =====\n")
			login.Write(renderAdmin(t, lang))
			login.WriteString("\n")
		}

		// Login page with each error message, as served after a failed POST /admin/login.
		core.ServerConfig.AdminServerToken = "server-token"
		for _, errMsg := range loginErrors {
			req := httptest.NewRequest(http.MethodPost, "/admin/login?lang="+lang, nil)
			rec := httptest.NewRecorder()
			serveLogin(rec, req, errMsg)
			login.WriteString("===== login error=" + errMsg + " =====\n")
			login.Write(rec.Body.Bytes())
			login.WriteString("\n")
		}
		pages["login_"+lang+".html"] = login.Bytes()

		// Dashboard page for an authenticated session.
		pages["dashboard_"+lang+".html"] = renderAdmin(t, lang, session)
	}
	return pages
}

func sha256Hex(b []byte) string {
	sum := sha256.Sum256(b)
	return hex.EncodeToString(sum[:])
}

// readGoldenHashes parses "<sha256>  <name>" lines.
func readGoldenHashes(t *testing.T) map[string]string {
	t.Helper()
	f, err := os.Open(goldenHashFile)
	if err != nil {
		t.Fatalf("open %s: %v (run with -update to create it)", goldenHashFile, err)
	}
	defer func() { _ = f.Close() }()
	hashes := make(map[string]string)
	scanner := bufio.NewScanner(f)
	for scanner.Scan() {
		line := strings.TrimSpace(scanner.Text())
		if line == "" {
			continue
		}
		sum, name, ok := strings.Cut(line, "  ")
		if !ok {
			t.Fatalf("%s: malformed line %q", goldenHashFile, line)
		}
		hashes[name] = sum
	}
	if err := scanner.Err(); err != nil {
		t.Fatalf("read %s: %v", goldenHashFile, err)
	}
	return hashes
}

// TestAdminPagesGolden renders the login and dashboard pages for every language
// and every login variant, and compares their SHA-256 with testdata/golden.sha256.
func TestAdminPagesGolden(t *testing.T) {
	pages := renderAdminPages(t)
	names := make([]string, 0, len(pages))
	for name := range pages {
		names = append(names, name)
	}
	sort.Strings(names)

	if *updateGolden {
		var out strings.Builder
		for _, name := range names {
			out.WriteString(sha256Hex(pages[name]) + "  " + name + "\n")
		}
		if err := os.WriteFile(goldenHashFile, []byte(out.String()), 0o644); err != nil {
			t.Fatal(err)
		}
		return
	}

	want := readGoldenHashes(t)
	var dumpDir string
	for _, name := range names {
		got := sha256Hex(pages[name])
		if want[name] == got {
			continue
		}
		if dumpDir == "" {
			dir, err := os.MkdirTemp("", "xuruvoip-admin-golden-")
			if err != nil {
				t.Fatal(err)
			}
			dumpDir = dir
		}
		path := filepath.Join(dumpDir, name)
		if err := os.WriteFile(path, pages[name], 0o644); err != nil {
			t.Fatal(err)
		}
		t.Errorf("%s: sha256 %s, want %q; rendered output written to %s", name, got, want[name], path)
	}
	for name := range want {
		if _, ok := pages[name]; !ok {
			t.Errorf("%s is listed in %s but no longer rendered", name, goldenHashFile)
		}
	}
}
