package position

import (
	"math"
	"strings"
	"testing"

	"xuruvoip/server/voip/core"
)

func TestValidPosition(t *testing.T) {
	cases := []struct {
		name string
		pos  core.Position
		want bool
	}{
		{"origin", core.Position{}, true},
		{"system scale", core.Position{X: 1.9e10, Y: -2.6e9, Z: 5e8}, true},
		{"bound", core.Position{X: MaxCoordinate, Y: -MaxCoordinate}, true},
		{"NaN", core.Position{X: math.NaN()}, false},
		{"+Inf", core.Position{Y: math.Inf(1)}, false},
		{"-Inf", core.Position{Z: math.Inf(-1)}, false},
		{"MaxFloat64", core.Position{X: math.MaxFloat64}, false},
		{"beyond bound", core.Position{Z: -1.0001e12}, false},
		{"parent frame", core.Position{ParentZone: "ooc_stanton_3_arccorp", ParentX: 1.85e10, ParentY: -2.2e10}, true},
		{"parent NaN", core.Position{ParentX: math.NaN()}, false},
		{"parent +Inf", core.Position{ParentY: math.Inf(1)}, false},
		{"parent beyond bound", core.Position{ParentZ: 2e12}, false},
		{"shard", core.Position{Shard: "pub_euw1b_13165946_420"}, true},
		{"shard too long", core.Position{Shard: strings.Repeat("s", MaxPositionLabelLen+1)}, false},
		{"parent zone too long", core.Position{ParentZone: strings.Repeat("z", MaxPositionLabelLen+1)}, false},
	}
	for _, c := range cases {
		if got := validPosition(c.pos); got != c.want {
			t.Errorf("%s: validPosition = %v, want %v", c.name, got, c.want)
		}
	}
}
