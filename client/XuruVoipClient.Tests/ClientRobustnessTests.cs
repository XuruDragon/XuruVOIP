using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Xunit;
using XuruVoipClient.Services;

namespace XuruVoipClient.Tests;

public class LogLineAssemblerTests
{
    [Fact]
    public void Append_ShouldKeepIncompleteLineUntilNewlineArrives()
    {
        var assembler = new LogLineAssembler();

        // The game is still writing the line: nothing must be emitted yet.
        Assert.Empty(assembler.Append("Zone: Stanton Pos: 1.5k"));
        Assert.True(assembler.PendingLength > 0);

        var lines = assembler.Append("m 2.0km 3.0km\n");

        Assert.Equal(new[] { "Zone: Stanton Pos: 1.5km 2.0km 3.0km" }, lines);
        Assert.Equal(0, assembler.PendingLength);
    }

    [Fact]
    public void Append_ShouldSplitMultipleLinesAndStripCarriageReturns()
    {
        var assembler = new LogLineAssembler();

        var lines = assembler.Append("first\r\nsecond\n\nthird\r");

        Assert.Equal(new[] { "first", "second", "" }, lines);
        Assert.Equal(new[] { "third" }, assembler.Append("\n"));
    }

    [Fact]
    public void Append_ShouldHandleCrLfSplitAcrossChunks()
    {
        var assembler = new LogLineAssembler();

        Assert.Empty(assembler.Append("line\r"));
        Assert.Equal(new[] { "line" }, assembler.Append("\nnext"));
        Assert.Equal(4, assembler.PendingLength);
    }

    [Fact]
    public void Reset_ShouldDropPartialLine()
    {
        var assembler = new LogLineAssembler();
        assembler.Append("partial");

        assembler.Reset();

        Assert.Equal(new[] { "fresh" }, assembler.Append("fresh\n"));
    }

    [Fact]
    public void Append_ShouldBoundPendingLength()
    {
        var assembler = new LogLineAssembler();

        assembler.Append(new string('x', LogLineAssembler.MaxPendingChars + 10));

        Assert.True(assembler.PendingLength <= LogLineAssembler.MaxPendingChars);
    }
}

public class TranslationPhraseCleaningTests
{
    [Theory]
    [InlineData("d'accord", "d'accord")]
    [InlineData("D\u2019accord !", "D'accord")]
    [InlineData("Demande d\u2018atterrissage.", "Demande d'atterrissage")]
    [InlineData("Roger that, over.", "Roger that over")]
    public void CleanPhrase_ShouldKeepApostrophesAndDropOtherPunctuation(string input, string expected)
    {
        Assert.Equal(expected, TranslationService.CleanPhrase(input));
    }

    [Theory]
    [InlineData("d'accord", "fr", "en", "OK")]
    [InlineData("D\u2019accord.", "fr", "es", "Vale")]
    [InlineData("Demande d'atterrissage", "fr", "en", "Requesting landing")]
    public void TranslatePhrase_ShouldMatchPhrasesContainingApostrophes(string text, string from, string to, string expected)
    {
        Assert.Equal(expected, TranslationService.TranslatePhrase(text, from, to));
    }

    [Fact]
    public void TranslatePhrase_JapaneseHostileContact_ShouldUseJapaneseKanji()
    {
        Assert.Equal("\u6575\u5bfe\u63a5\u89e6", TranslationService.TranslatePhrase("hostile contact", "en", "ja"));
        Assert.Equal("Hostile contact", TranslationService.TranslatePhrase("\u6575\u5bfe\u63a5\u89e6", "ja", "en"));
    }
}

public class SpeechModelIntegrityTests : IDisposable
{
    private readonly string _dir = Path.Combine(TestEnvironment.AppDataDir, "stt-integrity-" + Guid.NewGuid().ToString("N"));

    public SpeechModelIntegrityTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void ModelConstants_ShouldBePinned()
    {
        Assert.Matches("^[0-9a-f]{64}$", SpeechToTextService.ModelSha256);
        Assert.Matches("^[0-9a-f]{40}$", SpeechToTextService.ModelRevision);
        Assert.True(SpeechToTextService.ModelSizeBytes > 0);
    }

    [Fact]
    public void VerifyFile_ShouldAcceptMatchingFileAndRejectCorruptOrPartialOnes()
    {
        string path = Path.Combine(_dir, "model.bin");
        byte[] content = Encoding.ASCII.GetBytes("whisper model bytes");
        File.WriteAllBytes(path, content);
        string hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

        Assert.True(SpeechToTextService.VerifyFile(path, content.Length, hash));

        // Same size, different bytes: hash mismatch.
        byte[] corrupt = (byte[])content.Clone();
        corrupt[0] ^= 0xFF;
        File.WriteAllBytes(path, corrupt);
        Assert.False(SpeechToTextService.VerifyFile(path, content.Length, hash));

        // Partial download: size mismatch.
        File.WriteAllBytes(path, content.Take(5).ToArray());
        Assert.False(SpeechToTextService.HasExpectedSize(path, content.Length));
        Assert.False(SpeechToTextService.VerifyFile(path, content.Length, hash));

        // Missing file.
        Assert.False(SpeechToTextService.VerifyFile(Path.Combine(_dir, "missing.bin"), content.Length, hash));
    }

    [Fact]
    public void QueueTranscription_WithoutModel_ShouldBeIgnoredAndDisposeSafely()
    {
        var stt = new SpeechToTextService();
        stt.QueueTranscription("Player", new float[16000], 0x00, "en");
        stt.Dispose();
        stt.Dispose();
        stt.QueueTranscription("Player", new float[16000], 0x00, "en");
    }
}

public class KeyEventFilterTests
{
    private const int VkH = 0x48;
    private const int VkM = 0x4D;

    [Fact]
    public void ShouldForward_ShouldDropAutoRepeatKeyDowns()
    {
        var filter = new KeyEventFilter();

        Assert.True(filter.ShouldForward(VkH, isDown: true, injected: false));
        // Holding the key repeats WM_KEYDOWN: those must not toggle again.
        Assert.False(filter.ShouldForward(VkH, isDown: true, injected: false));
        Assert.False(filter.ShouldForward(VkH, isDown: true, injected: false));
        Assert.True(filter.ShouldForward(VkH, isDown: false, injected: false));

        // A new physical press is forwarded again.
        Assert.True(filter.ShouldForward(VkH, isDown: true, injected: false));
    }

    [Fact]
    public void ShouldForward_ShouldTrackKeysIndependently()
    {
        var filter = new KeyEventFilter();

        Assert.True(filter.ShouldForward(VkH, true, false));
        Assert.True(filter.ShouldForward(VkM, true, false));
        Assert.False(filter.ShouldForward(VkH, true, false));
        Assert.True(filter.ShouldForward(VkM, false, false));
        Assert.True(filter.ShouldForward(VkM, true, false));
    }

    [Fact]
    public void ShouldForward_ShouldAlwaysDropEventsSentByThisApp()
    {
        var filter = new KeyEventFilter();

        Assert.False(filter.ShouldForward(VkH, true, injected: true, fromSelf: true));
        Assert.False(filter.ShouldForward(VkH, false, injected: true, fromSelf: true));
        Assert.True(filter.ShouldForward(VkH, true, injected: false));
    }

    [Fact]
    public void ShouldForward_ShouldAcceptInjectedEventsFromOtherSoftwareByDefault()
    {
        var filter = new KeyEventFilter();

        Assert.True(filter.ShouldForward(VkH, true, injected: true));
        Assert.True(filter.ShouldForward(VkH, false, injected: true));
    }

    [Fact]
    public void ShouldForward_ShouldDropInjectedEventsWhenIgnored()
    {
        var filter = new KeyEventFilter { IgnoreInjected = true };

        Assert.False(filter.ShouldForward(VkH, true, injected: true));
        Assert.False(filter.ShouldForward(VkH, false, injected: true));

        // Injected events do not disturb the physical key state.
        Assert.True(filter.ShouldForward(VkH, true, injected: false));
    }

    [Fact]
    public void ShouldForward_ShouldAcceptInjectedEventsWhenAllowed()
    {
        var filter = new KeyEventFilter { IgnoreInjected = false };

        Assert.True(filter.ShouldForward(VkH, true, injected: true));
        Assert.False(filter.ShouldForward(VkH, true, injected: true));
        Assert.True(filter.ShouldForward(VkH, false, injected: true));
    }

    [Fact]
    public void Reset_ShouldForgetHeldKeys()
    {
        var filter = new KeyEventFilter();
        filter.ShouldForward(VkH, true, false);

        filter.Reset();

        Assert.True(filter.ShouldForward(VkH, true, false));
    }
}

public class StarCitizenDetectorChannelTests
{
    [Fact]
    public void DetectGameLogPath_ShouldHandleTrailingSeparatorInInstallLocation()
    {
        string location = @"D:\Games\Roberts Space Industries\RSI Launcher\";
        string expected = @"D:\Games\Roberts Space Industries\StarCitizen\LIVE\Game.log";

        var result = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: p => p == expected,
            getDrives: () => Array.Empty<DriveInfo>(),
            getRegistryValue: _ => location);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void DetectGameLogPath_ShouldFallBackToPtuThenEptu()
    {
        string location = @"C:\Program Files\Roberts Space Industries\RSI Launcher";
        string ptu = @"C:\Program Files\Roberts Space Industries\StarCitizen\PTU\Game.log";
        string eptu = @"C:\Program Files\Roberts Space Industries\StarCitizen\EPTU\Game.log";

        var ptuResult = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: p => p == ptu || p == eptu,
            getDrives: () => Array.Empty<DriveInfo>(),
            getRegistryValue: _ => location);
        Assert.Equal(ptu, ptuResult);

        var eptuResult = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: p => p == eptu,
            getDrives: () => Array.Empty<DriveInfo>(),
            getRegistryValue: _ => location);
        Assert.Equal(eptu, eptuResult);
    }

    [Fact]
    public void DetectGameLogPath_ShouldPreferLiveOverPtu()
    {
        string location = @"C:\Program Files\Roberts Space Industries\RSI Launcher";
        string live = @"C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log";
        string ptu = @"C:\Program Files\Roberts Space Industries\StarCitizen\PTU\Game.log";

        var result = StarCitizenDetector.DetectGameLogPathInternal(
            fileExists: p => p == live || p == ptu,
            getDrives: () => Array.Empty<DriveInfo>(),
            getRegistryValue: _ => location);

        Assert.Equal(live, result);
    }
}

public class UpdateServiceProcessTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Fact]
    public async Task RunProcessForExitCodeAsync_ShouldReportExitCode()
    {
        Assert.True(await UpdateService.RunProcessForExitCodeAsync(Cmd, "/c echo out & echo err 1>&2 & exit 0", TimeSpan.FromSeconds(20)));
        Assert.False(await UpdateService.RunProcessForExitCodeAsync(Cmd, "/c exit 3", TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task RunProcessForExitCodeAsync_ShouldNotDeadlockOnLargeOutput()
    {
        // Far more than a pipe buffer: would hang if stdout were redirected but never read.
        Assert.True(await UpdateService.RunProcessForExitCodeAsync(Cmd, "/c for /L %i in (1,1,5000) do @echo line %i of a long output", TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public async Task RunProcessForExitCodeAsync_ShouldKillProcessOnTimeout()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        // ping to the loopback address only, used as a portable sleep.
        bool result = await UpdateService.RunProcessForExitCodeAsync(Cmd, "/c ping -n 30 127.0.0.1 >nul", TimeSpan.FromMilliseconds(500));

        Assert.False(result);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"Timed out after {sw.Elapsed}");
    }

    [Fact]
    public async Task RunProcessForExitCodeAsync_WithMissingExecutable_ShouldReturnFalse()
    {
        Assert.False(await UpdateService.RunProcessForExitCodeAsync("xuruvoip-missing-tool-" + Guid.NewGuid().ToString("N"), "", TimeSpan.FromSeconds(5)));
    }
}

public class AsyncLogWriterTests
{
    [Fact]
    public void Error_ShouldBeWrittenToFileAfterFlush()
    {
        string marker = "async-log-marker-" + Guid.NewGuid().ToString("N");

        for (int i = 0; i < 50; i++)
        {
            LogService.Error($"{marker} line {i}");
        }

        Assert.True(LogService.Flush(TimeSpan.FromSeconds(10)));

        string logPath = Path.Combine(LogService.LogDir, "xuru_voip.log");
        string content;
        using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(fs))
        {
            content = reader.ReadToEnd();
        }

        for (int i = 0; i < 50; i++)
        {
            Assert.Contains($"{marker} line {i}\n", content);
        }
        Assert.True(content.IndexOf($"{marker} line 0\n", StringComparison.Ordinal) < content.IndexOf($"{marker} line 49\n", StringComparison.Ordinal));
    }
}
