package audio

import (
	"bytes"
	"encoding/binary"
	"math"
	"net"
	"testing"
	"time"

	"xuruvoip/server/voip/core"
)

func f32(v float32) []byte {
	return binary.LittleEndian.AppendUint32(nil, math.Float32bits(v))
}

func concat(parts ...[]byte) []byte {
	return bytes.Join(parts, nil)
}

func TestBuildRelayPacketProximitySpatial(t *testing.T) {
	opus := []byte{0xAA, 0xBB}
	meta := &proximityMeta{Spatial: true, Distance: 12.5, MaxRange: 50, X: 1, Y: -2, Z: 3.25}
	got := buildRelayPacket(0x1234, core.AudioTypeProximity, 0x0102, "", meta, opus)

	want := concat(
		[]byte{0x02, 0x34, 0x12, 0x00, 0x02, 0x01, 0x01},
		f32(12.5), f32(50), f32(1), f32(-2), f32(3.25),
		opus,
	)
	if !bytes.Equal(got, want) {
		t.Fatalf("Proximity spatial relay mismatch:\n got  %v\n want %v", got, want)
	}
}

func TestBuildRelayPacketProximityNonSpatial(t *testing.T) {
	opus := []byte{0xAA}
	meta := &proximityMeta{Spatial: false, Distance: 3, MaxRange: 10, X: 99, Y: 99, Z: 99}
	got := buildRelayPacket(1, core.AudioTypeProximity, 5, "", meta, opus)

	want := concat(
		[]byte{0x02, 0x01, 0x00, 0x00, 0x05, 0x00, 0x00},
		f32(3), f32(10),
		opus,
	)
	if !bytes.Equal(got, want) {
		t.Fatalf("Proximity non-spatial relay mismatch:\n got  %v\n want %v", got, want)
	}
}

func TestBuildRelayPacketRadio(t *testing.T) {
	opus := []byte{0x01, 0x02, 0x03}
	got := buildRelayPacket(0xFFFF, core.AudioTypeRadio, 0xABCD, "ignored", nil, opus)

	want := []byte{0x02, 0xFF, 0xFF, 0x01, 0xCD, 0xAB, 0x01, 0x02, 0x03}
	if !bytes.Equal(got, want) {
		t.Fatalf("Radio relay mismatch:\n got  %v\n want %v", got, want)
	}
}

func TestBuildRelayPacketInlineName(t *testing.T) {
	got := buildRelayPacket(7, core.AudioTypeRadio, 0, "Bot", nil, []byte{0x09})
	want := []byte{0x02, 0x07, 0x00, 0x01, 0x00, 0x00, 0x03, 'B', 'o', 't', 0x09}
	if !bytes.Equal(got, want) {
		t.Fatalf("Inline name relay mismatch:\n got  %v\n want %v", got, want)
	}

	// sid 0 with proximity: name comes before the proximity metadata
	meta := &proximityMeta{Spatial: false, Distance: 1, MaxRange: 2}
	got = buildRelayPacket(7, core.AudioTypeProximity, 0, "Bot", meta, nil)
	want = concat([]byte{0x02, 0x07, 0x00, 0x00, 0x00, 0x00, 0x03, 'B', 'o', 't', 0x00}, f32(1), f32(2))
	if !bytes.Equal(got, want) {
		t.Fatalf("Inline name proximity relay mismatch:\n got  %v\n want %v", got, want)
	}
}

// setupRelayTest creates a sender and a receiver, both bound on the audio channel.
func setupRelayTest(t *testing.T) (sender, receiver *core.ActivePlayer, senderConn, receiverConn *net.UDPConn) {
	t.Helper()
	core.AudioLimit = core.NewRateLimiterHub(1000, 1000)
	core.ActiveHub = core.Hub{Players: make(map[string]*core.ActivePlayer)}
	udpConn = newLocalUDP(t)
	senderConn = newLocalUDP(t)
	receiverConn = newLocalUDP(t)

	sender = &core.ActivePlayer{
		Name:          "Alice",
		SID:           0x0203,
		ActiveChannel: "Ops",
		Pos:           &core.Position{X: 0, Y: 0, Z: 0, Zone: "Stanton"},
	}
	sender.SafeSetUDPAddr(senderConn.LocalAddr().(*net.UDPAddr))
	receiver = &core.ActivePlayer{
		Name:          "Bob",
		SID:           0x0405,
		ActiveChannel: "Ops",
		Pos:           &core.Position{X: 3, Y: 4, Z: 0, Zone: "Stanton"},
	}
	receiver.SafeSetUDPAddr(receiverConn.LocalAddr().(*net.UDPAddr))
	core.ActiveHub.Players["Alice"] = sender
	core.ActiveHub.Players["Bob"] = receiver
	return
}

func audioPacket(seq uint16, audioType byte, opus []byte) []byte {
	pkt := []byte{core.PacketAudio}
	pkt = binary.LittleEndian.AppendUint16(pkt, seq)
	pkt = append(pkt, audioType)
	return append(pkt, opus...)
}

func TestAudioRelayProximityUsesSenderSID(t *testing.T) {
	prev := core.SpatialAudioEnabled
	core.SpatialAudioEnabled = true
	defer func() { core.SpatialAudioEnabled = prev }()

	_, _, senderConn, receiverConn := setupRelayTest(t)
	opus := []byte{0x10, 0x20, 0x30}
	handleUDPPacket(audioPacket(0x0102, core.AudioTypeProximity, opus), senderConn.LocalAddr().(*net.UDPAddr))

	got := readReply(t, receiverConn)
	want := concat(
		[]byte{0x02, 0x02, 0x01, 0x00, 0x03, 0x02, 0x01},
		f32(5), f32(50), f32(0), f32(0), f32(0),
		opus,
	)
	if !bytes.Equal(got, want) {
		t.Fatalf("Relayed proximity mismatch:\n got  %v\n want %v", got, want)
	}
	if echo := readReply(t, senderConn); echo != nil {
		t.Fatalf("Sender must not receive its own audio, got %v", echo)
	}
}

// Speaker and listener in different local zones of the same parent frame: the relayed position is the speaker
// translated into the listener's local frame and the distance is computed in the parent frame.
func TestAudioRelayProximityTranslatesParentFrame(t *testing.T) {
	prev := core.SpatialAudioEnabled
	core.SpatialAudioEnabled = true
	defer func() { core.SpatialAudioEnabled = prev }()

	sender, receiver, senderConn, receiverConn := setupRelayTest(t)
	sender.Pos = &core.Position{X: 100, Y: 100, Z: 100, Zone: "oc_a18_sp_int",
		ParentZone: "ooc_stanton_3_arccorp", ParentX: 1000, ParentY: 2000, ParentZ: 3000, Shard: "s1"}
	receiver.Pos = &core.Position{X: 1, Y: 2, Z: 3, Zone: "hangar_xltop_area18",
		ParentZone: "ooc_stanton_3_arccorp", ParentX: 1006, ParentY: 2008, ParentZ: 3000, Shard: "s1"}

	opus := []byte{0x42}
	handleUDPPacket(audioPacket(7, core.AudioTypeProximity, opus), senderConn.LocalAddr().(*net.UDPAddr))

	got := readReply(t, receiverConn)
	want := concat(
		[]byte{0x02, 0x07, 0x00, 0x00, 0x03, 0x02, 0x01},
		f32(10), f32(50), f32(1-6), f32(2-8), f32(3),
		opus,
	)
	if !bytes.Equal(got, want) {
		t.Fatalf("Relayed proximity mismatch:\n got  %v\n want %v", got, want)
	}

	// Different shards: nothing is relayed
	receiver.Pos = &core.Position{X: 1, Y: 2, Z: 3, Zone: "oc_a18_sp_int", Shard: "s2"}
	handleUDPPacket(audioPacket(8, core.AudioTypeProximity, opus), senderConn.LocalAddr().(*net.UDPAddr))
	if got := readReply(t, receiverConn); got != nil {
		t.Fatalf("Proximity audio must not cross shards, got %v", got)
	}
}

func TestAudioRelayRadio(t *testing.T) {
	_, _, senderConn, receiverConn := setupRelayTest(t)
	opus := []byte{0x77}
	handleUDPPacket(audioPacket(9, core.AudioTypeRadio, opus), senderConn.LocalAddr().(*net.UDPAddr))

	got := readReply(t, receiverConn)
	want := []byte{0x02, 0x09, 0x00, 0x01, 0x03, 0x02, 0x77}
	if !bytes.Equal(got, want) {
		t.Fatalf("Relayed radio mismatch:\n got  %v\n want %v", got, want)
	}
}

func TestAudioFromUnboundAddressIsDropped(t *testing.T) {
	_, _, _, receiverConn := setupRelayTest(t)
	stranger := newLocalUDP(t)
	handleUDPPacket(audioPacket(1, core.AudioTypeRadio, []byte{0x01}), stranger.LocalAddr().(*net.UDPAddr))

	if got := readReply(t, receiverConn); got != nil {
		t.Fatalf("Audio from an unbound address must be dropped, got %v", got)
	}
}

func TestOversizedDatagramIsDropped(t *testing.T) {
	_, _, senderConn, receiverConn := setupRelayTest(t)
	opus := make([]byte, core.MaxAudioPayloadBytes)
	handleUDPPacket(audioPacket(1, core.AudioTypeRadio, opus), senderConn.LocalAddr().(*net.UDPAddr))

	if got := readReply(t, receiverConn); got != nil {
		t.Fatalf("Oversized datagram must be dropped, got %d bytes", len(got))
	}
}

func TestAudioPortPingPong(t *testing.T) {
	udpConn = newLocalUDP(t)
	audioPingLimit = core.NewPingLimiter()
	client := newLocalUDP(t)
	addr := client.LocalAddr().(*net.UDPAddr)

	// Empty and maximum payloads are answered with the same payload.
	for _, size := range []int{0, 64} {
		ping := append([]byte{core.PacketPing}, bytes.Repeat([]byte{0x5A}, size)...)
		handleUDPPacket(ping, addr)
		got := readReply(t, client)
		want := append([]byte{core.PacketPong}, ping[1:]...)
		if !bytes.Equal(got, want) {
			t.Fatalf("Pong mismatch for payload %d: got %v", size, got)
		}
	}

	// Oversized pings, the old 0xFD echo and unknown types are dropped.
	for _, pkt := range [][]byte{
		append([]byte{core.PacketPing}, make([]byte, 65)...),
		{0xFD, 0x01, 0x02},
		{core.PacketPong, 0x01},
		{0x99},
	} {
		handleUDPPacket(pkt, addr)
		if got := readReply(t, client); got != nil {
			t.Fatalf("Expected packet %v to be dropped, got %v", pkt[:1], got)
		}
	}
}

func TestAudioPortPingRateLimit(t *testing.T) {
	udpConn = newLocalUDP(t)
	audioPingLimit = core.NewPingLimiter()
	client := newLocalUDP(t)
	addr := client.LocalAddr().(*net.UDPAddr)

	for i := 0; i < 40; i++ {
		handleUDPPacket([]byte{core.PacketPing, byte(i)}, addr)
	}
	replies := 0
	_ = client.SetReadDeadline(time.Now().Add(300 * time.Millisecond))
	buf := make([]byte, 128)
	for {
		if _, _, err := client.ReadFromUDP(buf); err != nil {
			break
		}
		replies++
	}
	if replies < 20 || replies > 22 {
		t.Fatalf("Expected about %v pongs within the burst, got %d", core.PingBurst, replies)
	}
}
