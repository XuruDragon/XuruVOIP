package audio

import (
	"bytes"
	"errors"
	"net"
	"os"
	"path/filepath"
	"sync"
	"testing"
	"time"

	"xuruvoip/server/voip/core"
)

// readOggPackets returns the packet of every page of an Ogg file written with one packet per page.
func readOggPackets(t *testing.T, data []byte) [][]byte {
	t.Helper()
	var packets [][]byte
	for off := 0; off < len(data); {
		if len(data)-off < 27 || string(data[off:off+4]) != "OggS" {
			t.Fatalf("Invalid page header at offset %d", off)
		}
		nseg := int(data[off+26])
		body := off + 27 + nseg
		size := 0
		for _, l := range data[off+27 : body] {
			size += int(l)
		}
		if body+size > len(data) {
			t.Fatalf("Page at offset %d overruns the file", off)
		}
		packets = append(packets, data[body:body+size])
		off = body + size
	}
	return packets
}

func TestOggWriterPacketSizeGuard(t *testing.T) {
	path := filepath.Join(t.TempDir(), "guard.ogg")
	w, err := NewOggWriter(path)
	if err != nil {
		t.Fatalf("NewOggWriter failed: %v", err)
	}
	if err := w.WriteOpusPacket(make([]byte, maxOggPacket+1)); !errors.Is(err, errOggPacketTooLarge) {
		t.Fatalf("Expected an oversized packet to be rejected, got %v", err)
	}
	sizes := []int{maxOggPacket, 255, 510, 1300}
	for _, size := range sizes {
		if err := w.WriteOpusPacket(bytes.Repeat([]byte{0x5A}, size)); err != nil {
			t.Fatalf("WriteOpusPacket(%d) failed: %v", size, err)
		}
	}
	if err := w.Close(); err != nil {
		t.Fatalf("Close failed: %v", err)
	}

	data, err := os.ReadFile(path)
	if err != nil {
		t.Fatalf("ReadFile failed: %v", err)
	}
	packets := readOggPackets(t, data)
	if len(packets) != 2+len(sizes) {
		t.Fatalf("Expected %d pages, got %d", 2+len(sizes), len(packets))
	}
	for i, size := range sizes {
		if len(packets[2+i]) != size {
			t.Errorf("Packet %d: expected %d bytes, got %d", i, size, len(packets[2+i]))
		}
	}
}

func TestAarRecordingClosedWhenSpeakerLeaves(t *testing.T) {
	tempDir, err := os.MkdirTemp("", "aar_leave_test")
	if err != nil {
		t.Fatalf("Failed to create temp dir: %v", err)
	}
	t.Cleanup(func() { _ = os.RemoveAll(tempDir) })
	t.Setenv("XURUVOIP_DATA_DIR", tempDir)
	if err := core.InitDB(); err != nil {
		t.Fatalf("Failed to initialize database: %v", err)
	}
	prev := core.EnableAarRecording
	core.EnableAarRecording = true
	t.Cleanup(func() { core.EnableAarRecording = prev })
	SetAarRecordingTarget("radio:Ops", true)
	t.Cleanup(func() { SetAarRecordingTarget("radio:Ops", false) })

	_, _, senderConn, _ := setupRelayTest(t)
	handleUDPPacket(audioPacket(1, core.AudioTypeRadio, []byte{0x01, 0x02}), senderConn.LocalAddr().(*net.UDPAddr))

	aarMu.Lock()
	session := activeRecordings["Alice"]
	aarMu.Unlock()
	if session == nil {
		t.Fatal("Expected a recording session for the speaker")
	}
	session.mu.Lock()
	session.StartTime = time.Now().Add(-time.Second)
	session.mu.Unlock()

	// The speaker leaves while still talking: the talking sweep never sees it again.
	if !core.ActiveHub.RemovePlayer("Alice") {
		t.Fatal("Expected Alice to be removed")
	}

	aarMu.Lock()
	_, still := activeRecordings["Alice"]
	aarMu.Unlock()
	session.mu.Lock()
	closed := session.closed
	session.mu.Unlock()
	if still || !closed {
		t.Fatalf("Expected the recording to be closed on leave (still=%v closed=%v)", still, closed)
	}
	list, err := core.DBGetAarRecordings()
	if err != nil {
		t.Fatalf("DBGetAarRecordings failed: %v", err)
	}
	found := false
	for _, rec := range list {
		found = found || rec.ID == session.ID
	}
	if !found {
		t.Errorf("Expected the recording row to be written, got %+v", list)
	}
}

func setVoiceSend(ch chan []byte) {
	bridgeMu.Lock()
	voiceSend = ch
	bridgeMu.Unlock()
}

func TestSendToDiscordSkipsEmptyFrames(t *testing.T) {
	prev := core.EnableDiscordBridge
	core.EnableDiscordBridge = true
	t.Cleanup(func() { core.EnableDiscordBridge = prev })
	SetDiscordBridgeChannel("General")
	ch := make(chan []byte, 4)
	setVoiceSend(ch)
	t.Cleanup(func() { setVoiceSend(nil) })

	SendToDiscord("General", nil)
	SendToDiscord("General", []byte{})
	if len(ch) != 0 {
		t.Fatalf("Expected end-of-transmission frames to be skipped, got %d queued", len(ch))
	}
	SendToDiscord("General", []byte{0xAA})
	SendToDiscord("Other", []byte{0xBB})
	if len(ch) != 1 {
		t.Fatalf("Expected one forwarded frame, got %d", len(ch))
	}
}

func TestDiscordBridgeConcurrentAccess(t *testing.T) {
	prev := core.EnableDiscordBridge
	core.EnableDiscordBridge = true
	t.Cleanup(func() { core.EnableDiscordBridge = prev })
	SetDiscordBridgeChannel("General")

	stop := make(chan struct{})
	var wg sync.WaitGroup
	for i := 0; i < 4; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			for {
				select {
				case <-stop:
					return
				default:
					SendToDiscord("General", []byte{0x01})
				}
			}
		}()
	}
	for i := 0; i < 20; i++ {
		setVoiceSend(make(chan []byte, 2))
		CloseDiscordBridge()
	}
	close(stop)
	wg.Wait()
}

func TestDiscordChannelTrackingIgnoresStaleSwitch(t *testing.T) {
	SetDiscordBridgeChannel("General")
	discordBridgeChanMu.RLock()
	base := discordBridgeSeq
	discordBridgeChanMu.RUnlock()

	// A later switch applied first wins over an older one delivered late.
	if _, switched := trackDiscordBridgeChannel("Alpha", base+2); !switched {
		t.Fatal("Expected the newer switch to apply")
	}
	if _, switched := trackDiscordBridgeChannel("Bravo", base+1); switched {
		t.Error("Expected the older switch to be ignored")
	}
	if ch := GetDiscordBridgeChannel(); ch != "Alpha" {
		t.Errorf("Expected the bridge to stay on Alpha, got %q", ch)
	}
}
