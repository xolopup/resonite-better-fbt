using System.Numerics;
using System.Text.Json;

namespace BetterFbt.Geometry;

/// <summary>How one tracker is mapped: the body part, and the body node's pose relative to the tracker.</summary>
public sealed record TrackerMapping(string TrackerId, BodyPart Part, Vector3 Position, Quaternion Rotation);

/// <summary>
/// The user's body at the moment of calibration. It belongs to the user, not to an avatar. All poses are relative to a
/// root on the floor under the head that faces where the head faces, in metres.
/// </summary>
public sealed class UserCapture
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public float HeadHeight { get; set; }
    /// <summary>Wrist to wrist in a T-pose. Null when no plausible T-pose was held.</summary>
    public float? ArmSpan { get; set; }
    public Pose Head { get; set; }
    public Dictionary<BodyPart, Pose> Nodes { get; set; } = new();
    public List<TrackerMapping> Mapping { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };

    public string Save() => JsonSerializer.Serialize(this, Json);

    /// <summary>Null when the text is damaged or from another version.</summary>
    public static UserCapture? Load(string text)
    {
        try
        {
            var capture = JsonSerializer.Deserialize<UserCapture>(text, Json);
            return capture is { Version: CurrentVersion } && capture.IsUsable() ? capture : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private bool IsUsable() =>
        Id != null && Nodes != null && Mapping != null && Mapping.All(m => m?.TrackerId != null)
        && float.IsFinite(HeadHeight) && HeadHeight > 0.2f
        && (ArmSpan == null || (float.IsFinite(ArmSpan.Value) && ArmSpan > 0.1f))
        && Nodes.ContainsKey(BodyPart.LeftFoot) == Nodes.ContainsKey(BodyPart.RightFoot) // saved by version 0.1.0
        && Head.IsFinite() && Nodes.Values.All(n => n.IsFinite());

    /// <summary>
    /// True when the tracker mapping is still the one of this capture. A tracker that is missing (switched off) is not a
    /// change. A tracker mapped to another part, with another offset, or not known to the capture is.
    /// </summary>
    public bool Matches(IEnumerable<TrackerMapping> current)
    {
        var any = false;
        foreach (var now in current)
        {
            any = true;
            var then = Mapping.Find(m => m.TrackerId == now.TrackerId);
            if (then == null || then.Part != now.Part
                || Vector3.Distance(then.Position, now.Position) > 0.001f
                || PoseMath.AngleDegrees(then.Rotation, now.Rotation) > 0.2f)
                return false;
        }
        return any;
    }
}
