using System.Numerics;

namespace BetterFbt.Geometry;

/// <summary>A tracker as the calibration sees it.</summary>
/// <param name="Tracking">It has a pose right now.</param>
/// <param name="SwitchedOn">Not switched off in the game's settings.</param>
public readonly record struct TrackerState(Pose Pose, bool Tracking = true, bool SwitchedOn = true);

/// <summary>What a calibration does with the trackers.</summary>
/// <param name="Parts">Body part per tracker. Null: the tracker must not be mapped to anything afterwards.</param>
/// <param name="Problem">Why this must not be used, for the user. Null when it is fine.</param>
public sealed record TrackerPlan(BodyPart?[] Parts, string? Problem)
{
    /// <summary>
    /// Every calibration starts from nothing. An old mapping says where a tracker was worn before: kept, it puts that
    /// body part in a wrong place, and its part would be taken from the tracker that is there now.
    /// </summary>
    public static TrackerPlan Create(IReadOnlyList<TrackerState> trackers, Pose head, Vector3 leftHand, Vector3 rightHand)
    {
        var parts = Assign(t => t.Tracking && t.SwitchedOn);
        var problem = FindProblem(parts);
        // Switched off on purpose is fine, unless that is why something is missing.
        if (problem != null && Assign(t => t.Tracking).Where((p, i) => p != null && !trackers[i].SwitchedOn).Any())
            problem = "Turn on \"Use Trackers\" in settings.";
        return new TrackerPlan(parts, problem);

        BodyPart?[] Assign(Func<TrackerState, bool> use)
        {
            var used = Enumerable.Range(0, trackers.Count).Where(i => use(trackers[i])).ToArray();
            var found = TrackerClassifier.Classify(used.Select(i => trackers[i].Pose.Position).ToArray(), head, leftHand, rightHand);
            var result = new BodyPart?[trackers.Count];
            for (var i = 0; i < used.Length; i++)
                result[used[i]] = found[i];
            return result;
        }
    }

    private static string? FindProblem(BodyPart?[] parts)
    {
        if (parts.All(p => p == null))
            return "No trackers found.";
        // With one tracked foot the game simulates both, and the offset for the tracker then bends the simulated foot.
        var (left, right) = (parts.Contains(BodyPart.LeftFoot), parts.Contains(BodyPart.RightFoot));
        return left == right ? null
            : $"{(left ? "Right" : "Left")} foot tracker not found.";
    }
}
