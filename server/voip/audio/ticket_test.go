package audio

import (
	"net"
	"testing"
	"time"

	"xuruvoip/server/voip/core"
)

const testTicket = "0123456789abcdef0123456789abcdef"

func registrationPacket(name, ticket string) []byte {
	pkt := []byte{0xFF, byte(len(name))}
	pkt = append(pkt, name...)
	return append(pkt, ticket...)
}

func setupTicketTest(t *testing.T, expires time.Time) (*core.ActivePlayer, *net.UDPConn) {
	t.Helper()
	core.AudioLockout = core.NewAuthLockout(5, 60, 600)
	core.ActiveHub = core.Hub{Players: make(map[string]*core.ActivePlayer)}

	player := &core.ActivePlayer{Name: "Alice", AudioTicket: testTicket, TicketExpires: expires}
	core.ActiveHub.Players["Alice"] = player

	serverConn, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatalf("ListenUDP failed: %v", err)
	}
	t.Cleanup(func() { _ = serverConn.Close() })
	udpConn = serverConn

	clientConn, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatalf("ListenUDP failed: %v", err)
	}
	t.Cleanup(func() { _ = clientConn.Close() })
	return player, clientConn
}

func expectAck(t *testing.T, conn *net.UDPConn, want bool) {
	t.Helper()
	_ = conn.SetReadDeadline(time.Now().Add(300 * time.Millisecond))
	buf := make([]byte, 16)
	n, _, err := conn.ReadFromUDP(buf)
	got := err == nil && n == 1 && buf[0] == 0xFE
	if got != want {
		t.Fatalf("ACK received = %v, want %v", got, want)
	}
}

func TestValidTicketBindsAddress(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket("Alice", testTicket), addr)

	expectAck(t, client, true)
	if got := player.SafeGetUDPAddr(); got == nil || got.String() != addr.String() {
		t.Fatalf("Expected UDP address to be bound to %v, got %v", addr, got)
	}
}

func TestExpiredTicketCannotBindNewAddress(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(-time.Second))
	addr := client.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket("Alice", testTicket), addr)

	expectAck(t, client, false)
	if got := player.SafeGetUDPAddr(); got != nil {
		t.Fatalf("Expired ticket must not bind a new address, got %v", got)
	}
}

func TestExpiredTicketRefreshesBoundAddress(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(-time.Second))
	addr := client.LocalAddr().(*net.UDPAddr)
	player.SafeSetUDPAddr(addr)

	handleUDPPacket(registrationPacket("Alice", testTicket), addr)

	expectAck(t, client, true)
}
