package core

import (
	"math"
	"net"
	"testing"

	"github.com/gorilla/websocket"
)

// Positions taken from the Star Citizen 4.10.3 overlay: local zone oc_a18_sp_int inside ooc_stanton_3_arccorp.
func area18(x, y, z, px, py, pz float64, shard string) *Position {
	return &Position{
		X: x, Y: y, Z: z, Zone: "oc_a18_sp_int",
		ParentZone: "ooc_stanton_3_arccorp", ParentX: px, ParentY: py, ParentZ: pz,
		Shard: shard,
	}
}

func TestRelativeFrame(t *testing.T) {
	const eps = 1e-6
	cases := []struct {
		name      string
		speaker   *Position
		listener  *Position
		wantOK    bool
		wantDist  float64
		wantFrame [3]float64
	}{
		{
			name:      "same zone uses local coordinates",
			speaker:   &Position{X: 3, Y: 4, Z: 0, Zone: "oc_a18_sp_int"},
			listener:  &Position{X: 0, Y: 0, Z: 0, Zone: "oc_a18_sp_int"},
			wantOK:    true,
			wantDist:  5,
			wantFrame: [3]float64{3, 4, 0},
		},
		{
			name:      "zone comparison ignores case",
			speaker:   &Position{X: 1, Zone: "Area18"},
			listener:  &Position{Zone: "area18"},
			wantOK:    true,
			wantDist:  1,
			wantFrame: [3]float64{1, 0, 0},
		},
		{
			name:      "same zone ignores parent coordinates",
			speaker:   area18(1, 0, 0, 5000, 0, 0, ""),
			listener:  area18(0, 0, 0, 0, 0, 0, ""),
			wantOK:    true,
			wantDist:  1,
			wantFrame: [3]float64{1, 0, 0},
		},
		{
			name:    "different zones without parent are not comparable",
			speaker: &Position{X: 1, Zone: "oc_a18_sp_int"},
			listener: &Position{
				X: 1, Zone: "hangar_xltop_area18",
				ParentZone: "ooc_stanton_3_arccorp",
			},
			wantOK: false,
		},
		{
			name:     "same coordinates in different zones are not comparable",
			speaker:  &Position{X: 1, Y: 2, Z: 3, Zone: "lorville"},
			listener: &Position{X: 1, Y: 2, Z: 3, Zone: "area18"},
			wantOK:   false,
		},
		{
			name:    "different zones with same parent use parent coordinates",
			speaker: area18(4.74, -18.77, 0.98, -748272.9, -103644.4, -263819.6, ""),
			listener: &Position{
				X: 10, Y: 20, Z: 30, Zone: "hangar_xltop_area18",
				ParentZone: "ooc_stanton_3_arccorp", ParentX: -748272.9 - 6, ParentY: -103644.4 - 8, ParentZ: -263819.6,
			},
			wantOK:    true,
			wantDist:  10,
			wantFrame: [3]float64{16, 28, 30},
		},
		{
			name:     "different parents are not comparable",
			speaker:  &Position{Zone: "a", ParentZone: "ooc_stanton_3_arccorp"},
			listener: &Position{Zone: "b", ParentZone: "ooc_stanton_2b_daymar"},
			wantOK:   false,
		},
		{
			name:      "same container uses local coordinates",
			speaker:   &Position{X: 2, Zone: "Lorville", ContainerID: "ship_1"},
			listener:  &Position{Zone: "stanton_space_void", ContainerID: "ship_1"},
			wantOK:    true,
			wantDist:  2,
			wantFrame: [3]float64{2, 0, 0},
		},
		{
			name:      "same shard is comparable",
			speaker:   &Position{X: 1, Zone: "z", Shard: "pub_euw1b_13165946_420"},
			listener:  &Position{Zone: "z", Shard: "pub_euw1b_13165946_420"},
			wantOK:    true,
			wantDist:  1,
			wantFrame: [3]float64{1, 0, 0},
		},
		{
			name:     "different shards are not comparable",
			speaker:  &Position{X: 1, Zone: "z", Shard: "pub_euw1b_13165946_420"},
			listener: &Position{Zone: "z", Shard: "pub_euw1b_13165946_421"},
			wantOK:   false,
		},
		{
			name:      "unknown speaker shard does not filter",
			speaker:   &Position{X: 1, Zone: "z"},
			listener:  &Position{Zone: "z", Shard: "pub_euw1b_13165946_421"},
			wantOK:    true,
			wantDist:  1,
			wantFrame: [3]float64{1, 0, 0},
		},
		{
			name:      "unknown listener shard does not filter",
			speaker:   &Position{X: 1, Zone: "z", Shard: "pub_euw1b_13165946_420"},
			listener:  &Position{Zone: "z"},
			wantOK:    true,
			wantDist:  1,
			wantFrame: [3]float64{1, 0, 0},
		},
		{
			name:     "different shards filter the parent frame too",
			speaker:  area18(0, 0, 0, 0, 0, 0, "shard_a"),
			listener: &Position{Zone: "other", ParentZone: "ooc_stanton_3_arccorp", Shard: "shard_b"},
			wantOK:   false,
		},
		{
			name:     "nil speaker",
			speaker:  nil,
			listener: &Position{},
			wantOK:   false,
		},
		{
			name:     "nil listener",
			speaker:  &Position{},
			listener: nil,
			wantOK:   false,
		},
	}

	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			dist, frame, ok := RelativeFrame(c.speaker, c.listener)
			if ok != c.wantOK {
				t.Fatalf("ok = %v, want %v", ok, c.wantOK)
			}
			if !ok {
				if dist != 0 || frame != [3]float64{} {
					t.Fatalf("expected zero results when not comparable, got %v %v", dist, frame)
				}
				return
			}
			if math.Abs(dist-c.wantDist) > eps {
				t.Errorf("dist = %v, want %v", dist, c.wantDist)
			}
			for i := range frame {
				if math.Abs(frame[i]-c.wantFrame[i]) > eps {
					t.Errorf("speaker in listener frame = %v, want %v", frame, c.wantFrame)
					break
				}
			}
		})
	}
}

// The distance is the same in both directions and the translated speaker position lies at that distance
// from the listener local position.
func TestRelativeFrameParentTranslationIsConsistent(t *testing.T) {
	a := &Position{X: 1, Y: 2, Z: 3, Zone: "za", ParentZone: "p", ParentX: 100, ParentY: 200, ParentZ: 300}
	b := &Position{X: -5, Y: 7, Z: 0.5, Zone: "zb", ParentZ: 311, ParentZone: "P", ParentX: 97, ParentY: 204}

	dAB, sAB, okAB := RelativeFrame(a, b)
	dBA, _, okBA := RelativeFrame(b, a)
	if !okAB || !okBA {
		t.Fatal("expected comparable positions")
	}
	if math.Abs(dAB-dBA) > 1e-9 {
		t.Fatalf("distance not symmetric: %v vs %v", dAB, dBA)
	}
	dx, dy, dz := sAB[0]-b.X, sAB[1]-b.Y, sAB[2]-b.Z
	if got := math.Sqrt(dx*dx + dy*dy + dz*dz); math.Abs(got-dAB) > 1e-9 {
		t.Fatalf("translated speaker is %v m from the listener, want %v", got, dAB)
	}
}

func TestSameShard(t *testing.T) {
	cases := []struct {
		a, b string
		want bool
	}{
		{"", "", true},
		{"s1", "", true},
		{"", "s1", true},
		{"s1", "s1", true},
		{"s1", "s2", false},
	}
	for _, c := range cases {
		if got := SameShard(&Position{Shard: c.a}, &Position{Shard: c.b}); got != c.want {
			t.Errorf("SameShard(%q, %q) = %v, want %v", c.a, c.b, got, c.want)
		}
	}
	if SameShard(nil, &Position{}) {
		t.Error("SameShard with a nil position should be false")
	}
}

func newProximityHub(positions map[string]*Position) *Hub {
	h := &Hub{
		Players: make(map[string]*ActivePlayer),
		Admins:  make(map[*websocket.Conn]*AdminSession),
	}
	for name, pos := range positions {
		h.Players[name] = &ActivePlayer{
			Name:    name,
			Pos:     pos,
			UDPAddr: &net.UDPAddr{IP: net.ParseIP("127.0.0.1"), Port: 12345},
		}
	}
	return h
}

func proximityNames(players []*ActivePlayer) map[string]bool {
	names := make(map[string]bool, len(players))
	for _, p := range players {
		names[p.Name] = true
	}
	return names
}

func TestProximityWithShardAndZoneHierarchy(t *testing.T) {
	const shardA = "pub_euw1b_13165946_420"
	const shardB = "pub_euw1b_13165946_421"
	cases := []struct {
		name     string
		listener *Position
		want     bool
	}{
		{"same zone same shard within range", &Position{X: 10, Zone: "oc_a18_sp_int", Shard: shardA}, true},
		{"same zone different shard", &Position{X: 10, Zone: "oc_a18_sp_int", Shard: shardB}, false},
		{"same zone unknown shard", &Position{X: 10, Zone: "oc_a18_sp_int"}, true},
		{"same zone out of range", &Position{X: 60, Zone: "oc_a18_sp_int", Shard: shardA}, false},
		{"same zone coordinates in another zone", &Position{X: 1, Zone: "hangar_xltop_area18", Shard: shardA}, false},
		{"other zone same parent within range", &Position{
			X: 9999, Zone: "hangar_xltop_area18", Shard: shardA,
			ParentZone: "ooc_stanton_3_arccorp", ParentX: 1000 + 30, ParentY: 2000, ParentZ: 3000,
		}, true},
		{"other zone same parent out of range", &Position{
			Zone: "hangar_xltop_area18", Shard: shardA,
			ParentZone: "ooc_stanton_3_arccorp", ParentX: 1000 + 51, ParentY: 2000, ParentZ: 3000,
		}, false},
		{"other zone same parent different shard", &Position{
			Zone: "hangar_xltop_area18", Shard: shardB,
			ParentZone: "ooc_stanton_3_arccorp", ParentX: 1000, ParentY: 2000, ParentZ: 3000,
		}, false},
		{"other zone without parent (old client)", &Position{Zone: "hangar_xltop_area18"}, false},
	}

	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			h := newProximityHub(map[string]*Position{
				"Alice": {
					Zone: "oc_a18_sp_int", Shard: shardA,
					ParentZone: "ooc_stanton_3_arccorp", ParentX: 1000, ParentY: 2000, ParentZ: 3000,
				},
				"Bob": c.listener,
			})
			got := proximityNames(h.GetAudioPlayersInProximity("Alice"))["Bob"]
			if got != c.want {
				t.Fatalf("Bob in proximity of Alice = %v, want %v", got, c.want)
			}
		})
	}
}

func TestHailInRangeWithShardAndZoneHierarchy(t *testing.T) {
	base := &Position{Zone: "za", Shard: "s1", ParentZone: "ooc_stanton_2b_daymar", ParentX: 0}
	cases := []struct {
		name  string
		other *Position
		want  bool
	}{
		{"same zone within range", &Position{X: 4000, Zone: "za", Shard: "s1"}, true},
		{"same zone beyond range", &Position{X: 6000, Zone: "za", Shard: "s1"}, false},
		{"same zone different shard", &Position{X: 1, Zone: "za", Shard: "s2"}, false},
		{"same zone unknown shard", &Position{X: 1, Zone: "za"}, true},
		{"other zone same parent within range", &Position{Zone: "zb", Shard: "s1", ParentZone: "ooc_stanton_2b_daymar", ParentX: 4999}, true},
		{"other zone same parent beyond range", &Position{Zone: "zb", Shard: "s1", ParentZone: "ooc_stanton_2b_daymar", ParentX: 5001}, false},
		{"other zone no parent", &Position{Zone: "zb", Shard: "s1"}, false},
		{"nil position", nil, false},
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			if got := hailInRange(base, c.other); got != c.want {
				t.Fatalf("hailInRange = %v, want %v", got, c.want)
			}
			if got := hailInRange(c.other, base); got != c.want {
				t.Fatalf("hailInRange (reversed) = %v, want %v", got, c.want)
			}
		})
	}
}

func TestClearPositionRemovesPlayerFromProximityAndEndsHail(t *testing.T) {
	h := newProximityHub(map[string]*Position{
		"Alice": {Zone: "za"},
		"Bob":   {X: 3, Zone: "za"},
	})
	h.Players["Alice"].HailState = HailStateConnected
	h.Players["Alice"].HailPeer = "Bob"
	h.Players["Bob"].HailState = HailStateConnected
	h.Players["Bob"].HailPeer = "Alice"
	h.Players["Alice"].ActiveChannel = "Ops"

	if !h.ClearPosition("Bob") {
		t.Fatal("ClearPosition should report a cleared position")
	}
	if h.Players["Bob"].Pos != nil {
		t.Fatal("Bob position should be nil")
	}
	if len(h.GetAudioPlayersInProximity("Alice")) != 0 {
		t.Fatal("Bob should no longer be in proximity")
	}
	if h.Players["Alice"].HailState != HailStateIdle || h.Players["Bob"].HailState != HailStateIdle {
		t.Fatal("the connected hail call should end")
	}
	if h.Players["Alice"].ActiveChannel != "Ops" {
		t.Fatal("radio state must be unaffected")
	}

	if h.ClearPosition("Bob") {
		t.Fatal("clearing an already cleared position should report nothing to broadcast")
	}
	if h.ClearPosition("Nobody") {
		t.Fatal("clearing an unknown player should fail")
	}

	// A new position restores proximity
	h.UpdatePosition("Bob", Position{X: 3, Zone: "za"})
	if !proximityNames(h.GetAudioPlayersInProximity("Alice"))["Bob"] {
		t.Fatal("a new position should restore proximity")
	}
}
