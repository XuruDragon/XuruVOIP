package position

import (
	"encoding/json"
	"testing"
	"time"

	"github.com/gorilla/websocket"
	"xuruvoip/server/voip/core"
)

// readUntilType reads messages until one of the given type arrives and returns it.
func readUntilType(t *testing.T, conn *websocket.Conn, msgType string) []byte {
	t.Helper()
	_ = conn.SetReadDeadline(time.Now().Add(3 * time.Second))
	for {
		_, payload, err := conn.ReadMessage()
		if err != nil {
			t.Fatalf("Expected a %q message, got %v", msgType, err)
		}
		var base core.MessageBase
		if json.Unmarshal(payload, &base) == nil && base.Type == msgType {
			return payload
		}
	}
}

func TestPositionClearIsBroadcastAndUnknownTypesAreIgnored(t *testing.T) {
	url := setupPositionsTest(t)

	connA, _ := sendJoin(t, url, map[string]interface{}{"name": "Pilot_A", "protocol": core.ProtocolVersion})
	connB, _ := sendJoin(t, url, map[string]interface{}{"name": "Pilot_B", "protocol": core.ProtocolVersion})

	pos := map[string]interface{}{
		"type": "pos",
		"pos": map[string]interface{}{
			"x": 4.74, "y": -18.77, "z": 0.98, "zone": "oc_a18_sp_int",
			"parent_zone": "ooc_stanton_3_arccorp", "parent_x": -748272.9, "parent_y": -103644.4, "parent_z": -263819.6,
			"shard": "pub_euw1b_13165946_420",
		},
		"ts_capture": 1.0,
	}
	if err := connA.WriteJSON(pos); err != nil {
		t.Fatalf("WriteJSON failed: %v", err)
	}

	var relayed core.MsgPlayerPos
	if err := json.Unmarshal(readUntilType(t, connB, "pos"), &relayed); err != nil {
		t.Fatalf("Unmarshal failed: %v", err)
	}
	if relayed.Name != "Pilot_A" || relayed.Pos.Shard != "pub_euw1b_13165946_420" ||
		relayed.Pos.ParentZone != "ooc_stanton_3_arccorp" || relayed.Pos.ParentX != -748272.9 {
		t.Fatalf("Unexpected relayed position %+v", relayed)
	}

	// A message type unknown to this server is ignored without closing the connection
	if err := connA.WriteJSON(map[string]interface{}{"type": "some_future_message"}); err != nil {
		t.Fatalf("WriteJSON failed: %v", err)
	}

	if err := connA.WriteJSON(map[string]interface{}{"type": "position_clear"}); err != nil {
		t.Fatalf("WriteJSON failed: %v", err)
	}
	var cleared core.MsgPositionClear
	if err := json.Unmarshal(readUntilType(t, connB, "position_clear"), &cleared); err != nil {
		t.Fatalf("Unmarshal failed: %v", err)
	}
	if cleared.Name != "Pilot_A" {
		t.Fatalf("Expected position_clear for Pilot_A, got %+v", cleared)
	}

	core.ActiveHub.Mu.RLock()
	p, ok := core.ActiveHub.Players["Pilot_A"]
	hasPos := ok && p.Pos != nil
	core.ActiveHub.Mu.RUnlock()
	if !ok || hasPos {
		t.Fatalf("Expected Pilot_A connected without position (present=%v, hasPos=%v)", ok, hasPos)
	}

	// The connection is still alive
	if err := connA.WriteJSON(map[string]interface{}{"type": "ping"}); err != nil {
		t.Fatalf("WriteJSON failed: %v", err)
	}
	readUntilType(t, connA, "pong")
}
