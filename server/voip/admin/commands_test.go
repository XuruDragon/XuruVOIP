package admin

import (
	"fmt"
	"os"
	"slices"
	"sync"
	"sync/atomic"
	"testing"

	"xuruvoip/server/voip/core"
)

func setupAdminConfig(t *testing.T) {
	t.Helper()
	tempDir, err := os.MkdirTemp("", "xuruvoip-admin-test-*")
	if err != nil {
		t.Fatalf("Failed to create temp dir: %v", err)
	}
	t.Cleanup(func() { _ = os.RemoveAll(tempDir) })
	t.Setenv("XURUVOIP_DATA_DIR", tempDir)
	t.Setenv("XURUVOIP_SERVER_PASSWORD", "admin-test-server-password-12345")
	t.Setenv("XURUVOIP_ADMIN_SERVER_PASSWORD", "admin-test-admin-password-12345")
	if err := core.LoadOrCreateConfig(); err != nil {
		t.Fatalf("LoadOrCreateConfig failed: %v", err)
	}
	core.InitSecurityManagers()
	t.Cleanup(core.CloseLogger)
}

func TestConfigSnapshotConsistentWhileAdminCommandsMutate(t *testing.T) {
	setupAdminConfig(t)
	baseProfiles := len(core.Profiles())

	var stop atomic.Bool
	var readers sync.WaitGroup
	errs := make(chan string, 8)
	for r := 0; r < 4; r++ {
		readers.Add(1)
		go func() {
			defer readers.Done()
			for !stop.Load() {
				channels := core.Channels()
				copied := slices.Clone(channels)
				if !slices.Contains(channels, "General") {
					errs <- fmt.Sprintf("General missing from %v", channels)
					return
				}
				sorted := slices.Clone(channels)
				slices.Sort(sorted)
				if len(slices.Compact(sorted)) != len(channels) {
					errs <- fmt.Sprintf("duplicate channel in %v", channels)
					return
				}
				_ = core.Profiles()
				if !slices.Equal(channels, copied) {
					errs <- "published channel list was modified"
					return
				}
			}
		}()
	}

	var writers sync.WaitGroup
	for w := 0; w < 4; w++ {
		writers.Add(1)
		go func(w int) {
			defer writers.Done()
			for i := 0; i < 10; i++ {
				name := fmt.Sprintf("Ch_%d_%d", w, i)
				if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "add_channel", Name: name}); !ok {
					errs <- "add_channel failed: " + reason
					return
				}
				if i%2 == 0 {
					renamed := name + "_r"
					if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "rename_channel", Old: name, New: renamed}); !ok {
						errs <- "rename_channel failed: " + reason
						return
					}
					name = renamed
				}
				if i%3 == 0 {
					if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "remove_channel", Name: name}); !ok {
						errs <- "remove_channel failed: " + reason
						return
					}
				}
				_, _ = ExecuteAdminCommand(core.AdminCommand{Cmd: "add_profile", Name: fmt.Sprintf("Pr_%d_%d", w, i)})
			}
		}(w)
	}
	writers.Wait()
	stop.Store(true)
	readers.Wait()

	select {
	case e := <-errs:
		t.Fatal(e)
	default:
	}

	// Every update was applied exactly once and the database matches the published list.
	channels := core.Channels()
	if len(channels) != 1+4*6 {
		t.Fatalf("Expected %d channels, got %d: %v", 1+4*6, len(channels), channels)
	}
	stored, err := core.DBGetChannels()
	if err != nil {
		t.Fatalf("DBGetChannels failed: %v", err)
	}
	want := slices.Clone(channels)
	slices.Sort(want)
	slices.Sort(stored)
	if !slices.Equal(want, stored) {
		t.Fatalf("Database channels %v differ from published %v", stored, want)
	}
	if n := len(core.Profiles()); n != baseProfiles+4*10 {
		t.Fatalf("Expected %d profiles, got %d", baseProfiles+4*10, n)
	}

	if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "add_channel", Name: "general"}); ok || reason != "This channel already exists" {
		t.Fatalf("Expected duplicate rejection, got %v %q", ok, reason)
	}
	if ok, reason := ExecuteAdminCommand(core.AdminCommand{Cmd: "remove_channel", Name: "Nope"}); ok || reason != "Channel not found" {
		t.Fatalf("Expected not found, got %v %q", ok, reason)
	}
}
