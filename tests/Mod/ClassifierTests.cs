namespace BetterFbt.Mod.Tests;

public static class ClassifierTests
{
    private static readonly BodyPart[][] Sets =
    {
        new[] { BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot },
        new[] { BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot, BodyPart.Chest },
        new[] { BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot, BodyPart.LeftKnee, BodyPart.RightKnee },
        new[] { BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot, BodyPart.LeftElbow, BodyPart.RightElbow },
        new[] { BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot, BodyPart.Chest, BodyPart.LeftKnee, BodyPart.RightKnee },
        new[] { BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot, BodyPart.Chest, BodyPart.LeftElbow, BodyPart.RightElbow, BodyPart.LeftKnee },
        BodyParts.All,
    };

    /// <summary>Body measures in metres from common anthropometry tables, not from the classifier's own numbers.</summary>
    private static Vector3 Place(BodyPart part, float body, float armsDown, Random r)
    {
        var side = part.ToString().StartsWith("Left") ? -1f : 1f;
        float Noise(float size) => (r.NextSingle() - 0.5f) * 2f * size;
        var shoulder = new Vector3(side * 0.115f * body, 0.81f * body, 0f);
        var p = part switch
        {
            BodyPart.Hips => new Vector3(Noise(0.03f), 0.55f * body, 0.1f),
            BodyPart.Chest => new Vector3(Noise(0.03f), 0.74f * body, 0.11f),
            BodyPart.LeftFoot or BodyPart.RightFoot => new Vector3(side * (0.09f + r.NextSingle() * 0.08f), 0.05f + r.NextSingle() * 0.06f, 0.06f),
            BodyPart.LeftKnee or BodyPart.RightKnee => new Vector3(side * 0.12f, 0.28f * body, 0.06f),
            _ => shoulder + Arm(side, armsDown) * 0.17f * body,
        };
        return p + new Vector3(Noise(0.02f), Noise(0.02f), Noise(0.02f));
    }

    private static Vector3 Arm(float side, float down) => new(side * MathF.Cos(down), -MathF.Sin(down), 0f);

    internal static IEnumerable<(BodyPart[] Order, Vector3[] Trackers, Pose Head, Vector3 LeftHand, Vector3 RightHand)> People(
        float body, float armsDown, int repeats, Random r)
    {
        foreach (var set in Sets)
        for (var n = 0; n < repeats; n++)
        {
            var order = set.OrderBy(_ => r.Next()).ToArray();
            var turn = Make.Yaw(r.Next(360));
            var origin = new Vector3(r.NextSingle() * 3f, 0f, r.NextSingle() * 3f);
            Vector3 World(Vector3 p) => origin + Vector3.Transform(p, turn);
            Vector3 Hand(float side) => World(new Vector3(side * 0.115f * body, 0.81f * body, 0f) + Arm(side, armsDown) * 0.33f * body);
            var head = new Pose(World(new Vector3(0f, 0.93f * body, 0.05f)),
                turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (r.NextSingle() - 0.3f) * 0.8f));
            yield return (order, order.Select(p => World(Place(p, body, armsDown, r))).ToArray(), head, Hand(-1f), Hand(1f));
        }
    }

    public static void EveryTrackerSetInRandomOrder()
    {
        var r = new Random(10);
        for (var body = 1.4f; body <= 2.001f; body += 0.05f)
        foreach (var armsDown in new[] { 0f, 0.8f })
        foreach (var (order, trackers, head, left, right) in People(body, armsDown, 6, r))
        {
            var found = TrackerClassifier.Classify(trackers, head, left, right);
            for (var i = 0; i < order.Length; i++)
                Check.That(found[i] == order[i],
                    $"Body {body:F2} m, {order.Length} trackers, arms {armsDown}: {order[i]} was taken for {found[i]?.ToString() ?? "nothing"}");
        }
    }

    public static void TrackersOffTheBodyAreIgnored()
    {
        var head = new Pose(new Vector3(0f, 1.6f, 0f), Quaternion.Identity);
        Vector3 left = new(-0.7f, 1.35f, 0f), right = new(0.7f, 1.35f, 0f);
        var found = TrackerClassifier.Classify(new[] { new Vector3(3f, 0.5f, 2f), new Vector3(0f, 0.9f, 0.1f), new Vector3(0f, 2.5f, 0f) },
            head, left, right);
        Check.That(found is [null, BodyPart.Hips, null], string.Join(", ", found));
    }

    public static void TakenPartsAreNotGivenTwice()
    {
        var head = new Pose(new Vector3(0f, 1.6f, 0f), Quaternion.Identity);
        Vector3 left = new(-0.7f, 1.35f, 0f), right = new(0.7f, 1.35f, 0f);
        var hips = new[] { new Vector3(0f, 0.92f, 0.1f) };
        Check.That(TrackerClassifier.Classify(hips, head, left, right)[0] == BodyPart.Hips, "Free");
        Check.That(TrackerClassifier.Classify(hips, head, left, right, new[] { BodyPart.Hips })[0] != BodyPart.Hips, "Taken");
    }

    public static void NothingWithoutAStandingUser()
    {
        var head = new Pose(new Vector3(0f, 0.5f, 0f), Quaternion.Identity);
        Check.That(TrackerClassifier.Classify(new[] { new Vector3(0f, 0.2f, 0f) }, head, default, default)[0] == null, "Lying");
    }
}
