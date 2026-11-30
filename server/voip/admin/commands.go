package admin

import (
	"errors"
	"fmt"
	"slices"
	"strings"

	"xuruvoip/server/voip/audio"
	"xuruvoip/server/voip/core"
)

// commandError is a validation failure whose text is returned to the admin as is.
type commandError string

func (e commandError) Error() string { return string(e) }

// failure maps an update error to the admin command result.
func failure(err error) (bool, string) {
	var ce commandError
	if errors.As(err, &ce) {
		return false, string(ce)
	}
	return false, "Error saving data"
}

// renameInList renames oldName to newName in list, rejecting a missing source or a name clash.
func renameInList(list []string, oldName, newName, notFound string) error {
	idx := slices.Index(list, oldName)
	if idx < 0 {
		return commandError(notFound)
	}
	for _, c := range list {
		if strings.EqualFold(c, newName) && c != oldName {
			return commandError("The new name already exists")
		}
	}
	list[idx] = newName
	return nil
}

// sendToPlayer queues msg for a connected player outside the hub lock.
func sendToPlayer(name string, msg interface{}) {
	core.ActiveHub.Mu.RLock()
	p, ok := core.ActiveHub.Players[name]
	core.ActiveHub.Mu.RUnlock()
	if ok {
		_ = p.SafeWritePosJSON(msg)
	}
}

// ExecuteAdminCommand executes administrative commands
func ExecuteAdminCommand(cmd core.AdminCommand) (bool, string) {
	switch cmd.Cmd {
	case "add_channel":
		name := strings.TrimSpace(cmd.Name)
		if name == "" {
			return false, "Empty channel name"
		}
		if core.IsIntercomChannel(name) {
			return false, "Reserved channel name"
		}
		channels, err := core.UpdateChannels(func(cur []string) ([]string, error) {
			for _, c := range cur {
				if strings.EqualFold(c, name) {
					return nil, commandError("This channel already exists")
				}
			}
			return append(cur, name), nil
		})
		if err != nil {
			return failure(err)
		}
		core.Log(fmt.Sprintf("ADMIN: Channel '%s' added", name), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgChannelsList{
			Type:     "channels_list",
			Channels: channels,
		})
		return true, ""

	case "rename_channel":
		oldName := strings.TrimSpace(cmd.Old)
		newName := strings.TrimSpace(cmd.New)
		if oldName == "" || newName == "" {
			return false, "Invalid names"
		}
		if core.IsIntercomChannel(newName) {
			return false, "Reserved channel name"
		}
		channels, err := core.UpdateChannels(func(cur []string) ([]string, error) {
			if err := renameInList(cur, oldName, newName, "Channel not found"); err != nil {
				return nil, err
			}
			return cur, nil
		})
		if err != nil {
			return failure(err)
		}

		core.Log(fmt.Sprintf("ADMIN: Rename channel '%s' -> '%s'", oldName, newName), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgChannelsList{
			Type:     "channels_list",
			Channels: channels,
		})

		// Migrate players on that channel
		core.ActiveHub.RenameChannel(oldName, newName)
		return true, ""

	case "remove_channel":
		name := strings.TrimSpace(cmd.Name)
		if name == "General" {
			return false, "Cannot delete the default channel 'General'"
		}
		channels, err := core.UpdateChannels(func(cur []string) ([]string, error) {
			idx := slices.Index(cur, name)
			if idx < 0 {
				return nil, commandError("Channel not found")
			}
			return slices.Delete(cur, idx, idx+1), nil
		})
		if err != nil {
			return failure(err)
		}

		core.Log(fmt.Sprintf("ADMIN: Channel '%s' removed", name), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgChannelsList{
			Type:     "channels_list",
			Channels: channels,
		})

		// Reset players on that channel to General
		core.ActiveHub.RemoveChannel(name)
		return true, ""

	case "add_profile":
		name := strings.TrimSpace(cmd.Name)
		if name == "" {
			return false, "Empty profile name"
		}
		profiles, err := core.UpdateProfiles(func(cur []string) ([]string, error) {
			for _, p := range cur {
				if strings.EqualFold(p, name) {
					return nil, commandError("This profile already exists")
				}
			}
			return append(cur, name), nil
		})
		if err != nil {
			return failure(err)
		}
		core.Log(fmt.Sprintf("ADMIN: Profile '%s' added", name), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgProfilesList{
			Type:     "profiles_list",
			Profiles: profiles,
		})
		return true, ""

	case "rename_profile":
		oldName := strings.TrimSpace(cmd.Old)
		newName := strings.TrimSpace(cmd.New)
		if oldName == "" || newName == "" {
			return false, "Invalid names"
		}
		profiles, err := core.UpdateProfiles(func(cur []string) ([]string, error) {
			if err := renameInList(cur, oldName, newName, "Profile not found"); err != nil {
				return nil, err
			}
			return cur, nil
		})
		if err != nil {
			return failure(err)
		}

		core.Log(fmt.Sprintf("ADMIN: Rename profile '%s' -> '%s'", oldName, newName), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgProfilesList{
			Type:     "profiles_list",
			Profiles: profiles,
		})

		// Migrate players
		core.ActiveHub.RenameProfile(oldName, newName)
		return true, ""

	case "remove_profile":
		name := strings.TrimSpace(cmd.Name)
		profiles, err := core.UpdateProfiles(func(cur []string) ([]string, error) {
			idx := slices.Index(cur, name)
			if idx < 0 {
				return nil, commandError("Profile not found")
			}
			return slices.Delete(cur, idx, idx+1), nil
		})
		if err != nil {
			return failure(err)
		}

		core.Log(fmt.Sprintf("ADMIN: Profile '%s' removed", name), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgProfilesList{
			Type:     "profiles_list",
			Profiles: profiles,
		})

		// Reset players with this profile to empty
		core.ActiveHub.ClearProfile(name)
		return true, ""

	case "assign_profile":
		player := strings.TrimSpace(cmd.User)
		profile := strings.TrimSpace(cmd.Name)

		// Check if profile exists (or is empty to clear)
		if profile != "" && !slices.Contains(core.Profiles(), profile) {
			return false, "Invalid profile"
		}

		if ok := core.ActiveHub.AssignProfile(player, profile); !ok {
			return false, "Player not found"
		}

		core.Log(fmt.Sprintf("ADMIN: Profile of '%s' -> '%s'", player, profile), core.ColorBlue)
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerProfile{
			Type:    "player_profile",
			Name:    player,
			Profile: profile,
		})
		return true, ""

	case "assign_channel":
		player := strings.TrimSpace(cmd.User)
		channel := strings.TrimSpace(cmd.Name)
		valid := ""
		if channel != "" {
			if !slices.Contains(core.Channels(), channel) {
				return false, "Invalid channel"
			}
			valid = channel
		}
		if ok := core.ActiveHub.UpdateChannel(player, valid); !ok {
			return false, "Player not found"
		}
		sendToPlayer(player, core.MsgPlayerChannel{
			Type:    "player_channel",
			Name:    player,
			Channel: valid,
		})
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerChannel{
			Type:    "player_channel",
			Name:    player,
			Channel: valid,
		})
		return true, ""

	case "assign_listening_channels":
		player := strings.TrimSpace(cmd.User)
		valSlice, ok := cmd.Value.([]interface{})
		if !ok {
			return false, "Channels array required"
		}
		var channels []string
		known := core.Channels()
		for _, item := range valSlice {
			if chStr, ok := item.(string); ok && slices.Contains(known, chStr) {
				channels = append(channels, chStr)
			}
		}
		if ok := core.ActiveHub.UpdateListeningChannels(player, channels); !ok {
			return false, "Player not found"
		}
		sendToPlayer(player, core.MsgPlayerListening{
			Type:     "player_listening",
			Name:     player,
			Channels: channels,
		})
		core.ActiveHub.BroadcastPosMessageToAll(core.MsgPlayerListening{
			Type:     "player_listening",
			Name:     player,
			Channels: channels,
		})
		return true, ""

	case "set_anonymous_mode":
		active, ok := cmd.Value.(bool)
		if !ok {
			return false, "Boolean value required"
		}
		core.ActiveHub.SetAnonymousMode(active)
		core.Log(fmt.Sprintf("ADMIN: Global anonymous mode -> %t", active), core.ColorBlue)
		return true, ""

	case "kick_player":
		player := strings.TrimSpace(cmd.Name)
		if ok := core.ActiveHub.KickPlayer(player); !ok {
			return false, "Player not found"
		}
		core.Log(fmt.Sprintf("ADMIN: Kicked '%s'", player), core.ColorOrange)
		return true, ""

	case "set_server_token":
		pwd := strings.TrimSpace(cmd.Token)
		if err := core.SetServerPassword(pwd); err != nil {
			return false, err.Error()
		}
		if pwd == "" {
			core.Log("ADMIN: Server token removed (server is now public)", core.ColorBlue)
		} else {
			core.Log("ADMIN: Server token changed", core.ColorBlue)
		}
		return true, ""

	case "set_admin_token":
		pwd := strings.TrimSpace(cmd.Token)
		if pwd == "" {
			return false, "Empty token"
		}
		if err := core.SetAdminToken(pwd); err != nil {
			return false, err.Error()
		}
		RevokeAdminSessions("admin")
		core.Log("ADMIN: Admin token changed", core.ColorBlue)
		return true, ""

	case "ban_player":
		player := strings.TrimSpace(cmd.Name)
		ban, ok := cmd.Value.(bool)
		if !ok {
			return false, "Ban value required"
		}
		if err := core.DBBanPlayer(player, ban); err != nil {
			return false, err.Error()
		}
		status := "unbanned"
		if ban {
			status = "banned"
			var lastIP, hwid string
			_ = core.DB.QueryRow("SELECT last_ip, hwid FROM users WHERE LOWER(username) = LOWER(?)", player).Scan(&lastIP, &hwid)
			core.ActiveHub.KickPlayer(player)
			if lastIP != "" {
				core.ActiveHub.KickIP(lastIP)
			}
			if hwid != "" {
				core.ActiveHub.KickHwid(hwid)
			}
		}
		core.Log(fmt.Sprintf("ADMIN: Player '%s' was %s", player, status), core.ColorOrange)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "accounts"})
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "bans"})
		return true, ""

	case "delete_player":
		player := strings.TrimSpace(cmd.Name)
		if err := core.DBDeletePlayerAccount(player); err != nil {
			return false, err.Error()
		}
		core.ActiveHub.KickPlayer(player)
		core.Log(fmt.Sprintf("ADMIN: Player account '%s' deleted", player), core.ColorOrange)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "accounts"})
		return true, ""

	case "reset_player_password":
		player := strings.TrimSpace(cmd.Name)
		pwd := strings.TrimSpace(cmd.New)
		if pwd == "" {
			return false, "Empty password"
		}
		if err := core.DBResetPlayerPassword(player, pwd); err != nil {
			return false, err.Error()
		}
		core.Log(fmt.Sprintf("ADMIN: Password of '%s' reset", player), core.ColorBlue)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "accounts"})
		return true, ""

	case "create_admin":
		username := strings.TrimSpace(cmd.Name)
		pwd := strings.TrimSpace(cmd.New)
		if username == "" || pwd == "" {
			return false, "Empty credentials"
		}
		if err := core.DBCreateAdmin(username, pwd); err != nil {
			return false, err.Error()
		}
		core.Log(fmt.Sprintf("ADMIN: New admin created: '%s'", username), core.ColorBlue)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "admins"})
		return true, ""

	case "delete_admin":
		username := strings.TrimSpace(cmd.Name)
		if err := core.DBDeleteAdmin(username); err != nil {
			return false, err.Error()
		}
		RevokeAdminSessions(username)
		core.Log(fmt.Sprintf("ADMIN: Admin deleted: '%s'", username), core.ColorOrange)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "admins"})
		return true, ""

	case "change_admin_password":
		username := strings.TrimSpace(cmd.Name)
		pwd := strings.TrimSpace(cmd.New)
		if username == "" || pwd == "" {
			return false, "Empty credentials"
		}
		if err := core.DBChangeAdminPassword(username, pwd); err != nil {
			return false, err.Error()
		}
		RevokeAdminSessions(username)
		core.Log(fmt.Sprintf("ADMIN: Password of admin '%s' changed", username), core.ColorBlue)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "admins"})
		return true, ""

	case "add_banned_ip":
		ip := strings.TrimSpace(cmd.Name)
		reason := strings.TrimSpace(cmd.New)
		if ip == "" {
			return false, "IP required"
		}
		if err := core.DBAddBannedIP(ip, reason); err != nil {
			return false, err.Error()
		}
		core.ActiveHub.KickIP(ip)
		core.Log(fmt.Sprintf("ADMIN: IP banned: '%s'", ip), core.ColorOrange)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "bans"})
		return true, ""

	case "remove_banned_ip":
		ip := strings.TrimSpace(cmd.Name)
		if err := core.DBRemoveBannedIP(ip); err != nil {
			return false, err.Error()
		}
		core.Log(fmt.Sprintf("ADMIN: IP unbanned: '%s'", ip), core.ColorBlue)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "bans"})
		return true, ""

	case "add_banned_hwid":
		hwid := strings.TrimSpace(cmd.Name)
		reason := strings.TrimSpace(cmd.New)
		if hwid == "" {
			return false, "HWID required"
		}
		if err := core.DBAddBannedHwid(hwid, reason); err != nil {
			return false, err.Error()
		}
		core.ActiveHub.KickHwid(hwid)
		core.Log(fmt.Sprintf("ADMIN: HWID banned: '%s'", hwid), core.ColorOrange)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "bans"})
		return true, ""

	case "remove_banned_hwid":
		hwid := strings.TrimSpace(cmd.Name)
		if err := core.DBRemoveBannedHwid(hwid); err != nil {
			return false, err.Error()
		}
		core.Log(fmt.Sprintf("ADMIN: HWID unbanned: '%s'", hwid), core.ColorBlue)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "bans"})
		return true, ""

	case "set_aar_recording_target":
		target := strings.TrimSpace(cmd.Name)
		if target == "" {
			return false, "Empty target name"
		}
		active, ok := cmd.Value.(bool)
		if !ok {
			return false, "Boolean value required"
		}
		audio.SetAarRecordingTarget(target, active)
		core.Log(fmt.Sprintf("ADMIN: AAR Recording Target '%s' active -> %t", target, active), core.ColorBlue)
		core.ActiveHub.BroadcastToAdmins(core.MsgAdminRefresh{Type: "admin_refresh", Tab: "aar"})
		return true, ""

	case "get_players_list", "get_admins_list", "get_banned_ips_list", "get_banned_hwids_list", "get_aar_recording_status":
		return true, ""
	}

	return false, "Unknown command"
}

// ExecuteAdminQuery executes administrative queries
func ExecuteAdminQuery(cmd core.AdminCommand) interface{} {
	switch cmd.Cmd {
	case "get_players_list":
		list, err := core.DBGetPlayersList()
		if err != nil {
			return nil
		}
		return list
	case "get_admins_list":
		list, err := core.DBGetAdminsList()
		if err != nil {
			return nil
		}
		return list
	case "get_banned_ips_list":
		list, err := core.DBGetBannedIPsList()
		if err != nil {
			return nil
		}
		return list
	case "get_banned_hwids_list":
		list, err := core.DBGetBannedHwidsList()
		if err != nil {
			return nil
		}
		return list
	case "get_aar_recording_status":
		return audio.GetAarRecordingStatus()
	}
	return nil
}
