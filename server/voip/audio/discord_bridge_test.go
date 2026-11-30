package audio

import (
	"encoding/binary"
	"net"
	"os"
	"testing"
	"time"

	"xuruvoip/server/voip/core"
)

func TestDiscordBridgeStartDisabled(t *testing.T) {
	// Disable bridge explicitly
	core.EnableDiscordBridge = false
	defer func() { core.EnableDiscordBridge = true }()

	// Ensure no panic when starting
	StartDiscordBridge()
}

func TestDiscordBridgeMissingCredentials(t *testing.T) {
	core.EnableDiscordBridge = true
	os.Unsetenv("XURUVOIP_DISCORD_TOKEN")
	os.Unsetenv("XURUVOIP_DISCORD_GUILD_ID")
	os.Unsetenv("XURUVOIP_DISCORD_CHANNEL_ID")

	// Should skip cleanly without panicking
	StartDiscordBridge()
}

func TestInjectRadioAudio(t *testing.T) {
	// Initialize ActiveHub state
	core.ActiveHub = core.Hub{
		Players: make(map[string]*core.ActivePlayer),
	}

	// Listen on a local UDP address to act as the client
	clientAddr, err := net.ResolveUDPAddr("udp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("Failed to resolve client UDP address: %v", err)
	}
	clientConn, err := net.ListenUDP("udp", clientAddr)
	if err != nil {
		t.Fatalf("Failed to listen client UDP: %v", err)
	}
	defer clientConn.Close()

	resolvedClientAddr := clientConn.LocalAddr().(*net.UDPAddr)

	// Create target player listening to "General"
	targetPlayer := &core.ActivePlayer{
		Name:              "Alice",
		ActiveChannel:     "General",
		ListeningChannels: []string{"General"},
	}
	targetPlayer.SafeSetUDPAddr(resolvedClientAddr)
	core.ActiveHub.Players["Alice"] = targetPlayer

	// Setup server UDP connection
	serverAddr, err := net.ResolveUDPAddr("udp", "127.0.0.1:0")
	if err != nil {
		t.Fatalf("Failed to resolve server UDP address: %v", err)
	}
	serverConn, err := net.ListenUDP("udp", serverAddr)
	if err != nil {
		t.Fatalf("Failed to listen server UDP: %v", err)
	}
	defer serverConn.Close()

	// Set the global package-level udpConn
	udpConn = serverConn

	// Call InjectRadioAudio to send dummy Opus data
	dummyOpus := []byte{0x12, 0x34, 0x56, 0x78}
	InjectRadioAudio("DiscordBot", 42, dummyOpus, "General")

	// Read packet from client connection
	clientConn.SetReadDeadline(time.Now().Add(1 * time.Second))
	buf := make([]byte, 1024)
	n, _, err := clientConn.ReadFrom(buf)
	if err != nil {
		t.Fatalf("Failed to read UDP packet on client: %v", err)
	}

	packet := buf[:n]
	if len(packet) < 7 {
		t.Fatalf("Packet too short: %d bytes", len(packet))
	}

	// Format: [0x02] [Seq u16 LE] [AudioType] [SID u16 LE = 0] [NameLen] [Name] [AudioData]
	if packet[0] != core.PacketRelayedAudio {
		t.Fatalf("Expected relayed audio packet type 0x02, got 0x%02X", packet[0])
	}

	seq := binary.LittleEndian.Uint16(packet[1:3])
	if seq != 42 {
		t.Errorf("Expected sequence 42, got %d", seq)
	}

	audioType := packet[3]
	if audioType != core.AudioTypeRadio {
		t.Errorf("Expected audio type %d (Radio), got %d", core.AudioTypeRadio, audioType)
	}

	if sid := binary.LittleEndian.Uint16(packet[4:6]); sid != 0 {
		t.Fatalf("Expected sid 0 for external speaker, got %d", sid)
	}

	nameLen := int(packet[6])
	expectedName := "DiscordBot"
	if nameLen != len(expectedName) {
		t.Fatalf("Expected name length %d, got %d", len(expectedName), nameLen)
	}

	name := string(packet[7 : 7+nameLen])
	if name != expectedName {
		t.Errorf("Expected sender name '%s', got '%s'", expectedName, name)
	}

	audioData := packet[7+nameLen:]
	if string(audioData) != string(dummyOpus) {
		t.Errorf("Expected audio data %v, got %v", dummyOpus, audioData)
	}
}

func TestDiscordBridgeChannelSwitching(t *testing.T) {
	// Initialize configurations
	core.DiscordDynamicTracking = true
	core.DiscordLeaderUsername = "CommanderBob"
	core.EnableDiscordBridge = true
	SetDiscordBridgeChannel("General")

	// Call StartDiscordBridge to bind the core.OnPlayerChannelChanged callback
	StartDiscordBridge()

	// Setup Hub and Player
	core.ActiveHub = core.Hub{
		Players: make(map[string]*core.ActivePlayer),
	}

	bob := &core.ActivePlayer{
		Name:          "CommanderBob",
		ActiveChannel: "General",
		Profile:       "Soldier",
	}
	core.ActiveHub.Players["CommanderBob"] = bob

	// Scenario 1: A leader (CommanderBob) changes channel -> Bridge channel should update
	core.ActiveHub.UpdateChannel("CommanderBob", "Squad_Alpha")
	time.Sleep(50 * time.Millisecond) // wait for async goroutine callback to run

	ch := GetDiscordBridgeChannel()
	if ch != "Squad_Alpha" {
		t.Errorf("Expected bridge channel to switch to 'Squad_Alpha', got '%s'", ch)
	}

	// Scenario 2: A non-leader with profile "Command" changes channel -> Bridge channel should update
	charlie := &core.ActivePlayer{
		Name:          "Charlie",
		ActiveChannel: "General",
		Profile:       "Command",
	}
	core.ActiveHub.Players["Charlie"] = charlie

	core.ActiveHub.UpdateChannel("Charlie", "Op_Delta")
	time.Sleep(50 * time.Millisecond)

	ch = GetDiscordBridgeChannel()
	if ch != "Op_Delta" {
		t.Errorf("Expected bridge channel to switch to 'Op_Delta' for Command profile, got '%s'", ch)
	}

	// Scenario 3: A non-leader normal player changes channel -> Bridge channel should NOT update
	soldier := &core.ActivePlayer{
		Name:          "Joe",
		ActiveChannel: "General",
		Profile:       "Soldier",
	}
	core.ActiveHub.Players["Joe"] = soldier

	core.ActiveHub.UpdateChannel("Joe", "General")
	time.Sleep(50 * time.Millisecond)

	ch = GetDiscordBridgeChannel()
	if ch != "Op_Delta" {
		t.Errorf("Expected bridge channel to remain 'Op_Delta', got '%s'", ch)
	}
}
