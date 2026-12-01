package core

import (
	"fmt"
	"strconv"
	"strings"
)

// DevVersion is the version reported by builds that were not produced by the
// release pipeline. Release builds override ServerVersion through
// -ldflags "-X xuruvoip/server/voip/core.ServerVersion=<semver>".
const DevVersion = "dev"

// Version is a parsed semantic version. Up to four numeric components are
// accepted (missing components are zero) so that Windows style versions such
// as 1.2.3.0 compare equal to 1.2.3. Build metadata ("+...") is ignored.
type Version struct {
	Numbers    [4]uint64
	Prerelease []string
}

// ParseVersion parses strings such as "v1.2.3", "1.2.3-RC1", "1.2.3-beta.2+sha"
// or "1.2.3.4". It returns an error for anything that is not a version.
func ParseVersion(s string) (Version, error) {
	var v Version
	s = strings.TrimSpace(s)
	s = strings.TrimPrefix(strings.TrimPrefix(s, "v"), "V")
	if i := strings.IndexByte(s, '+'); i >= 0 {
		s = s[:i]
	}
	core := s
	if i := strings.IndexByte(s, '-'); i >= 0 {
		core = s[:i]
		pre := s[i+1:]
		if pre == "" {
			return v, fmt.Errorf("invalid version %q: empty prerelease", s)
		}
		for _, id := range strings.Split(pre, ".") {
			if id == "" || !isAlphanumericIdentifier(id) {
				return v, fmt.Errorf("invalid version %q: bad prerelease identifier %q", s, id)
			}
			v.Prerelease = append(v.Prerelease, id)
		}
	}
	parts := strings.Split(core, ".")
	if core == "" || len(parts) > 4 {
		return v, fmt.Errorf("invalid version %q", s)
	}
	for i, p := range parts {
		if p == "" || !isDigits(p) {
			return v, fmt.Errorf("invalid version %q: bad numeric component %q", s, p)
		}
		n, err := strconv.ParseUint(p, 10, 64)
		if err != nil {
			return v, fmt.Errorf("invalid version %q: %w", s, err)
		}
		v.Numbers[i] = n
	}
	return v, nil
}

// IsPrerelease reports whether the version carries a prerelease label.
func (v Version) IsPrerelease() bool {
	return len(v.Prerelease) > 0
}

// Compare returns -1, 0 or 1 following semantic versioning 2.0.0 precedence:
// numeric components first, then a prerelease version is lower than the
// matching release, then prerelease identifiers are compared one by one.
func (v Version) Compare(o Version) int {
	for i := range v.Numbers {
		if v.Numbers[i] != o.Numbers[i] {
			if v.Numbers[i] < o.Numbers[i] {
				return -1
			}
			return 1
		}
	}
	switch {
	case len(v.Prerelease) == 0 && len(o.Prerelease) == 0:
		return 0
	case len(v.Prerelease) == 0:
		return 1
	case len(o.Prerelease) == 0:
		return -1
	}
	for i := 0; i < len(v.Prerelease) && i < len(o.Prerelease); i++ {
		if c := comparePrereleaseIdentifier(v.Prerelease[i], o.Prerelease[i]); c != 0 {
			return c
		}
	}
	switch {
	case len(v.Prerelease) < len(o.Prerelease):
		return -1
	case len(v.Prerelease) > len(o.Prerelease):
		return 1
	}
	return 0
}

// IsNewerVersion reports whether latest has a strictly higher precedence than
// current. It returns false when either string cannot be parsed.
func IsNewerVersion(latest, current string) bool {
	l, err := ParseVersion(latest)
	if err != nil {
		return false
	}
	c, err := ParseVersion(current)
	if err != nil {
		return false
	}
	return l.Compare(c) > 0
}

// IsDevBuild reports whether the running server was built outside the release
// pipeline (no version injected, or a version that cannot be parsed).
func IsDevBuild() bool {
	if strings.TrimSpace(ServerVersion) == "" || ServerVersion == DevVersion {
		return true
	}
	_, err := ParseVersion(ServerVersion)
	return err != nil
}

// ServerVersionLabel returns the version for display, for example "v1.2.3-RC1"
// for a release build or "dev" for a local build.
func ServerVersionLabel() string {
	if IsDevBuild() {
		return DevVersion
	}
	return "v" + strings.TrimPrefix(ServerVersion, "v")
}

func comparePrereleaseIdentifier(a, b string) int {
	aNum, bNum := isDigits(a), isDigits(b)
	switch {
	case aNum && bNum:
		an, aErr := strconv.ParseUint(a, 10, 64)
		bn, bErr := strconv.ParseUint(b, 10, 64)
		if aErr == nil && bErr == nil {
			switch {
			case an < bn:
				return -1
			case an > bn:
				return 1
			}
			return 0
		}
		// Identifiers too large for uint64: longer means larger, then lexical.
		if len(a) != len(b) {
			if len(a) < len(b) {
				return -1
			}
			return 1
		}
		return strings.Compare(a, b)
	case aNum:
		return -1
	case bNum:
		return 1
	}
	return strings.Compare(a, b)
}

func isDigits(s string) bool {
	if s == "" {
		return false
	}
	for i := 0; i < len(s); i++ {
		if s[i] < '0' || s[i] > '9' {
			return false
		}
	}
	return true
}

func isAlphanumericIdentifier(s string) bool {
	for i := 0; i < len(s); i++ {
		c := s[i]
		if (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' {
			continue
		}
		return false
	}
	return true
}
