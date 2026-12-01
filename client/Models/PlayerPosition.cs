namespace XuruVoipClient.Models;

/// <summary>
/// Parsed position from Star Citizen OCR output.
/// Format: "Zone: Hangar XLTop Area18 854875740883 Pos: -4.98m -10.00m -114.03m"
/// </summary>
public class PlayerPosition
{
    public string Zone { get; set; } = "";
    public string ContainerID { get; set; } = "";
    public string ContainerName { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public double TsCapture { get; set; }

    /// <summary>
    /// Enclosing frame of the local zone (planet or object container, else solar system), empty when unknown.
    /// ParentX/Y/Z are the player's coordinates in that frame, in metres.
    /// </summary>
    public string ParentZone { get; set; } = "";
    public double ParentX { get; set; }
    public double ParentY { get; set; }
    public double ParentZ { get; set; }

    /// <summary>Game server shard read from Game.log, empty when unknown or when log confirmation is disabled.</summary>
    public string Shard { get; set; } = "";

    public bool HasParent => !string.IsNullOrEmpty(ParentZone);

    public bool IsEmpty => string.IsNullOrEmpty(Zone);

    public override string ToString() =>
        IsEmpty ? "No position" : $"{Zone} | {X:F2}m {Y:F2}m {Z:F2}m";
}
