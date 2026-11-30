package core

import (
	"fmt"
	"runtime/debug"
	"time"
)

// Network input limits.
const (
	// MaxPlayerMessageBytes bounds a single websocket message from a player connection.
	MaxPlayerMessageBytes = 16 * 1024
	// MaxAdminMessageBytes bounds a single websocket message from an admin connection.
	MaxAdminMessageBytes = 64 * 1024
	// MaxAudioPayloadBytes bounds a UDP audio datagram (3-byte header + Opus frame, max 1275 bytes).
	MaxAudioPayloadBytes = 1300
	// JoinTimeout is the maximum time a new connection has to send its authentication message.
	JoinTimeout = 10 * time.Second
)

// RecoverPanic logs a recovered panic. It must be called directly through defer.
func RecoverPanic(name string) {
	if r := recover(); r != nil {
		Log(fmt.Sprintf("[PANIC] %s: %v\n%s", name, r, debug.Stack()), ColorRed)
	}
}

// SafeGo runs fn in a new goroutine and logs any panic instead of crashing the process.
func SafeGo(name string, fn func()) {
	go func() {
		defer RecoverPanic(name)
		fn()
	}()
}

// SafeGoLoop runs fn in a new goroutine and restarts it after a panic.
// A normal return of fn ends the goroutine.
func SafeGoLoop(name string, fn func()) {
	go func() {
		for runRecovered(name, fn) {
			time.Sleep(time.Second)
		}
	}()
}

// runRecovered executes fn and reports whether it panicked.
func runRecovered(name string, fn func()) (panicked bool) {
	defer func() {
		if r := recover(); r != nil {
			Log(fmt.Sprintf("[PANIC] %s: %v (restarting)\n%s", name, r, debug.Stack()), ColorRed)
			panicked = true
		}
	}()
	fn()
	return false
}
