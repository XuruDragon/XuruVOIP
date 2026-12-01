package core

import (
	"encoding/json"
	"fmt"
	"net/http"
	"time"
)

// ServerVersion is injected at release build time with
// -ldflags "-X xuruvoip/server/voip/core.ServerVersion=<semver>" (for example
// "1.2.3" or "1.2.3-RC1"). Local builds keep DevVersion.
var ServerVersion = DevVersion

// CheckForUpdates fetches the latest release from GitHub and logs a message if a newer version exists
func CheckForUpdates() {
	if IsDevBuild() {
		Log("[UPDATE] Development build: update check skipped", ColorMuted)
		return
	}

	client := &http.Client{
		Timeout: 5 * time.Second,
	}

	req, err := http.NewRequest("GET", "https://api.github.com/repos/XuruDragon/XuruVOIP/releases/latest", nil)
	if err != nil {
		return
	}
	req.Header.Set("User-Agent", "XuruVoipServer")

	resp, err := client.Do(req)
	if err != nil {
		return
	}
	defer func() { _ = resp.Body.Close() }()

	if resp.StatusCode != http.StatusOK {
		return
	}

	var result struct {
		TagName string `json:"tag_name"`
	}
	if err := json.NewDecoder(resp.Body).Decode(&result); err != nil {
		return
	}

	latestTag := result.TagName
	if IsNewerVersion(latestTag, ServerVersion) {
		fmt.Println()
		Log(fmt.Sprintf("[UPDATE] A new server release is available: %s (Current: %s)", latestTag, ServerVersionLabel()), ColorYellow)
		Log("         Please download the latest version from: https://github.com/XuruDragon/XuruVOIP/releases", ColorYellow)
		fmt.Println()
	}
}
