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

    // One coordinate: optional minus, digits, decimals (OCR may insert a space after the dot), unit letters.
    // The overlay prints metres with 2 decimals and kilometres with 4, which identifies the unit even when
    // OCR garbles it ("0.60nm", "-6.14n", "-359.2538kn"). Two adjacent values may be glued ("-1.0km--2.0km").
    // A value must not be glued to other characters ("-264.09C08km" is rejected, not read as 8 km).
    private static readonly Regex CoordRegex = new(
        @"(?<![\w.])(?<sign>-\s?)?(?<int>\d+)\.\s?(?<frac>\d+)\s*(?<unit>[a-z]{0,3})(?=\s|-|$)",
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

    /// <summary>
    /// Runs OCR with several binarization thresholds and keeps the best reading. No single threshold works
    /// everywhere: bright scenery needs a high one, dark hangars and ship interiors a low one. The threshold of
    /// the last confident reading is tried first, so a stable scene usually needs a single pass.
    /// </summary>
    private PlayerPosition? RecognizeLocked(Bitmap image)
    {
        if (_engine == null) return null;

        OverlayReading? best = null;
        string bestText = "";
        foreach (int threshold in ThresholdOrder(_lastGoodThreshold))
        {
            using var processed = Preprocess(image, threshold);
            using var pix = PixConverter.ToPix(processed);
            using var page = _engine.Process(pix, PageSegMode.Auto);
            string text = page.GetText()?.Trim() ?? "";

            var reading = Evaluate(text);
            if (best == null || reading.Score > best.Score)
            {
                best = reading;
                bestText = text;
            }
            if (reading.Confident)
            {
                _lastGoodThreshold = threshold;
                break;
            }
        }

        LastRawText = bestText;
        if (best?.Position == null) return null;
        LastPosition = best.Position;
        return LastPosition;
    }

    /// <summary>Upscale factor applied before OCR: the debug overlay font is too small for Tesseract at native size.</summary>
    internal static int UpscaleFactor = 3;

    /// <summary>Luminance (0-255) above which a pixel is treated as overlay text, tried first.</summary>
    internal static int TextLuminanceThreshold = 150;

    /// <summary>Thresholds tried in turn until a reading is confident (see <see cref="Evaluate"/>).</summary>
    internal static int[] CandidateThresholds = { 150, 130, 110, 170 };

    private int _lastGoodThreshold = TextLuminanceThreshold;

    /// <summary>The preferred threshold first, then the other candidates in their configured order.</summary>
    internal static IEnumerable<int> ThresholdOrder(int preferred)
    {
        var seen = new HashSet<int>();
        if (Array.IndexOf(CandidateThresholds, preferred) >= 0 && seen.Add(preferred)) yield return preferred;
        foreach (int t in CandidateThresholds)
        {
            if (seen.Add(t)) yield return t;
        }
    }

    /// <summary>
    /// Upscales the capture and binarizes it to dark text on a white background. The overlay text is bright
    /// (white or yellow) and has no backdrop, so a luminance threshold separates it from most scenery.
    /// </summary>
    internal static Bitmap Preprocess(Bitmap src) => Preprocess(src, TextLuminanceThreshold);

    internal static Bitmap Preprocess(Bitmap src, int threshold)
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

            if (!TryToMetres(coords[0], out double x) || !TryToMetres(coords[1], out double y) ||
                !TryToMetres(coords[2], out double z))
            {
                continue;
            }

            result.Add(new PlayerPosition
            {
                Zone = zone,
                X = x,
                Y = y,
                Z = z,
                TsCapture = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0
            });
        }
        return result;
    }

    /// <summary>Result of parsing one OCR pass: the selected position and a confidence score.</summary>
    internal sealed record OverlayReading(PlayerPosition? Position, int Score, bool Confident);

    /// <summary>
    /// Parses one OCR pass and rates it. Score: one point per valid zone line, plus two when the solar system
    /// and root lines agree (they show the same coordinates, so a misread digit makes them differ).
    /// Confident: a position with a parent frame was found and the solar system and root lines agree when
    /// both were read.
    /// </summary>
    internal static OverlayReading Evaluate(string text)
    {
        var lines = ParseOverlayLines(text);
        var position = SelectPosition(lines);
        int score = lines.Count;

        PlayerPosition? solar = null;
        PlayerPosition? root = null;
        foreach (var line in lines)
        {
            if (solar == null && line.Zone.StartsWith("solarsystem", StringComparison.Ordinal)) solar = line;
            if (root == null && line.Zone == "root") root = line;
        }

        bool frameCheckPassed = true;
        if (solar != null && root != null)
        {
            bool agree = Math.Abs(solar.X - root.X) < 1.0 && Math.Abs(solar.Y - root.Y) < 1.0 &&
                         Math.Abs(solar.Z - root.Z) < 1.0;
            if (agree) score += 2;
            frameCheckPassed = agree;
        }

        bool confident = position != null && !string.IsNullOrEmpty(position.ParentZone) && frameCheckPassed;
        return new OverlayReading(position, score, confident);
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

    /// <summary>
    /// Converts a coordinate match to metres. An exact "m" or "km" is trusted; a garbled unit is resolved from
    /// the number of decimals (2: metres, 4: kilometres), else from its first letter ("k" kilometres, "m"/"n"
    /// metres). Returns false when nothing identifies the unit.
    /// </summary>
    private static bool TryToMetres(Match m, out double metres)
    {
        metres = 0;
        string frac = m.Groups["frac"].Value;
        if (!double.TryParse(m.Groups["int"].Value + "." + frac, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double d)) return false;
        if (m.Groups["sign"].Success) d = -d;

        string unit = m.Groups["unit"].Value.ToLowerInvariant();
        bool km;
        if (unit == "km") km = true;
        else if (unit == "m") km = false;
        else if (frac.Length == 2) km = false;
        else if (frac.Length == 4) km = true;
        else if (unit.StartsWith('k')) km = true;
        else if (unit.StartsWith('m') || unit.StartsWith('n')) km = false;
        else return false;

        metres = km ? d * 1000.0 : d;
        return true;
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
