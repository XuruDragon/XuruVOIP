package audio

import (
	"net"
	"sync/atomic"
	"testing"
	"time"

	"xuruvoip/server/voip/core"
)

func TestUDPWorkerPoolDropsWhenFullWithoutBlocking(t *testing.T) {
	release := make(chan struct{})
	started := make(chan struct{}, 1)
	var handled atomic.Int32
	pool := newUDPWorkerPool(1, 2, func([]byte, *net.UDPAddr) {
		select {
		case started <- struct{}{}:
		default:
		}
		<-release
		handled.Add(1)
	})

	addr := &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: 1}
	if !pool.submit([]byte{1}, addr) {
		t.Fatal("Expected the first datagram to be accepted")
	}
	<-started // the single worker is now busy

	before := udpDropped.Load()
	start := time.Now()
	accepted := 0
	for i := 0; i < 100; i++ {
		if pool.submit([]byte{byte(i)}, addr) {
			accepted++
		}
	}
	if elapsed := time.Since(start); elapsed > 500*time.Millisecond {
		t.Fatalf("submit blocked for %v with a full queue", elapsed)
	}
	if accepted != 2 {
		t.Fatalf("Expected exactly the queue capacity (2) to be accepted, got %d", accepted)
	}
	if dropped := udpDropped.Load() - before; dropped != 98 {
		t.Fatalf("Expected 98 drops to be counted, got %d", dropped)
	}

	close(release)
	pool.close()
	if n := handled.Load(); n != 3 {
		t.Fatalf("Expected the 3 accepted datagrams to be handled, got %d", n)
	}
}

func TestUDPWorkerPoolRecoversFromPanics(t *testing.T) {
	var handled atomic.Int32
	pool := newUDPWorkerPool(1, 4, func(data []byte, _ *net.UDPAddr) {
		if data[0] == 0 {
			panic("boom")
		}
		handled.Add(1)
	})
	addr := &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: 1}
	pool.submit([]byte{0}, addr)
	pool.submit([]byte{1}, addr)
	pool.close()
	if handled.Load() != 1 {
		t.Fatal("Expected the worker to survive a panicking datagram")
	}
}

func TestRegisterUnknownSIDDoesNotCountFailure(t *testing.T) {
	_, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)

	for i := 0; i < 10; i++ {
		handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID+1, testTicket), addr)
		expectReject(t, client, core.RejectInvalidTicket)
	}
	if core.AudioLockout.IsBanned(addr.IP.String()) {
		t.Fatal("Unknown sids must not trigger the audio lockout")
	}
}

func TestAudioLockoutDoesNotBlockPositionLogin(t *testing.T) {
	core.PosLockout = core.NewAuthLockout(5, 60, 600)
	_, client := setupTicketTest(t, time.Now().Add(time.Minute))
	addr := client.LocalAddr().(*net.UDPAddr)
	wrong := "ffffffffffffffffffffffffffffffff"
	for i := 0; i < 5; i++ {
		handleUDPPacket(registrationPacket(core.ProtocolVersion, testSID, wrong), addr)
		_ = readReply(t, client)
	}
	if !core.AudioLockout.IsBanned(addr.IP.String()) {
		t.Fatal("Expected the audio lockout to trigger")
	}
	if core.PosLockout.IsBanned(addr.IP.String()) {
		t.Fatal("An audio lockout must not ban the IP on the position server")
	}
}
