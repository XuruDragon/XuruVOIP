using Xunit;
using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using XuruVoipClient.Services;
using XuruVoipClient.ViewModels;
using XuruVoipClient.Models;

namespace XuruVoipClient.Tests;

[Collection(NetworkTestCollection.Name)]
public class CompanionAppTests
{
    public CompanionAppTests()
    {
        UiTests.InitializeWpfApplication();
    }

    [Fact]
    public void TestConfigServiceDirectly()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
        string originalPath = ConfigService.ConfigPath;
        ConfigService.ConfigPath = tempFile;

        var appConfig = new AppConfig
        {
            EnableCompanionApp = true,
            Username = "TestPlayer"
        };

        File.WriteAllText(tempFile, JsonSerializer.Serialize(appConfig));

        try
        {
            var configService = new ConfigService();
            configService.Load();
            Assert.Equal("TestPlayer", configService.Config.Username);
        }
        finally
        {
            ConfigService.ConfigPath = originalPath;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [StaFact]
    public async Task CompanionAppService_ShouldServeStatusAndExecuteActions()
    {
        // GIVEN
        var portListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        portListener.Start();
        int port = ((System.Net.IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();

        string tempFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
        string originalPath = ConfigService.ConfigPath;
        ConfigService.ConfigPath = tempFile;

        string json = $"{{\"EnableCompanionApp\": true, \"Username\": \"TestPlayer\", \"CompanionAppPort\": {port}}}";
        File.WriteAllText(tempFile, json);

        try
        {
            await using var vm = TestComposition.CreateViewModel();
            vm.DisableDispatcherRouting = true;
            Assert.Equal("TestPlayer", vm.Config.Config.Username);

            // Since CompanionAppService is started in vm constructor (because EnableCompanionApp is true by default),
            // we can just make HTTP requests to the listening server immediately!
            using var client = new HttpClient();

            // 0. The API requires the client header (spec 4.1); requests without it are rejected
            var unauthorized = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            Assert.False(unauthorized.Headers.Contains("Access-Control-Allow-Origin"));

            // The dashboard page stays reachable without the header
            // (headers only: the page body is not needed here)
            using (var page = await client.GetAsync($"http://127.0.0.1:{port}/", HttpCompletionOption.ResponseHeadersRead))
            {
                Assert.True(page.IsSuccessStatusCode);
            }

            client.DefaultRequestHeaders.Add("X-XuruVoip-Client", "test");

            // 1. Test GET /api/status
            var statusResponse = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponse.IsSuccessStatusCode);

            string statusJson = await statusResponse.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(statusJson);
            var root = doc.RootElement;
            Assert.Equal("TestPlayer", root.GetProperty("username").GetString());
            Assert.False(root.GetProperty("micProximityMuted").GetBoolean());
            Assert.Equal("RSI", root.GetProperty("hudTheme").GetString());
            Assert.Equal("TopLeft", root.GetProperty("overlayPosition").GetString());
            Assert.True(root.GetProperty("hudShowRadar").GetBoolean());
            Assert.True(root.GetProperty("hudShowActiveSpeakers").GetBoolean());
            Assert.True(root.GetProperty("hudShowChannel").GetBoolean());
            Assert.Equal("Military", root.GetProperty("pttChimeType").GetString());
            
            // Map telemetry should be null/disabled by default
            Assert.False(root.GetProperty("enableCompanionMap").GetBoolean());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("localPos").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("heading").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("remotePositions").ValueKind);

            // Toggle EnableCompanionMap to true and verify
            vm.Config.Config.EnableCompanionMap = true;
            var statusResponseMap = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponseMap.IsSuccessStatusCode);
            string statusJsonMap = await statusResponseMap.Content.ReadAsStringAsync();
            using var docMap = JsonDocument.Parse(statusJsonMap);
            var rootMap = docMap.RootElement;

            Assert.True(rootMap.GetProperty("enableCompanionMap").GetBoolean());
            Assert.Equal(JsonValueKind.Object, rootMap.GetProperty("heading").ValueKind);
            Assert.Equal(0, rootMap.GetProperty("heading").GetProperty("x").GetDouble());
            Assert.Equal(1, rootMap.GetProperty("heading").GetProperty("y").GetDouble());
            Assert.Equal(JsonValueKind.Object, rootMap.GetProperty("remotePositions").ValueKind);

            // 2. Test POST /api/action - Toggle proximity mute
            var actionPayload = new { action = "toggle_proximity_mute" };
            var content = new StringContent(JsonSerializer.Serialize(actionPayload), Encoding.UTF8, "application/json");

            var actionResponse = await client.PostAsync($"http://127.0.0.1:{port}/api/action", content);
            Assert.True(actionResponse.IsSuccessStatusCode);

            // Wait a brief moment for dispatcher to update
            await Task.Delay(150);

            // Verify proximity mute was toggled on ViewModel
            Assert.True(vm.MicProximityMuted);

            // 3. Test GET /api/status shows the updated state
            var statusResponse2 = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponse2.IsSuccessStatusCode);
            string statusJson2 = await statusResponse2.Content.ReadAsStringAsync();
            using var doc2 = JsonDocument.Parse(statusJson2);
            Assert.True(doc2.RootElement.GetProperty("micProximityMuted").GetBoolean());

            // 4. Test POST HUD customization actions
            var themePayload = new { action = "set_hud_theme", theme = "Anvil" };
            var themeContent = new StringContent(JsonSerializer.Serialize(themePayload), Encoding.UTF8, "application/json");
            var themeRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", themeContent);
            Assert.True(themeRes.IsSuccessStatusCode);

            var posPayload = new { action = "set_hud_position", position = "BottomRight" };
            var posContent = new StringContent(JsonSerializer.Serialize(posPayload), Encoding.UTF8, "application/json");
            var posRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", posContent);
            Assert.True(posRes.IsSuccessStatusCode);

            var radarPayload = new { action = "toggle_hud_radar" };
            var radarContent = new StringContent(JsonSerializer.Serialize(radarPayload), Encoding.UTF8, "application/json");
            var radarRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", radarContent);
            Assert.True(radarRes.IsSuccessStatusCode);

            var spkPayload = new { action = "toggle_hud_speakers" };
            var spkContent = new StringContent(JsonSerializer.Serialize(spkPayload), Encoding.UTF8, "application/json");
            var spkRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", spkContent);
            Assert.True(spkRes.IsSuccessStatusCode);

            var chanPayload = new { action = "toggle_hud_channel" };
            var chanContent = new StringContent(JsonSerializer.Serialize(chanPayload), Encoding.UTF8, "application/json");
            var chanRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", chanContent);
            Assert.True(chanRes.IsSuccessStatusCode);

            var chimePayload = new { action = "set_chime_type", type = "Industrial" };
            var chimeContent = new StringContent(JsonSerializer.Serialize(chimePayload), Encoding.UTF8, "application/json");
            var chimeRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", chimeContent);
            Assert.True(chimeRes.IsSuccessStatusCode);

            // Wait a brief moment for dispatcher to update

            // Verify they are updated on ViewModel config
            Assert.Equal("Anvil", vm.Config.Config.HudTheme);
            Assert.Equal("BottomRight", vm.Config.Config.OverlayPosition);
            Assert.False(vm.Config.Config.HudShowRadar);
            Assert.False(vm.Config.Config.HudShowActiveSpeakers);
            Assert.False(vm.Config.Config.HudShowChannel);
            Assert.Equal("Industrial", vm.Config.Config.PttChimeType);

            // 5. Verify status GET reflects the modified settings
            var statusResponse3 = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponse3.IsSuccessStatusCode);
            string statusJson3 = await statusResponse3.Content.ReadAsStringAsync();
            using var doc3 = JsonDocument.Parse(statusJson3);
            var root3 = doc3.RootElement;
            Assert.Equal("Anvil", root3.GetProperty("hudTheme").GetString());
            Assert.Equal("BottomRight", root3.GetProperty("overlayPosition").GetString());
            Assert.False(root3.GetProperty("hudShowRadar").GetBoolean());
            Assert.False(root3.GetProperty("hudShowActiveSpeakers").GetBoolean());
            Assert.False(root3.GetProperty("hudShowChannel").GetBoolean());
            Assert.Equal("Industrial", root3.GetProperty("pttChimeType").GetString());

            // 6. Test POST toggle_voice_commands
            bool initialVoiceCommands = vm.Config.Config.EnableVoiceCommands;
            var voiceCmdPayload = new { action = "toggle_voice_commands" };
            var voiceCmdContent = new StringContent(JsonSerializer.Serialize(voiceCmdPayload), Encoding.UTF8, "application/json");
            var voiceCmdRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", voiceCmdContent);
            Assert.True(voiceCmdRes.IsSuccessStatusCode);

            // 7. Test POST cycle_hud_theme
            var cycleThemePayload = new { action = "cycle_hud_theme" };
            var cycleThemeContent = new StringContent(JsonSerializer.Serialize(cycleThemePayload), Encoding.UTF8, "application/json");
            var cycleThemeRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", cycleThemeContent);
            Assert.True(cycleThemeRes.IsSuccessStatusCode);

            // 7b. cycle_radio is a known action (used by the Stream Deck plugin)
            var cycleRadioContent = new StringContent(JsonSerializer.Serialize(new { action = "cycle_radio" }), Encoding.UTF8, "application/json");
            var cycleRadioRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", cycleRadioContent);
            Assert.True(cycleRadioRes.IsSuccessStatusCode);

            // 7c. Unknown actions are rejected instead of silently returning 200
            var unknownContent = new StringContent(JsonSerializer.Serialize(new { action = "does_not_exist" }), Encoding.UTF8, "application/json");
            var unknownRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", unknownContent);
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, unknownRes.StatusCode);

            // 7d. Invalid JSON is rejected
            var invalidJsonRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action",
                new StringContent("{not json", Encoding.UTF8, "application/json"));
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidJsonRes.StatusCode);

            // Wait a brief moment for dispatcher to update
            await Task.Delay(150);

            // Verify they are updated on ViewModel config
            Assert.Equal("Drake", vm.Config.Config.HudTheme);
            Assert.Equal(!initialVoiceCommands, vm.Config.Config.EnableVoiceCommands);

            // 8. Verify status GET reflects the modified settings
            var statusResponse4 = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponse4.IsSuccessStatusCode);
            string statusJson4 = await statusResponse4.Content.ReadAsStringAsync();
            using var doc4 = JsonDocument.Parse(statusJson4);
            var root4 = doc4.RootElement;
            Assert.Equal("Drake", root4.GetProperty("hudTheme").GetString());
            Assert.Equal(!initialVoiceCommands, root4.GetProperty("voiceCommandsEnabled").GetBoolean());

            // 9. Test POST set_volume
            var statusResponseVol = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponseVol.IsSuccessStatusCode);
            string statusJsonVol = await statusResponseVol.Content.ReadAsStringAsync();
            using (var docVol = JsonDocument.Parse(statusJsonVol))
            {
                Assert.Equal(100.0, docVol.RootElement.GetProperty("proximityVolume").GetDouble());
            }

            var volPayload = new { action = "set_volume", channel = "proximity", volume = 75.0 };
            var volContent = new StringContent(JsonSerializer.Serialize(volPayload), Encoding.UTF8, "application/json");
            var volRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", volContent);
            Assert.True(volRes.IsSuccessStatusCode);

            await Task.Delay(150);

            Assert.Equal(75.0, vm.Config.Config.ProximityVolume);

            // 9b. Numeric parameters are clamped to their valid range
            var loudContent = new StringContent(JsonSerializer.Serialize(new { action = "set_volume", channel = "radio", volume = 250.0 }), Encoding.UTF8, "application/json");
            Assert.True((await client.PostAsync($"http://127.0.0.1:{port}/api/action", loudContent)).IsSuccessStatusCode);
            Assert.Equal(100.0, vm.Config.Config.RadioVolume);

            var gateContent = new StringContent(JsonSerializer.Serialize(new { action = "set_noise_gate_threshold", threshold = -500.0 }), Encoding.UTF8, "application/json");
            Assert.True((await client.PostAsync($"http://127.0.0.1:{port}/api/action", gateContent)).IsSuccessStatusCode);
            Assert.Equal(-60.0, vm.Config.Config.NoiseGateThreshold);

            var exertionContent = new StringContent(JsonSerializer.Serialize(new { action = "set_exertion", gforce = 5.0, exertion = -2.0 }), Encoding.UTF8, "application/json");
            Assert.True((await client.PostAsync($"http://127.0.0.1:{port}/api/action", exertionContent)).IsSuccessStatusCode);
            Assert.Equal(1.0, vm.GForce);
            Assert.Equal(0.0, vm.Exertion);

            // Non-numeric and non-finite values are rejected
            var badVolContent = new StringContent("{\"action\":\"set_volume\",\"channel\":\"radio\",\"volume\":\"loud\"}", Encoding.UTF8, "application/json");
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await client.PostAsync($"http://127.0.0.1:{port}/api/action", badVolContent)).StatusCode);
            var hugeVolContent = new StringContent("{\"action\":\"set_volume\",\"channel\":\"radio\",\"volume\":1e400}", Encoding.UTF8, "application/json");
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await client.PostAsync($"http://127.0.0.1:{port}/api/action", hugeVolContent)).StatusCode);
            Assert.Equal(100.0, vm.Config.Config.RadioVolume);

            var statusResponseVol2 = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponseVol2.IsSuccessStatusCode);
            string statusJsonVol2 = await statusResponseVol2.Content.ReadAsStringAsync();
            using (var docVol2 = JsonDocument.Parse(statusJsonVol2))
            {
                Assert.Equal(75.0, docVol2.RootElement.GetProperty("proximityVolume").GetDouble());
            }

            // 10. Test new status fields (defaults)
            var statusResponseNew = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponseNew.IsSuccessStatusCode);
            string statusJsonNew = await statusResponseNew.Content.ReadAsStringAsync();
            using (var docNew = JsonDocument.Parse(statusJsonNew))
            {
                var rootNew = docNew.RootElement;
                Assert.False(rootNew.GetProperty("whisperModeActive").GetBoolean());
                Assert.False(rootNew.GetProperty("enableMicLoopback").GetBoolean());
                Assert.False(rootNew.GetProperty("isMicClipping").GetBoolean());
            }

            // 11. Test POST toggle_whisper
            var whisperPayload = new { action = "toggle_whisper" };
            var whisperContent = new StringContent(JsonSerializer.Serialize(whisperPayload), Encoding.UTF8, "application/json");
            var whisperRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", whisperContent);
            Assert.True(whisperRes.IsSuccessStatusCode);

            // 12. Test POST toggle_loopback
            var loopbackPayload = new { action = "toggle_loopback" };
            var loopbackContent = new StringContent(JsonSerializer.Serialize(loopbackPayload), Encoding.UTF8, "application/json");
            var loopbackRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", loopbackContent);
            Assert.True(loopbackRes.IsSuccessStatusCode);

            // 13. Test POST capture_screenshot
            var screenshotPayload = new { action = "capture_screenshot" };
            var screenshotContent = new StringContent(JsonSerializer.Serialize(screenshotPayload), Encoding.UTF8, "application/json");
            var screenshotRes = await client.PostAsync($"http://127.0.0.1:{port}/api/action", screenshotContent);
            Assert.True(screenshotRes.IsSuccessStatusCode);

            await Task.Delay(150);

            // Verify VM updates
            Assert.True(vm.WhisperModeActive);
            Assert.True(vm.Config.Config.EnableMicLoopback);

            // Verify status GET reflects the modified settings
            var statusResponseNew2 = await client.GetAsync($"http://127.0.0.1:{port}/api/status");
            Assert.True(statusResponseNew2.IsSuccessStatusCode);
            string statusJsonNew2 = await statusResponseNew2.Content.ReadAsStringAsync();
            using (var docNew2 = JsonDocument.Parse(statusJsonNew2))
            {
                var rootNew2 = docNew2.RootElement;
                Assert.True(rootNew2.GetProperty("whisperModeActive").GetBoolean());
                Assert.True(rootNew2.GetProperty("enableMicLoopback").GetBoolean());
            }
        }
        finally
        {
            // CLEANUP
            ConfigService.ConfigPath = originalPath;
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void TestGetLocalIPAddress()
    {
        string ip = CompanionAppService.GetLocalIPAddress();
        Assert.NotNull(ip);
        Assert.NotEmpty(ip);
        
        if (ip != "127.0.0.1")
        {
            var parts = ip.Split('.');
            Assert.Equal(4, parts.Length);
            foreach (var part in parts)
            {
                Assert.True(int.TryParse(part, out int val));
                Assert.True(val >= 0 && val <= 255);
            }
        }
    }
}
