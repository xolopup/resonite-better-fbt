using System.Numerics;

namespace BetterFbt.Geometry;

public enum MarkerColor { Used, NotOnBody, Off }

/// <summary>What the marker of one tracker shows.</summary>
public readonly record struct MarkerLabel(string Text, MarkerColor Color)
{
    private const float MaxDistance = 5f;

    /// <returns>Null for no marker: some trackers report a place kilometres away.</returns>
    public static MarkerLabel? Create(in TrackerState tracker, BodyPart? part, Vector3 head)
    {
        if (!(Vector3.Distance(tracker.Pose.Position, head) <= MaxDistance))
            return null;
        if (!tracker.SwitchedOn)
            return new MarkerLabel("Switched off", MarkerColor.Off);
        if (!tracker.Tracking)
            return new MarkerLabel("Not tracking", MarkerColor.Off);
        return part is { } p ? new MarkerLabel(p.Name(), MarkerColor.Used) : new MarkerLabel("Not on your body", MarkerColor.NotOnBody);
    }
}

/// <summary>The status line of the calibration. One line in the panel: at most about 45 characters.</summary>
public static class CalibrationText
{
    public static string Status(float headHeight, string? problem, bool oneTrigger, float? secondsLeft)
    {
        if (!(headHeight >= TrackerClassifier.MinHeadHeight))
            return "Stand up straight.";
        return problem ?? "T-pose, then pull "
            + (oneTrigger ? "a trigger" : "both triggers")
            + (secondsLeft is { } left ? $" ({MathF.Ceiling(left)} s)." : ".");
    }

    /// <summary>Name of a choice for one avatar. Null follows the general setting.</summary>
    public static string Choice<T>(T? choice) where T : struct, Enum => choice switch
    {
        null => "Same as settings",
        ScaleMode.ArmSpan => "Arm span",
        _ => choice.Value.ToString(),
    };

    public static string Done(int trackers, bool armSpanMissing) =>
        armSpanMissing ? "Done, but no T-pose: scaled by height."
        : $"Done: {trackers} tracker{(trackers == 1 ? "" : "s")}.";
}

/// <summary>
/// Keeps a panel in front of the user. It stays where it is while the user only moves a little, so that it can be read
/// and pressed, and looking down at the feet does not move it.
/// </summary>
public sealed class LazyFollow(float distance, float drop)
{
    private const float Start = 0.5f, Stop = 0.03f, Speed = 5f;

    private Pose? _around;
    private bool _moving;

    public Pose Update(in Pose head, float deltaTime)
    {
        var target = new Pose(head.Position, PoseMath.Yaw(head.Rotation));
        var around = _around ?? target;
        _moving = Vector3.Distance(Place(around).Position, Place(target).Position) > (_moving ? Stop : Start);
        if (_moving)
        {
            // Moves around the head, not in a straight line, which would go through it.
            var step = 1f - MathF.Exp(-Speed * deltaTime);
            around = new Pose(Vector3.Lerp(around.Position, target.Position, step),
                Quaternion.Slerp(around.Rotation, target.Rotation, step));
        }
        _around = around;
        return Place(around);
    }

    private Pose Place(in Pose around) => around.Compose(new Pose(new Vector3(0f, -drop, distance), Quaternion.Identity));
}
