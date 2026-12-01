package core

import "testing"

func TestParseVersionValid(t *testing.T) {
	cases := []struct {
		in      string
		numbers [4]uint64
		pre     int
	}{
		{"1.2.3", [4]uint64{1, 2, 3, 0}, 0},
		{"v1.2.3", [4]uint64{1, 2, 3, 0}, 0},
		{"1.2.3.4", [4]uint64{1, 2, 3, 4}, 0},
		{"10.0", [4]uint64{10, 0, 0, 0}, 0},
		{"1.0.0-RC1", [4]uint64{1, 0, 0, 0}, 1},
		{"v1.0.0-beta.2", [4]uint64{1, 0, 0, 0}, 2},
		{"1.0.0-beta.2+abc123", [4]uint64{1, 0, 0, 0}, 2},
		{"1.0.0+build.5", [4]uint64{1, 0, 0, 0}, 0},
	}
	for _, c := range cases {
		v, err := ParseVersion(c.in)
		if err != nil {
			t.Fatalf("ParseVersion(%q) returned error: %v", c.in, err)
		}
		if v.Numbers != c.numbers || len(v.Prerelease) != c.pre {
			t.Errorf("ParseVersion(%q) = %+v, want numbers %v and %d prerelease identifiers", c.in, v, c.numbers, c.pre)
		}
	}
}

func TestParseVersionInvalid(t *testing.T) {
	for _, in := range []string{"", "dev", "abc", "v", "1..2", "1.2.3.4.5", "1.2.3-", "1.2.3-beta..1", "1.2.x", "-1.2.3", "1.2.3-be_ta"} {
		if _, err := ParseVersion(in); err == nil {
			t.Errorf("ParseVersion(%q) succeeded, want error", in)
		}
	}
}

func TestCompareVersionsPrecedence(t *testing.T) {
	// Ordered list taken from the semantic versioning 2.0.0 specification, section 11.
	ordered := []string{
		"1.0.0-alpha",
		"1.0.0-alpha.1",
		"1.0.0-alpha.beta",
		"1.0.0-beta",
		"1.0.0-beta.2",
		"1.0.0-beta.11",
		"1.0.0-rc.1",
		"1.0.0",
		"1.0.1-RC1",
		"1.0.1",
		"1.1.0",
		"2.0.0",
	}
	for i := 0; i < len(ordered); i++ {
		for j := 0; j < len(ordered); j++ {
			a, err := ParseVersion(ordered[i])
			if err != nil {
				t.Fatal(err)
			}
			b, err := ParseVersion(ordered[j])
			if err != nil {
				t.Fatal(err)
			}
			want := 0
			if i < j {
				want = -1
			} else if i > j {
				want = 1
			}
			if got := a.Compare(b); got != want {
				t.Errorf("Compare(%s, %s) = %d, want %d", ordered[i], ordered[j], got, want)
			}
		}
	}
}

func TestIsNewerVersion(t *testing.T) {
	cases := []struct {
		latest, current string
		want            bool
	}{
		{"v1.1.0", "1.0.0", true},
		{"v1.0.0", "1.0.0-RC1", true},
		{"v1.0.0-RC2", "1.0.0-RC1", true},
		{"v2.0.0.0", "1.9.9.9", true},
		{"v1.0.0-RC1", "1.0.0", false},
		{"v1.0.0", "1.0.0", false},
		{"v1.0.0", "1.0.0.0", false},
		{"1.0.0+meta", "1.0.0", false},
		{"v0.9.5", "1.0.0", false},
		{"", "1.0.0", false},
		{"v1.0.0", "dev", false},
		{"garbage", "1.0.0", false},
	}
	for _, c := range cases {
		if got := IsNewerVersion(c.latest, c.current); got != c.want {
			t.Errorf("IsNewerVersion(%q, %q) = %v, want %v", c.latest, c.current, got, c.want)
		}
	}
}

func TestIsDevBuildAndLabel(t *testing.T) {
	saved := ServerVersion
	defer func() { ServerVersion = saved }()

	ServerVersion = DevVersion
	if !IsDevBuild() || ServerVersionLabel() != "dev" {
		t.Errorf("dev build not detected: IsDevBuild=%v label=%q", IsDevBuild(), ServerVersionLabel())
	}

	ServerVersion = "1.2.3-RC1"
	if IsDevBuild() || ServerVersionLabel() != "v1.2.3-RC1" {
		t.Errorf("release build misdetected: IsDevBuild=%v label=%q", IsDevBuild(), ServerVersionLabel())
	}

	ServerVersion = "not-a-version"
	if !IsDevBuild() {
		t.Error("unparseable version must be treated as a dev build")
	}
}
