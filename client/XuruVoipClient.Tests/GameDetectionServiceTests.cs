using System;
using System.Reflection;
using Xunit;
using XuruVoipClient.Models;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class GameDetectionServiceTests
{
    private readonly MethodInfo _processLogLineMethod;

    public GameDetectionServiceTests()
    {
        _processLogLineMethod = typeof(GameDetectionService).GetMethod(
            "ProcessLogLine",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("ProcessLogLine method not found");
    }

    [Fact]
    public void ProcessLogLine_WithMetersCoordinates_ShouldParseCorrectly()
    {
        // GIVEN
        var service = new GameDetectionService();
        PlayerPosition? parsedPos = null;
        service.PositionReceived += pos => parsedPos = pos;

        // WHEN
        string logLine = "Zone: Stanton (Stanton) Pos: 1000.5m -2000.25m 50.0m";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.NotNull(parsedPos);
        Assert.Equal("stanton_(stanton)", parsedPos.Zone);
        Assert.Equal(1000.5, parsedPos.X);
        Assert.Equal(-2000.25, parsedPos.Y);
        Assert.Equal(50.0, parsedPos.Z);
    }

    [Fact]
    public void ProcessLogLine_WithKmCoordinates_ShouldConvertToMeters()
    {
        // GIVEN
        var service = new GameDetectionService();
        PlayerPosition? parsedPos = null;
        service.PositionReceived += pos => parsedPos = pos;

        // WHEN
        string logLine = "Zone: MicroTech Pos: 1.5km -2.0km 0.0km";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.NotNull(parsedPos);
        Assert.Equal("microtech", parsedPos.Zone);
        Assert.Equal(1500.0, parsedPos.X);
        Assert.Equal(-2000.0, parsedPos.Y);
        Assert.Equal(0.0, parsedPos.Z);
    }

    [Fact]
    public void ProcessLogLine_WithInvalidCoordinates_ShouldNotTriggerEvent()
    {
        // GIVEN
        var service = new GameDetectionService();
        PlayerPosition? parsedPos = null;
        service.PositionReceived += pos => parsedPos = pos;

        // WHEN
        string logLine = "Zone: MicroTech Pos: invalid coordinates";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.Null(parsedPos);
    }

    [Fact]
    public void ProcessLogLine_HelmetEquipped_ShouldTriggerStateChangedTrue()
    {
        // GIVEN
        var service = new GameDetectionService();
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        // WHEN: Helmet attached to Armor_Helmet port
        string logLine = "<AttachmentReceived> Player[xurud] Attachment[FP_Helmet_Default] Status[Equipped] Port[Armor_Helmet]";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.True(helmetOn);
    }

    [Fact]
    public void ProcessLogLine_HelmetUnequipped_ShouldTriggerStateChangedFalse()
    {
        // GIVEN
        var service = new GameDetectionService();
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        // WHEN: Helmet attached to another port or removed
        string logLine = "<AttachmentReceived> Player[xurud] Attachment[FP_Helmet_Default] Status[Unequipped] Port[None]";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN
        Assert.False(helmetOn);
    }

    [Fact]
    public void ProcessLogLine_VisorEquipped_ShouldBeIgnored()
    {
        // GIVEN
        var service = new GameDetectionService();
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        // WHEN: Visor attached (not the main helmet)
        string logLine = "<AttachmentReceived> Player[xurud] Attachment[FP_Visor_Helmet] Status[Equipped] Port[Visor]";
        _processLogLineMethod.Invoke(service, new object[] { logLine });

        // THEN: Event should not be raised since visor is excluded
        Assert.Null(helmetOn);
    }

    // Lines hand-copied from a Star Citizen 4.10.3 Game.log
    private const string LocalNicknameLine =
        "<2026-12-01T13:39:18.586Z> [Notice] <Expect Incoming Connection> session=dc1efbafe8f66050cec034a00b168336 node_id=00000000-0000-0000-0000-000000045a95 nickname=\"XuruDragon\" playerGEID=204772142901 [Team_Network][Network][Gateway]";

    private const string LoginHandleLine =
        "<2026-12-01T13:39:16.342Z> [Notice] <Legacy login response> [CIG-net] User Login Success - Handle[XuruDragon] - Time[251107033] [Team_GameServices][Login]";

    private const string HelmetOnLine =
        "<2026-12-01T13:41:22.308Z> [Notice] <AttachmentReceived> Player[XuruDragon] Attachment[rsi_odyssey_undersuit_helmet_01_01_01_962678114376, rsi_odyssey_undersuit_helmet_01_01_01, 962678114376] Status[persistent] Port[Armor_Helmet] Elapsed[151.076523] [Team_CoreGameplayFeatures][Inventory]";

    private const string HelmetOffLine =
        "<2026-12-01T13:42:21.145Z> [Notice] <AttachmentReceived> Player[XuruDragon] Attachment[rsi_odyssey_undersuit_helmet_01_01_01_962678114376, rsi_odyssey_undersuit_helmet_01_01_01, 962678114376] Status[persistent] Port[helmethook_attach] Elapsed[58.835888] [Team_CoreGameplayFeatures][Inventory]";

    [Fact]
    public void ProcessLogLine_Real410HelmetLines_ShouldTriggerOnThenOff()
    {
        var service = new GameDetectionService();
        _processLogLineMethod.Invoke(service, new object[] { LocalNicknameLine });
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        _processLogLineMethod.Invoke(service, new object[] { HelmetOnLine });
        Assert.True(helmetOn);

        _processLogLineMethod.Invoke(service, new object[] { HelmetOffLine });
        Assert.False(helmetOn);
    }

    [Theory]
    [InlineData(LocalNicknameLine)]
    [InlineData(LoginHandleLine)]
    public void ProcessLogLine_HelmetOfAnotherPlayer_ShouldBeIgnoredOnceTheLocalNicknameIsKnown(string nicknameLine)
    {
        var service = new GameDetectionService();
        _processLogLineMethod.Invoke(service, new object[] { nicknameLine });
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        _processLogLineMethod.Invoke(service, new object[] { HelmetOnLine.Replace("Player[XuruDragon]", "Player[SomeoneElse]") });

        Assert.Null(helmetOn);
    }

    [Fact]
    public void ProcessLogLine_HelmetLine_ShouldBeAcceptedWhileTheLocalNicknameIsUnknown()
    {
        var service = new GameDetectionService();
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        _processLogLineMethod.Invoke(service, new object[] { HelmetOnLine.Replace("Player[XuruDragon]", "Player[SomeoneElse]") });

        Assert.True(helmetOn);
    }

    [Fact]
    public void ProcessLogLine_LocalNicknameMatch_ShouldIgnoreCase()
    {
        var service = new GameDetectionService();
        _processLogLineMethod.Invoke(service, new object[] { LocalNicknameLine });
        bool? helmetOn = null;
        service.HelmetStateChanged += state => helmetOn = state;

        _processLogLineMethod.Invoke(service, new object[] { HelmetOnLine.Replace("Player[XuruDragon]", "Player[xurudragon]") });

        Assert.True(helmetOn);
    }

    [Theory]
    [InlineData("G-Force: 7.5g warning")]
    [InlineData("Player g-force blackout")]
    [InlineData("Stamina: 10%")]
    [InlineData("Player exhausted, stamina depleted")]
    [InlineData("[Chat] [Global] SomePlayer: hello there")]
    [InlineData("Chat: SomePlayer: o7")]
    public void ProcessLogLine_FormerGForceStaminaAndChatLines_ShouldRaiseNothing(string line)
    {
        // These sources are no longer in Game.log since Star Citizen 4.10 and their parsing was removed
        var service = new GameDetectionService();
        int events = 0;
        service.HelmetStateChanged += _ => events++;
        service.PositionReceived += _ => events++;
        service.IntercomStateChanged += _ => events++;
        service.GameLogSessionChanged += _ => events++;

        _processLogLineMethod.Invoke(service, new object[] { line });

        Assert.Equal(0, events);
        Assert.Null(typeof(GameDetectionService).GetEvent("GForceReceived"));
        Assert.Null(typeof(GameDetectionService).GetEvent("ExertionReceived"));
        Assert.Null(typeof(GameDetectionService).GetEvent("ChatReceived"));
    }
}
