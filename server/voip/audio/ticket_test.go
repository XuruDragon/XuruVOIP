package audio

import (
	"encoding/binary"
	"net"
	"testing"
	"time"

	"xuruvoip/server/voip/core"
)

const testTicket = "0123456789abcdef0123456789abcdef"
const testSID uint16 = 7

func registrationPacket(protocol byte, sid uint16, ticket string) []byte {
	pkt := []byte{core.PacketRegister, protocol}
	pkt = binary.LittleEndian.AppendUint16(pkt, sid)
	return append(pkt, ticket...)
}

func newLocalUDP(t *testing.T) *net.UDPConn {
	t.Helper()
	conn, err := net.ListenUDP("udp", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatalf("ListenUDP failed: %v", err)
	}
	t.Cleanup(func() { _ = conn.Close() })
	return conn
}

func setupTicketTest(t *testing.T, expires time.Time) (*core.ActivePlayer, *net.UDPConn) {
	t.Helper()
	core.AudioLockout = core.NewAuthLockout(5, 60, 600)
	core.ActiveHub = core.Hub{Players: make(map[string]*core.ActivePlayer)}

	player := &core.ActivePlayer{Name: "Alice", SID: testSID, AudioTicket: testTicket, TicketExpires: expires}
	core.ActiveHub.Players["Alice"] = player

	udpConn = newLocalUDP(t)
	return player, newLocalUDP(t)
}

// readReply returns the next datagram received on conn, or nil on timeout.
func readReply(t *testing.T, conn *net.UDPConn) []byte {
	t.Helper()
	_ = conn.SetReadDeadline(time.Now().Add(300 * time.Millisecond))
	buf := make([]byte, 2048)
	n, _, err := conn.ReadFromUDP(buf)
	if err != nil {
		return nil
	}
	return buf[:n]
}

func expectAck(t *testing.T, conn *net.UDPConn) {
	t.Helper()
	reply := readReply(t, conn)
	if len(reply) != 1 || reply[0] != core.PacketRegisterAck {
		t.Fatalf("Expected Register ACK, got %v", reply)
	}
}

func expectReject(t *testing.T, conn *net.UDPConn, reason byte) {
	t.Helper()
	reply := readReply(t, conn)
	want := []byte{core.PacketRegisterReject, reason, core.MinProtocolVersion, core.MaxProtocolVersion}
	if string(reply) != string(want) {
		t.Fatalf("Expected Register reject %v, got %v", want, reply)
	}
}

func TestValidTicketBindsAddress(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), addr)

	expectAck(t, client)
	if got := player.SafeGetUDPAddr(); got == nil || got.String() != addr.String() {
		t.Fatalf("Expected UDP address to be bound to %v, got %v", addr, got)
	}
}

func TestRegisterUnknownSIDRejectsWithReason1(t *testing.T) {
	_, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID+1, testTicket), addr)
	expectReject(t, client, core.RejectInvalidTicket)
}

func TestRegisterWrongTicketRejectsWithReason1AndCountsFailure(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)
	ip := addr.IP.String()
	wrong := "ffffffffffffffffffffffffffffffff"

	for i := 0; i < 5; i++ {
		handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, wrong), addr)
		expectReject(t, client, core.RejectInvalidTicket)
	}
	if player.SafeGetUDPAddr() != nil {
		t.Fatal("Wrong ticket must not bind an address")
	}
	if !core.AudioLockout.IsBanned(ip) {
		t.Fatal("Expected repeated reason 1 rejects to trigger the lockout")
	}

	// Banned IPs are dropped silently, even with a valid ticket.
	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), addr)
	if reply := readReply(t, client); reply != nil {
		t.Fatalf("Expected no reply while banned, got %v", reply)
	}
}

func TestRegisterUnsupportedProtocolRejectsWithReason2(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	for _, protocol := range []byte{core.MinProtocolVersion - 1, core.MaxProtocolVersion + 1} {
		handleUDPPacket(registrationPacket(protocol, testSID, testTicket), addr)
		expectReject(t, client, core.RejectUnsupportedProtocol)
	}
	if player.SafeGetUDPAddr() != nil {
		t.Fatal("Unsupported protocol must not bind an address")
	}
	// Reason 2 must not count as a lockout failure.
	for i := 0; i < 10; i++ {
		handleUDPPacket(registrationPacket(core.MaxProtocolVersion+1, testSID, testTicket), addr)
		_ = readReply(t, client)
	}
	if core.AudioLockout.IsBanned(addr.IP.String()) {
		t.Fatal("Reason 2 rejects must not trigger the lockout")
	}
}

func TestRegisterFromOtherAddressRejectsWithReason3(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)
	other := newLocalUDP(t)
	otherAddr := other.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), addr)
	expectAck(t, client)

	for i := 0; i < 10; i++ {
		handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), otherAddr)
		expectReject(t, other, core.RejectAddressMismatch)
	}
	if got := player.SafeGetUDPAddr(); got.String() != addr.String() {
		t.Fatalf("Binding must not move to another address, got %v", got)
	}
	if core.AudioLockout.IsBanned(otherAddr.IP.String()) {
		t.Fatal("Reason 3 rejects must not trigger the lockout")
	}
}

func TestExpiredTicketCannotBindNewAddress(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(-time.Second))
	addr := client.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), addr)

	expectReject(t, client, core.RejectInvalidTicket)
	if got := player.SafeGetUDPAddr(); got != nil {
		t.Fatalf("Expired ticket must not bind a new address, got %v", got)
	}
}

func TestExpiredTicketRefreshesBoundAddress(t *testing.T) {
	player, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), addr)
	expectAck(t, client)

	// Ticket expires while the address stays bound: keepalive must still be accepted.
	core.ActiveHub.Mu.Lock()
	player.TicketExpires = time.Now().Add(-time.Second)
	core.ActiveHub.Mu.Unlock()

	handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, testTicket), addr)
	expectAck(t, client)
}

func TestMalformedRegisterIsDropped(t *testing.T) {
	_, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	pkt := registrationPacket(core.ProtocolVersion, testSID, testTicket)
	handleUDPPacket(pkt[:len(pkt)-1], addr)
	if reply := readReply(t, client); reply != nil {
		t.Fatalf("Expected truncated Register to be dropped, got %v", reply)
	}
}

func TestRejoinIssuesNewTicketAndClearsBinding(t *testing.T) {
	core.AudioLockout = core.NewAuthLockout(5, 60, 600)
	core.ActiveHub = core.Hub{Players: make(map[string]*core.ActivePlayer)}
	udpConn = newLocalUDP(t)
	client := newLocalUDP(t)
	addr := client.LocalAddr().(*net.UDPAddr)

	ticket1, sid := core.ActiveHub.RegisterPlayer("Alice", nil, "General", "127.0.0.1", "", "en", core.ProtocolVersion, "test")
	handleUDPPacket(registrationPacket(core.ProtocolVersion, sid, ticket1), addr)
	expectAck(t, client)

	ticket2, sid2 := core.ActiveHub.RegisterPlayer("Alice", nil, "General", "127.0.0.1", "", "en", core.ProtocolVersion, "test")
	if ticket2 == ticket1 {
		t.Fatal("Expected a new ticket on re-join")
	}
	player := core.ActiveHub.GetPlayerBySID(sid2)
	if player == nil || player.SafeGetUDPAddr() != nil {
		t.Fatal("Expected re-join to clear the UDP address binding")
	}

	// The old ticket is now invalid, the new one binds a new address.
	other := newLocalUDP(t)
	otherAddr := other.LocalAddr().(*net.UDPAddr)
	handleUDPPacket(registrationPacket(core.ProtocolVersion, sid2, ticket1), otherAddr)
	expectReject(t, other, core.RejectInvalidTicket)
	handleUDPPacket(registrationPacket(core.ProtocolVersion, sid2, ticket2), otherAddr)
	expectAck(t, other)
}
