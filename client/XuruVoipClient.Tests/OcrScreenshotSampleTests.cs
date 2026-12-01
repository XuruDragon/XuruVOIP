using System.Drawing;
using System.IO;
using XuruVoipClient.Services;
using Xunit;
using Xunit.Abstractions;

namespace XuruVoipClient.Tests;

/// <summary>
/// Runs the real OCR engine on a Star Citizen screenshot when XURUVOIP_OCR_SAMPLE points to one.
/// Skipped (passes without doing anything) otherwise.
/// </summary>
public class OcrScreenshotSampleTests
{
    private readonly ITestOutputHelper _output;

    public OcrScreenshotSampleTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Recognize_ShouldParsePositionFromScreenshotSample()
    {
        var path = Environment.GetEnvironmentVariable("XURUVOIP_OCR_SAMPLE");
        var tessDir = Environment.GetEnvironmentVariable("XURUVOIP_TESSDATA");
        if (string.IsNullOrEmpty(path) || !File.Exists(path) || string.IsNullOrEmpty(tessDir)) return;
        string samplePath = path!;
        string tessDataDir = tessDir!;

        using var full = new Bitmap(samplePath);
        int w = int.Parse(Environment.GetEnvironmentVariable("XURUVOIP_OCR_W") ?? "800");
        int h = int.Parse(Environment.GetEnvironmentVariable("XURUVOIP_OCR_H") ?? "70");
        var rect = new Rectangle(full.Width - w, 0, w, h);
        using var crop = full.Clone(rect, full.PixelFormat);

        if (int.TryParse(Environment.GetEnvironmentVariable("XURUVOIP_OCR_SCALE"), out int sc)) OcrService.UpscaleFactor = sc;
        if (int.TryParse(Environment.GetEnvironmentVariable("XURUVOIP_OCR_THR"), out int th)) { OcrService.TextLuminanceThreshold = th; OcrService.CandidateThresholds = new[] { th }; }
        using var ocr = new OcrService();
        ocr.Initialize(tessDataDir);
        var pos = ocr.Recognize(crop);

        _output.WriteLine("RAW:\n" + ocr.LastRawText);
        _output.WriteLine(pos == null ? "POS: null" : $"POS: zone={pos.Zone} x={pos.X} y={pos.Y} z={pos.Z}");
        Assert.NotNull(pos);
    }
}
