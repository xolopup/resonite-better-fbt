using System.Numerics;

namespace BetterFbt.Geometry;

/// <summary>Decides which body part each unmapped tracker sits on.</summary>
public static class TrackerClassifier
{
    // Heights as a fraction of the measured head height, and the reach within which a tracker counts.
    private const float HipsHeight = 0.58f, ChestHeight = 0.82f, KneeHeight = 0.29f, FootHeight = 0.05f;
    private const float MaxDistance = 0.32f;

    /// <summary>Lowest head height with which the ratios above mean anything (standing, not on the floor).</summary>
    public const float MinHeadHeight = 0.8f;

    /// <param name="trackers">Positions with the user's root as origin, Y up.</param>
    /// <param name="head">Headset pose in the same space. Its height above 0 is the measured head height.</param>
    /// <param name="occupied">Body parts that another tracker already has.</param>
    /// <returns>Body part per tracker, null for a tracker that fits nowhere.</returns>
    public static BodyPart?[] Classify(IReadOnlyList<Vector3> trackers, Pose head, Vector3 leftHand, Vector3 rightHand,
        IReadOnlyCollection<BodyPart>? occupied = null)
    {
        var result = new BodyPart?[trackers.Count];
        var height = head.Position.Y;
        if (!(height >= MinHeadHeight))
            return result;

        var root = new Pose(new Vector3(head.Position.X, 0f, head.Position.Z), PoseMath.Yaw(head.Rotation));
        Vector3 Local(Vector3 p) => new Pose(p, Quaternion.Identity).RelativeTo(root).Position / height;

        var shoulderHeight = 0.86f;
        var elbows = new Vector3[2];
        for (var side = 0; side < 2; side++)
        {
            var sign = side == 0 ? -1f : 1f;
            var shoulder = new Vector3(sign * 0.11f, shoulderHeight, 0f);
            elbows[side] = Vector3.Lerp(shoulder, Local(side == 0 ? leftHand : rightHand), 0.52f);
        }

        // Every pairing is scored, and the cheapest one-to-one assignment wins. This way the order of the trackers
        // does not matter, and one odd tracker cannot take the place of another.
        var parts = BodyParts.All.Where(p => occupied == null || !occupied.Contains(p)).ToArray();
        var local = trackers.Select(Local).ToArray();
        var cost = new float[trackers.Count, parts.Length];
        for (var t = 0; t < local.Length; t++)
        for (var p = 0; p < parts.Length; p++)
        {
            var distance = Distance(local[t], parts[p], elbows);
            cost[t, p] = distance <= MaxDistance ? distance : float.PositiveInfinity;
        }

        var best = new int[local.Length];
        Array.Fill(best, -1);
        var used = new bool[parts.Length];
        var current = new int[local.Length];
        var bestCost = float.PositiveInfinity;
        // A tracker left out costs as much as the worst allowed match, plus a little.
        const float skip = MaxDistance * 1.1f;
        Search(0, 0f);
        for (var t = 0; t < local.Length; t++)
            if (best[t] >= 0)
                result[t] = parts[best[t]];
        RemoveLonelyKnees(result, occupied);
        return result;

        void Search(int t, float sum)
        {
            if (sum >= bestCost)
                return;
            if (t == local.Length)
            {
                bestCost = sum;
                current.CopyTo(best, 0);
                return;
            }
            for (var p = 0; p < parts.Length; p++)
            {
                if (used[p] || float.IsPositiveInfinity(cost[t, p]))
                    continue;
                used[p] = true;
                current[t] = p;
                Search(t + 1, sum + cost[t, p]);
                used[p] = false;
            }
            current[t] = -1;
            Search(t + 1, sum + skip);
        }
    }

    private static float Distance(Vector3 p, BodyPart part, Vector3[] elbows)
    {
        // Legs and torso: height decides, and the side only for left and right. Feet may be apart or one in front.
        float Leg(float h, float sign)
        {
            var side = p.X * sign;
            var sidePenalty = side >= 0f ? MathF.Max(0f, side - 0.2f) : 0.1f - side * 2f;
            return MathF.Abs(p.Y - h) + sidePenalty + MathF.Max(0f, MathF.Abs(p.Z) - 0.15f);
        }
        float Torso(float h) =>
            MathF.Abs(p.Y - h) + MathF.Max(0f, MathF.Abs(p.X) - 0.1f) * 1.5f + MathF.Max(0f, MathF.Abs(p.Z) - 0.12f);

        return part switch
        {
            BodyPart.Hips => Torso(HipsHeight),
            BodyPart.Chest => Torso(ChestHeight),
            BodyPart.LeftFoot => Leg(FootHeight, -1f),
            BodyPart.RightFoot => Leg(FootHeight, 1f),
            BodyPart.LeftKnee => Leg(KneeHeight, -1f),
            BodyPart.RightKnee => Leg(KneeHeight, 1f),
            // 0.02: with the arms down, the elbow is near the hips; a tracker in the middle belongs to the torso.
            BodyPart.LeftElbow => Vector3.Distance(p, elbows[0]) + 0.02f,
            BodyPart.RightElbow => Vector3.Distance(p, elbows[1]) + 0.02f,
            _ => float.PositiveInfinity,
        };
    }

    /// <summary>A leg tracker without its foot is the foot: people strap foot trackers above the ankle.</summary>
    private static void RemoveLonelyKnees(BodyPart?[] result, IReadOnlyCollection<BodyPart>? occupied)
    {
        Fix(BodyPart.LeftKnee, BodyPart.LeftFoot);
        Fix(BodyPart.RightKnee, BodyPart.RightFoot);

        void Fix(BodyPart knee, BodyPart foot)
        {
            var i = Array.IndexOf(result, knee);
            if (i >= 0 && !result.Contains(foot) && occupied?.Contains(foot) != true)
                result[i] = foot;
        }
    }
}
