package core

import (
	"math"
	"strings"
)

// SameShard reports whether two positions may be on the same game server. It is false only when both
// shards are known and differ: an unknown shard on either side never filters.
func SameShard(a, b *Position) bool {
	if a == nil || b == nil {
		return false
	}
	return a.Shard == "" || b.Shard == "" || a.Shard == b.Shard
}

// sameLocalFrame reports whether the local coordinates of a and b are expressed in the same frame:
// same non-empty container, or same zone. Two empty zones (positions without zone information) are
// treated as the same frame, as before zones were checked.
func sameLocalFrame(a, b *Position) bool {
	if a.ContainerID != "" && a.ContainerID == b.ContainerID {
		return true
	}
	return strings.EqualFold(a.Zone, b.Zone)
}

// sameParentFrame reports whether a and b both carry a parent frame and it is the same one.
func sameParentFrame(a, b *Position) bool {
	return a.ParentZone != "" && b.ParentZone != "" && strings.EqualFold(a.ParentZone, b.ParentZone)
}

// RelativeFrame compares a speaker position with a listener position.
//
// Rules, in order:
//   - both shards known and different: not comparable;
//   - same local frame (same container, or same zone): local coordinates are compared;
//   - same parent frame (planet or object container, else solar system): parent coordinates are compared;
//   - otherwise: not comparable (a player without parent information needs the same local zone).
//
// dist is the distance in the frame used. speakerInListenerFrame is the speaker position expressed in the
// listener's local frame: the speaker local coordinates when the local frame is shared, otherwise
// listener_local + (speaker_parent - listener_parent). In the parent case the distance is exact but the
// direction is approximate, since a local frame may be rotated relative to its parent.
// ok is false when the positions cannot be compared; the other results are then zero.
func RelativeFrame(speaker, listener *Position) (dist float64, speakerInListenerFrame [3]float64, ok bool) {
	if speaker == nil || listener == nil || !SameShard(speaker, listener) {
		return 0, [3]float64{}, false
	}

	if sameLocalFrame(speaker, listener) {
		dx := speaker.X - listener.X
		dy := speaker.Y - listener.Y
		dz := speaker.Z - listener.Z
		return math.Sqrt(dx*dx + dy*dy + dz*dz), [3]float64{speaker.X, speaker.Y, speaker.Z}, true
	}

	if sameParentFrame(speaker, listener) {
		dx := speaker.ParentX - listener.ParentX
		dy := speaker.ParentY - listener.ParentY
		dz := speaker.ParentZ - listener.ParentZ
		return math.Sqrt(dx*dx + dy*dy + dz*dz),
			[3]float64{listener.X + dx, listener.Y + dy, listener.Z + dz}, true
	}

	return 0, [3]float64{}, false
}

// ProximityRange returns the proximity audio range in meters: 10 m when either player uses whisper mode, else 50 m.
func ProximityRange(speakerShort, listenerShort bool) float64 {
	if speakerShort || listenerShort {
		return 10.0
	}
	return 50.0
}
