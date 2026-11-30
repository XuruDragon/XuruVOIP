package core

import (
	"encoding/json"
	"sync"
	"time"

	"github.com/gorilla/websocket"
)

// Websocket writer and keepalive settings.
const (
	// SendQueueSize is the number of outgoing messages buffered per connection before it is considered too slow.
	SendQueueSize = 256
	// WriteTimeout bounds every single websocket write.
	WriteTimeout = 5 * time.Second
	// PingInterval is the period of websocket pings sent to player connections.
	PingInterval = 20 * time.Second
	// PlayerReadTimeout closes a player connection that sent nothing (not even a pong) for this long.
	PlayerReadTimeout = 60 * time.Second
)

// connWriter owns every write to one websocket connection after registration.
type connWriter struct {
	conn       *websocket.Conn
	queue      chan []byte
	done       chan struct{}
	closeOnce  sync.Once
	onOverflow func()
}

// newConnWriter starts the writer goroutine of conn. A zero ping interval disables pings.
// onOverflow, when set, runs in its own goroutine after the connection was closed for being too slow.
func newConnWriter(conn *websocket.Conn, ping time.Duration, onOverflow func()) *connWriter {
	w := &connWriter{
		conn:       conn,
		queue:      make(chan []byte, SendQueueSize),
		done:       make(chan struct{}),
		onOverflow: onOverflow,
	}
	go w.run(ping)
	return w
}

func (w *connWriter) run(ping time.Duration) {
	defer w.close()
	defer RecoverPanic("websocket writer")

	var tick <-chan time.Time
	if ping > 0 {
		ticker := time.NewTicker(ping)
		defer ticker.Stop()
		tick = ticker.C
	}
	for {
		select {
		case <-w.done:
			return
		case data := <-w.queue:
			_ = w.conn.SetWriteDeadline(time.Now().Add(WriteTimeout))
			if err := w.conn.WriteMessage(websocket.TextMessage, data); err != nil {
				return
			}
		case <-tick:
			if err := w.conn.WriteControl(websocket.PingMessage, nil, time.Now().Add(WriteTimeout)); err != nil {
				return
			}
		}
	}
}

// send queues data without blocking. A full queue closes the connection.
func (w *connWriter) send(data []byte) bool {
	select {
	case <-w.done:
		return false
	default:
	}
	select {
	case w.queue <- data:
		return true
	default:
		if w.close() && w.onOverflow != nil {
			SafeGo("slow consumer cleanup", w.onOverflow)
		}
		return false
	}
}

// close stops the writer goroutine and closes the connection. It is idempotent and
// reports whether this call performed the close.
func (w *connWriter) close() bool {
	closedNow := false
	w.closeOnce.Do(func() {
		closedNow = true
		close(w.done)
		_ = w.conn.Close()
	})
	return closedNow
}

// closed reports whether the writer was closed.
func (w *connWriter) closed() bool {
	select {
	case <-w.done:
		return true
	default:
		return false
	}
}

// encodeJSON serializes msg exactly like websocket.Conn.WriteJSON (trailing newline included).
func encodeJSON(msg interface{}) ([]byte, error) {
	data, err := json.Marshal(msg)
	if err != nil {
		return nil, err
	}
	return append(data, '\n'), nil
}
