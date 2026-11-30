package position

import (
	"math"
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
	}
	for _, c := range cases {
		if got := validPosition(c.pos); got != c.want {
			t.Errorf("%s: validPosition = %v, want %v", c.name, got, c.want)
		}
	}
}
