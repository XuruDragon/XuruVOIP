package core

import (
	"crypto/sha256"
	"encoding/pem"
	"errors"
	"fmt"
	"os"
	"regexp"
	"strings"
)

// Wire protocol version range accepted by this server (see doc/protocol.md).
const (
	ProtocolVersion    = 2
	MinProtocolVersion = 2
	MaxProtocolVersion = 2
)

// CloseCodeVersionMismatch is the WebSocket close code sent after a protocol version rejection.
const CloseCodeVersionMismatch = 4001

// Error reasons related to protocol negotiation and player names.
const (
	ReasonUnsupportedVersion = "unsupported_version"
	ReasonServerOutdated     = "server_outdated"
	ReasonInvalidName        = "invalid_name"
)

// UDP packet types. Every datagram starts with one of these bytes.
const (
	PacketAudio          byte = 0x01
	PacketRelayedAudio   byte = 0x02
	PacketRegister       byte = 0x10
	PacketRegisterAck    byte = 0x11
	PacketRegisterReject byte = 0x12
	PacketPing           byte = 0x20
	PacketPong           byte = 0x21
)

// Register reject reasons.
const (
	RejectInvalidTicket       byte = 1
	RejectUnsupportedProtocol byte = 2
	RejectAddressMismatch     byte = 3
)

// UDP layout sizes.
const (
	// RegisterPacketSize is [type][protocol u8][sid u16][ticket 32].
	RegisterPacketSize = 1 + 1 + 2 + 32
	// AudioHeaderSize is [type][seq u16][audio_type u8].
	AudioHeaderSize = 1 + 2 + 1
	// MaxPingPacketBytes is the largest accepted ping datagram (type byte + 64 bytes payload).
	MaxPingPacketBytes = 65
	// AudioTicketLength is the length of the audio ticket issued in welcome.
	AudioTicketLength = 32
)

// Per-IP ping rate limit, applied independently on each UDP listener.
const (
	PingRatePerSecond = 10.0
	PingBurst         = 20.0
)

var playerNamePattern = regexp.MustCompile(`^[A-Za-z0-9_-]{3,32}$`)

// IsValidPlayerName reports whether name follows the player name rules:
// 3 to 32 characters from [A-Za-z0-9_-], not starting with the reserved "__" prefix.
func IsValidPlayerName(name string) bool {
	if strings.HasPrefix(name, "__") {
		return false
	}
	return playerNamePattern.MatchString(name)
}

// NewPingLimiter returns a per-IP rate limiter dedicated to UDP ping handling.
func NewPingLimiter() *RateLimiterHub {
	return NewRateLimiterHub(PingRatePerSecond, PingBurst)
}

// BuildPong returns the pong reply for a ping datagram, or nil when the datagram
// is not a ping or exceeds MaxPingPacketBytes.
func BuildPong(packet []byte) []byte {
	if len(packet) < 1 || len(packet) > MaxPingPacketBytes || packet[0] != PacketPing {
		return nil
	}
	reply := make([]byte, len(packet))
	reply[0] = PacketPong
	copy(reply[1:], packet[1:])
	return reply
}

// BuildRegisterReject builds a Register reject datagram with the accepted protocol range.
func BuildRegisterReject(reason byte) []byte {
	return []byte{PacketRegisterReject, reason, byte(MinProtocolVersion), byte(MaxProtocolVersion)}
}

// FormatFingerprint formats a digest as uppercase hex pairs separated by ':'.
func FormatFingerprint(digest []byte) string {
	parts := make([]string, len(digest))
	for i, b := range digest {
		parts[i] = fmt.Sprintf("%02X", b)
	}
	return strings.Join(parts, ":")
}

// CertificateFingerprintSHA256 returns the SHA-256 fingerprint of the first
// certificate (DER bytes) found in the PEM file at certPath.
func CertificateFingerprintSHA256(certPath string) (string, error) {
	data, err := os.ReadFile(certPath)
	if err != nil {
		return "", err
	}
	for {
		var block *pem.Block
		block, data = pem.Decode(data)
		if block == nil {
			return "", errors.New("no CERTIFICATE block found")
		}
		if block.Type == "CERTIFICATE" {
			sum := sha256.Sum256(block.Bytes)
			return FormatFingerprint(sum[:]), nil
		}
	}
}
