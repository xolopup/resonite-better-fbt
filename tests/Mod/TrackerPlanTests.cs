namespace BetterFbt.Mod.Tests;

public static class TrackerPlanTests
{
    // The layout of a real bug report, with made-up numbers: three worn trackers and one that reports a place far away.
    private static readonly Pose Head = new(new Vector3(0.1f, 1.6f, 0.5f), Quaternion.Normalize(new Quaternion(0.07f, -0.44f, 0.07f, 0.89f)));
    private static readonly Vector3 LeftHand = new(-0.22f, 0.83f, 0.23f), RightHand = new(0.25f, 0.86f, 0.62f);
    private static TrackerState At(float x, float y, float z) => new(new Pose(new Vector3(x, y, z), Quaternion.Identity));
    private static readonly TrackerState Lost = At(1.5f, 9000f, -1f), Hips = At(0.11f, 0.95f, 0.43f),
        Left = At(-0.16f, 0.07f, 0.24f), Right = At(0.19f, 0.07f, 0.52f);

    private static TrackerPlan Plan(params TrackerState[] trackers) => TrackerPlan.Create(trackers, Head, LeftHand, RightHand);

    public static void ARealSetOfTrackers()
    {
        var plan = Plan(Lost, Hips, Left, Right);
        Check.That(plan.Problem == null, plan.Problem ?? "");
        Check.That(plan.Parts.SequenceEqual(new BodyPart?[] { null, BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot }),
            string.Join(", ", plan.Parts));
    }

    public static void OneFootIsRefused()
    {
        Check.That(Plan(Hips, Right).Problem == "Left foot tracker not found.", "Only right");
        Check.That(Plan(Hips, Left, Right with { Tracking = false }).Problem == "Right foot tracker not found.", "Only left");
        Check.That(Plan(Hips).Problem == null, "Hips alone are fine");
        Check.That(Plan(Lost).Problem != null, "Nothing on the body");
    }

    public static void SwitchedOffTrackersAreNamedAsTheReason()
    {
        TrackerState Off(TrackerState t) => t with { SwitchedOn = false };
        var all = Plan(Off(Lost), Off(Hips), Off(Left), Off(Right));
        Check.That(all.Problem?.Contains("Use Trackers") == true && all.Parts.All(p => p == null), all.Problem ?? "no problem");
        Check.That(Plan(Hips, Left, Off(Right)).Problem?.Contains("Use Trackers") == true, "One foot off");
        Check.That(Plan(Off(Hips), Left, Right).Problem == null, "Hips off on purpose");
        Check.That(Plan(Off(Lost)).Problem == "No trackers found.", "Off, but also not on the body");
    }

    public static void ASavedCaptureWithOneFootIsNotUsed()
    {
        UserCapture Make(params BodyPart[] parts) => new()
        {
            HeadHeight = 1.7f, Head = PoseMath.Identity, Nodes = parts.ToDictionary(p => p, _ => PoseMath.Identity),
        };
        Check.That(UserCapture.Load(Make(BodyPart.Hips, BodyPart.RightFoot).Save()) == null, "One foot");
        Check.That(UserCapture.Load(Make(BodyPart.Hips, BodyPart.LeftFoot, BodyPart.RightFoot).Save()) != null, "Both feet");
    }
}
