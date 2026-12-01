using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Forms;
using Tesseract;
using XuruVoipClient.Models;

namespace XuruVoipClient.Services;

/// <summary>
/// Captures a region of a specific monitor, runs Tesseract OCR and parses the Star Citizen position line.
/// </summary>
public class OcrService : IDisposable
{
    // Overlay line: "Zone: Hangar XLTop Area18 854875740883 Pos: -4.98m -10.00m -114.03m".
    // Tolerates common OCR errors: missing colon or space, "Fos" for "Pos".
    private static readonly Regex LineRegex = new(
        @"Zone\s*[:;]?\s*(?<zone>.+?)\s*(?<![A-Za-z])[PF]os(?![A-Za-z])\s*[:;]?(?<coords>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // One coordinate: optional minus, digits, optional decimals (OCR may insert a space after the dot), unit.
    // "kn" and "k" are OCR misreads of "km". Two adjacent values may be glued ("-1.0km--2.0km").
    private static readonly Regex CoordRegex = new(
        @"(?<sign>-\s?)?(?<int>\d+)(?:\.\s?(?<frac>\d+))?\s*(?<unit>km|kn|k|m)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private const string Language = "eng";

    /// <summary>
    /// Serializes engine use: a capture holds it while running, and the engine is only created or disposed
    /// while holding it, so it is never disposed during a capture.
    /// </summary>
    private readonly SemaphoreSlim _engineGate = new(1, 1);
    private TesseractEngine? _engine;
    private string? _engineDataDir;
    private bool _disposed;

    public string LastRawText { get; private set; } = "";
    public PlayerPosition LastPosition { get; private set; } = new();

    public bool IsInitialized => Volatile.Read(ref _engine) != null;

    /// <summary>
    /// Creates the Tesseract engine. Does nothing when an engine for the same data directory already exists,
    /// so re-applying settings does not recreate it. Waits for a running capture before replacing the engine.
    /// </summary>
    public void Initialize(string tessDataDir)
    {
        _engineGate.Wait();
        try
        {
            if (_engine != null && string.Equals(_engineDataDir, tessDataDir, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _engine?.Dispose();
            _engine = null;
            _engineDataDir = null;

            Environment.SetEnvironmentVariable("TESSDATA_PREFIX", null);
            var engine = new TesseractEngine(tessDataDir, Language, EngineMode.Default);
            engine.SetVariable("tessedit_char_whitelist",
                "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-.:_ ");
            _engine = engine;
            _engineDataDir = tessDataDir;
            _disposed = false;
        }
        finally
        {
            _engineGate.Release();
        }
    }

    /// <summary>Releases the engine (OCR disabled). Waits for a running capture to finish first.</summary>
    public void ReleaseEngine()
    {
        _engineGate.Wait();
        try
        {
            _engine?.Dispose();
            _engine = null;
            _engineDataDir = null;
        }
        finally
        {
            _engineGate.Release();
        }
    }

    /// <summary>
    /// Captures the given region on the given monitor (or game window client rect) and returns the parsed position.
    /// Returns null immediately when another capture is still running (the tick is skipped).
    /// </summary>
    public PlayerPosition? Capture(int monitorIndex, System.Windows.Rect region, GameDetectionService.RECT? gameRect = null)
    {
        if (!_engineGate.Wait(0)) return null;
        try
        {
            return CaptureLocked(monitorIndex, region, gameRect);
        }
        finally
        {
            _engineGate.Release();
        }
    }

    private PlayerPosition? CaptureLocked(int monitorIndex, System.Windows.Rect region, GameDetectionService.RECT? gameRect)
    {
        if (_engine == null) return null;

        // Absolute pixel coordinates on the monitor or game client area
        int absX;
        int absY;
        if (gameRect.HasValue)
        {
            region = ResolveRegion(region, gameRect.Value.Right - gameRect.Value.Left);
            absX = gameRect.Value.Left + (int)region.X;
            absY = gameRect.Value.Top + (int)region.Y;
        }
        else
        {
            var screens = Screen.AllScreens;
            if (monitorIndex >= screens.Length) monitorIndex = 0;
            var screen = screens[monitorIndex];
            region = ResolveRegion(region, screen.Bounds.Width);
            absX = screen.Bounds.X + (int)region.X;
            absY = screen.Bounds.Y + (int)region.Y;
        }
        int w = Math.Max(1, (int)region.Width);
        int h = Math.Max(1, (int)region.Height);

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(absX, absY, 0, 0, new System.Drawing.Size(w, h), CopyPixelOperation.SourceCopy);

        return RecognizeLocked(bmp);
    }

    /// <summary>Default capture region of <see cref="AppConfig.OcrRegion"/>, used until the player picks one.</summary>
    internal static readonly System.Windows.Rect DefaultRegion = new(0, 0, 900, 200);

    /// <summary>
    /// The r_DisplayInfo overlay is drawn in the top-right corner, so the default region is anchored to the
    /// right edge of the capture area. A region picked by the player is used as is.
    /// </summary>
    internal static System.Windows.Rect ResolveRegion(System.Windows.Rect region, int areaWidth)
    {
        if (region != DefaultRegion || areaWidth <= region.Width) return region;
        return new System.Windows.Rect(areaWidth - region.Width, region.Y, region.Width, region.Height);
    }

    /// <summary>Runs OCR on an already captured image and parses the position. Used by tests with saved screenshots.</summary>
    internal PlayerPosition? Recognize(Bitmap image)
    {
        _engineGate.Wait();
        try
        {
            return RecognizeLocked(image);
        }
        finally
        {
            _engineGate.Release();
        }
    }

    private PlayerPosition? RecognizeLocked(Bitmap image)
    {
        if (_engine == null) return null;

        // Pre-process: grayscale + contrast boost
        using var processed = Preprocess(image);

        using var pix = PixConverter.ToPix(processed);
        using var page = _engine.Process(pix, PageSegMode.Auto);
        LastRawText = page.GetText()?.Trim() ?? "";

        return TryParse(LastRawText);
    }

    /// <summary>Upscale factor applied before OCR: the debug overlay font is too small for Tesseract at native size.</summary>
    internal static int UpscaleFactor = 3;

    /// <summary>Luminance (0-255) above which a pixel is treated as overlay text.</summary>
    internal static int TextLuminanceThreshold = 150;

    /// <summary>
    /// Upscales the capture and binarizes it to dark text on a white background. The overlay text is bright
    /// (white or yellow) and has no backdrop, so a luminance threshold separates it from most scenery.
    /// </summary>
    internal static Bitmap Preprocess(Bitmap src)
    {
        int scale = Math.Max(1, UpscaleFactor);
        int w = src.Width * scale;
        int h = src.Height * scale;

        var scaled = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, w, h));
        }

        var data = scaled.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(data.Stride) * h;
            var buffer = new byte[bytes];
            Marshal.Copy(data.Scan0, buffer, 0, bytes);
            int threshold = TextLuminanceThreshold;
            for (int k = 0; k + 3 < bytes; k += 4)
            {
                // BGRA
                int lum = (buffer[k + 2] * 299 + buffer[k + 1] * 587 + buffer[k] * 114) / 1000;
                byte v = lum >= threshold ? (byte)0 : (byte)255;
                buffer[k] = v;
                buffer[k + 1] = v;
                buffer[k + 2] = v;
                buffer[k + 3] = 255;
            }
            Marshal.Copy(buffer, 0, data.Scan0, bytes);
        }
        finally
        {
            scaled.UnlockBits(data);
        }
        return scaled;
    }

    private static readonly string[] SubZoneKeywords = new[]
    {
        "elevator", "elev", "transit", "carriage", "shuttle", "seat", "chair", "cockpit", "pilot", "turret", "ladder", "objectcontainer"
    };

    private static readonly string[] LargeZoneKeywords = new[]
    {
        "solarsystem", "system", "root", "ooc_", "stanton", "pyro", "nyx"
    };

    private static bool IsTooSpecific(string zone)
    {
        string lower = zone.ToLowerInvariant();
        foreach (var kw in SubZoneKeywords)
        {
            if (lower.Contains(kw)) return true;
        }
        return false;
    }

    private static bool IsTooLarge(string zone)
    {
        string lower = zone.ToLowerInvariant();
        foreach (var kw in LargeZoneKeywords)
        {
            if (lower.Contains(kw)) return true;
        }
        return false;
    }

    /// <summary>Parses every "Zone: ... Pos: x y z" line of the overlay text, in display order.</summary>
    internal static List<PlayerPosition> ParseOverlayLines(string text)
    {
        var result = new List<PlayerPosition>();
        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines)
        {
            var m = LineRegex.Match(line);
            if (!m.Success) continue;

            string zone = NormalizeZone(m.Groups["zone"].Value);
            if (zone.Length == 0) continue;

            var coords = CoordRegex.Matches(m.Groups["coords"].Value);
            if (coords.Count < 3) continue;

            result.Add(new PlayerPosition
            {
                Zone = zone,
                X = ToMetres(coords[0]),
                Y = ToMetres(coords[1]),
                Z = ToMetres(coords[2]),
                TsCapture = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0
            });
        }
        return result;
    }

    /// <summary>
    /// Canonical zone name: lowercase, words joined by underscores. The overlay and OCR render underscores
    /// as spaces inconsistently, and every client must send the same name for the same zone.
    /// </summary>
    internal static string NormalizeZone(string raw)
    {
        var parts = raw.Trim().Trim(':', ';', '.', '-', '_').ToLowerInvariant()
            .Split(new[] { ' ', '_', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join('_', parts);
    }

    private static double ToMetres(Match m)
    {
        string number = m.Groups["int"].Value + (m.Groups["frac"].Success ? "." + m.Groups["frac"].Value : "");
        if (!double.TryParse(number, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double d)) return 0;
        if (m.Groups["sign"].Success) d = -d;
        return m.Groups["unit"].Value.ToLowerInvariant() == "m" ? d : d * 1000.0;
    }

    private PlayerPosition? TryParse(string text)
    {
        var bestPos = SelectPosition(ParseOverlayLines(text));
        if (bestPos == null) return null;

        LastPosition = bestPos;
        return LastPosition;
    }

    /// <summary>
    /// Chooses the local position among the overlay lines (innermost first) and fills its parent frame.
    /// Returns null when there is no line.
    /// </summary>
    internal static PlayerPosition? SelectPosition(IReadOnlyList<PlayerPosition> lines)
    {
        if (lines.Count == 0) return null;

        int best = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!IsTooSpecific(lines[i].Zone) && !IsTooLarge(lines[i].Zone))
            {
                best = i;
                break;
            }
        }

        if (best < 0)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (!IsTooLarge(lines[i].Zone))
                {
                    best = i;
                    break;
                }
            }
        }

        if (best < 0) best = 0;

        var pos = lines[best];
        int parent = FindParentLine(lines, best);
        if (parent >= 0)
        {
            pos.ParentZone = lines[parent].Zone;
            pos.ParentX = lines[parent].X;
            pos.ParentY = lines[parent].Y;
            pos.ParentZ = lines[parent].Z;
        }
        return pos;
    }

    /// <summary>
    /// Index of the parent frame of line <paramref name="chosen"/>: the first following line that is a planet or
    /// object container frame (normalized zone starting with "ooc_"), else the first following solar system line.
    /// Returns -1 when there is none.
    /// </summary>
    internal static int FindParentLine(IReadOnlyList<PlayerPosition> lines, int chosen)
    {
        for (int i = chosen + 1; i < lines.Count; i++)
        {
            if (lines[i].Zone.StartsWith("ooc_", StringComparison.Ordinal)) return i;
        }
        for (int i = chosen + 1; i < lines.Count; i++)
        {
            if (lines[i].Zone.StartsWith("solarsystem", StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    public bool? ScanHelmetCompass(int monitorIndex, GameDetectionService.RECT? gameRect = null)
    {
        int sc_width;
        int sc_height;
        int startX;
        int startY;

        if (gameRect.HasValue)
        {
            sc_width = gameRect.Value.Right - gameRect.Value.Left;
            sc_height = gameRect.Value.Bottom - gameRect.Value.Top;
            startX = gameRect.Value.Left;
            startY = gameRect.Value.Top;
        }
        else
        {
            var screens = Screen.AllScreens;
            if (monitorIndex >= screens.Length) monitorIndex = 0;
            var screen = screens[monitorIndex];
            sc_width = screen.Bounds.Width;
            sc_height = screen.Bounds.Height;
            startX = screen.Bounds.X;
            startY = screen.Bounds.Y;
        }

        double sc_width_hud = Math.Min(sc_height * 16.0 / 9.0, sc_width);
        int region_w = (int)(sc_width_hud * 0.30);
        int region_h = (int)(sc_height * 0.05);
        int region_x = startX + (sc_width - region_w) / 2;
        int region_y = startY + (int)(sc_height * 0.01);

        using var bmp = new Bitmap(region_w, region_h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            try
            {
                g.CopyFromScreen(region_x, region_y, 0, 0, new System.Drawing.Size(region_w, region_h), CopyPixelOperation.SourceCopy);
            }
            catch
            {
                return null;
            }
        }

        // Grayscale and count bright pixels
        int brightCount = 0;
        int totalCount = bmp.Width * bmp.Height;
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var bmpData = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(bmpData.Stride) * bmp.Height;
            byte[] rgbValues = new byte[bytes];
            Marshal.Copy(bmpData.Scan0, rgbValues, 0, bytes);

            int stride = bmpData.Stride;
            for (int y = 0; y < bmp.Height; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < bmp.Width; x++)
                {
                    int offset = rowOffset + x * 4;
                    byte b = rgbValues[offset];
                    byte g = rgbValues[offset + 1];
                    byte r = rgbValues[offset + 2];
                    double gray = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (gray > 100) brightCount++;
                }
            }
        }
        finally
        {
            bmp.UnlockBits(bmpData);
        }

        double ratio = (double)brightCount / totalCount;
        return ratio > 0.005; // > 0.5%
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Never dispose the native engine while a capture is using it.
        if (!_engineGate.Wait(TimeSpan.FromSeconds(2)))
        {
            LogService.Error("OCR capture still running after 2 s; skipping Tesseract engine disposal.");
            return;
        }
        try
        {
            _engine?.Dispose();
            _engine = null;
            _engineDataDir = null;
        }
        finally
        {
            _engineGate.Release();
        }
    }
}
