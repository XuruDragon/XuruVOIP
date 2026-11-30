package core

import (
	"bytes"
	"crypto/sha256"
	"encoding/pem"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"testing"
)

func TestIsValidPlayerName(t *testing.T) {
	valid := []string{"Bob", "Pilot_42", "a-b_c", "ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", "_x_", "x__"}
	invalid := []string{"", "ab", "__x", "__abc", "has space", "bad!", "élise", "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456", "a.b"}

	for _, name := range valid {
		if !IsValidPlayerName(name) {
			t.Errorf("Expected %q to be valid", name)
		}
	}
	for _, name := range invalid {
		if IsValidPlayerName(name) {
			t.Errorf("Expected %q to be invalid", name)
		}
	}
}

func TestEffectiveProtocolDefaultsToOne(t *testing.T) {
	if got := (MsgJoin{}).EffectiveProtocol(); got != 1 {
		t.Fatalf("Missing protocol must be treated as 1, got %d", got)
	}
	if got := (MsgJoin{Protocol: 2}).EffectiveProtocol(); got != 2 {
		t.Fatalf("Expected protocol 2, got %d", got)
	}
}

func TestBuildPong(t *testing.T) {
	ping := append([]byte{PacketPing}, bytes.Repeat([]byte{0x42}, 64)...)
	pong := BuildPong(ping)
	if len(pong) != len(ping) || pong[0] != PacketPong || !bytes.Equal(pong[1:], ping[1:]) {
		t.Fatalf("Unexpected pong %v", pong)
	}
	if BuildPong([]byte{PacketPing}) == nil {
		t.Fatal("Ping with empty payload must be answered")
	}
	if BuildPong(append(ping, 0x00)) != nil {
		t.Fatal("Ping larger than 65 bytes must be dropped")
	}
	if BuildPong([]byte{0xFD, 0x01}) != nil || BuildPong(nil) != nil {
		t.Fatal("Non-ping packets must be dropped")
	}
}

func TestBuildRegisterReject(t *testing.T) {
	got := BuildRegisterReject(RejectAddressMismatch)
	want := []byte{0x12, 3, MinProtocolVersion, MaxProtocolVersion}
	if !bytes.Equal(got, want) {
		t.Fatalf("Got %v, want %v", got, want)
	}
}

func TestCertificateFingerprintFormat(t *testing.T) {
	dir := t.TempDir()
	certPath := filepath.Join(dir, "cert.pem")
	keyPath := filepath.Join(dir, "key.pem")
	if ok, detail := EnsureSelfSignedCert(certPath, keyPath, "test", 1); !ok {
		t.Fatalf("EnsureSelfSignedCert failed: %s", detail)
	}

	fingerprint, err := CertificateFingerprintSHA256(certPath)
	if err != nil {
		t.Fatalf("CertificateFingerprintSHA256 failed: %v", err)
	}
	if !regexp.MustCompile(`^([0-9A-F]{2}:){31}[0-9A-F]{2}$`).MatchString(fingerprint) {
		t.Fatalf("Unexpected fingerprint format: %s", fingerprint)
	}

	data, _ := os.ReadFile(certPath)
	block, _ := pem.Decode(data)
	sum := sha256.Sum256(block.Bytes)
	if want := FormatFingerprint(sum[:]); fingerprint != want {
		t.Fatalf("Fingerprint %s does not match DER digest %s", fingerprint, want)
	}

	if got := FormatFingerprint([]byte{0x00, 0xAB, 0x0F}); got != "00:AB:0F" {
		t.Fatalf("FormatFingerprint = %s", got)
	}

	if _, err := CertificateFingerprintSHA256(keyPath); err == nil {
		t.Fatal("Expected an error for a PEM file without a certificate")
	}
}

func TestSessionIDsAreUnique(t *testing.T) {
	h := &Hub{Players: make(map[string]*ActivePlayer)}
	seen := make(map[uint16]string)
	for i := 0; i < 50; i++ {
		name := fmt.Sprintf("Player_%02d", i)
		_, sid := h.RegisterPlayer(name, nil, "General", "127.0.0.1", "", "en", ProtocolVersion, "test")
		if sid == 0 {
			t.Fatalf("Player %s received reserved sid 0", name)
		}
		if other, dup := seen[sid]; dup {
			t.Fatalf("sid %d assigned to both %s and %s", sid, other, name)
		}
		seen[sid] = name
		if p := h.GetPlayerBySID(sid); p == nil || p.Name != name {
			t.Fatalf("GetPlayerBySID(%d) did not return %s", sid, name)
		}
	}

	// Re-joining while still present keeps a unique sid.
	_, sid := h.RegisterPlayer("Player_00", nil, "General", "127.0.0.1", "", "en", ProtocolVersion, "test")
	if owner := h.GetPlayerBySID(sid); owner == nil || owner.Name != "Player_00" {
		t.Fatalf("Re-joined player sid %d is not owned by Player_00", sid)
	}

	if h.GetPlayerBySID(0) != nil {
		t.Fatal("sid 0 must never resolve to a player")
	}
}

func TestSessionIDAllocationWrapsAndSkipsUsed(t *testing.T) {
	h := &Hub{Players: map[string]*ActivePlayer{
		"A": {Name: "A", SID: 65535},
		"B": {Name: "B", SID: 1},
	}}
	h.lastSID = 65534
	if sid := h.allocateSIDLocked(); sid != 2 {
		t.Fatalf("Expected allocation to wrap past 65535 and skip used sid 1, got %d", sid)
	}
}
