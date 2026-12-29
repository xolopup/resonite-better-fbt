namespace BetterFbt.Mod.Tests;

public static class CalibrationViewTests
{
    private static readonly Vector3 Eyes = new(0f, 1.6f, 0f);

    private static TrackerState At(float x, float y, float z) => new(new Pose(new Vector3(x, y, z), Quaternion.Identity));

    public static void EveryTrackerSaysWhatItWillBe()
    {
        var foot = At(-0.1f, 0.07f, 0f);
        MarkerLabel? Label(TrackerState t, BodyPart? part) => MarkerLabel.Create(t, part, Eyes);
        Check.That(Label(foot, BodyPart.LeftFoot) == new MarkerLabel("Left foot", MarkerColor.Used), "Used");
        Check.That(Label(foot, null) is { Color: MarkerColor.NotOnBody }, "Not on the body");
        Check.That(Label(foot with { SwitchedOn = false }, null) == new MarkerLabel("Switched off", MarkerColor.Off), "Switched off");
        Check.That(Label(foot with { Tracking = false }, null) == new MarkerLabel("Not tracking", MarkerColor.Off), "Not tracking");
        Check.That(Label(At(1.165f, 9002.629f, 0.863f), null) == null, "Kilometres away");
        Check.That(Label(At(float.NaN, 0f, 0f), null) == null, "No usable position");
    }

    public static void BodyPartsHaveReadableNames()
    {
        var names = BodyParts.All.Select(p => p.Name()).ToArray();
        Check.That(names.Distinct().Count() == names.Length, "All differ");
        foreach (var (part, name) in BodyParts.All.Zip(names))
            Check.That(name.Replace(" ", "").Equals(part.ToString(), StringComparison.OrdinalIgnoreCase)
                && name[1..] == name[1..].ToLowerInvariant(), name);
    }

    public static void StatusLine()
    {
        Check.That(CalibrationText.Status(0.5f, "Problem.", false, null) == "Stand up straight.", "Sitting on the floor");
        Check.That(CalibrationText.Status(1.6f, "Problem.", false, 3f) == "Problem.", "A problem");
        Check.That(CalibrationText.Status(1.6f, null, false, null).EndsWith("then pull both triggers."), "Both");
        Check.That(CalibrationText.Status(1.6f, null, true, 2.1f).EndsWith("then pull a trigger (3 s)."), "One, or wait");
        Check.That(CalibrationText.Done(3, false) == "Done: 3 trackers.", "Three");
        Check.That(CalibrationText.Done(1, false) == "Done: 1 tracker.", "One");
        Check.That(CalibrationText.Done(3, true).Contains("T-pose"), "Arms not out");
    }

    public static void ChoicesHaveReadableNames()
    {
        Check.That(CalibrationText.Choice<LockMode>(null) == "Same as settings", "No choice");
        foreach (var name in Enum.GetValues<ScaleMode>().Select(m => CalibrationText.Choice<ScaleMode>(m))
                     .Concat(Enum.GetValues<LockMode>().Select(m => CalibrationText.Choice<LockMode>(m))))
            Check.That(name[1..] == name[1..].ToLowerInvariant(), name);
    }

    public static void AProblemAtTheTriggersAllowsAnotherTry()
    {
        var gate = new TriggerGate(false, 0f);
        gate.Update(false, false, 0.1f);
        Check.That(gate.Update(true, true, 0.1f), "First try");
        gate.Restart();
        Check.That(!gate.Update(true, true, 0.1f), "Still held");
        Check.That(!gate.Update(false, false, 0.1f) && gate.Update(true, true, 0.1f), "Second try");

        var timer = new TriggerGate(false, 0.25f);
        for (var i = 0; i < 3; i++)
            timer.Update(false, false, 0.1f);
        timer.Restart();
        Check.Near(0.25f, timer.Remaining!.Value, 1e-5f, "The countdown starts again");
        Check.That(!timer.Update(false, false, 0.1f), "Not finished at once");
    }

    public static void ATriggerOnAButtonDoesNotFinish()
    {
        var gate = new TriggerGate(true, 5f);
        gate.Update(false, false, 0.1f);
        gate.Disarm();
        Check.That(!gate.Update(true, false, 0.1f) && !gate.Update(true, false, 0.1f), "Held since the button");
        Check.Near(4.7f, gate.Remaining!.Value, 1e-4f, "The countdown goes on");
        Check.That(!gate.Update(false, false, 0.1f) && gate.Update(true, false, 0.1f), "Pulled again");
    }

    private static Quaternion Pitch(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180f);

    public static void ThePanelStaysUntilTheUserTurnsAway()
    {
        var follow = new LazyFollow(1f, 0.2f);
        var start = follow.Update(new Pose(Eyes, Quaternion.Identity), 0.01f);
        Check.Near(new Pose(new Vector3(0f, 1.4f, 1f), Quaternion.Identity), start, 1e-5f, "In front");
        Check.Near(start, follow.Update(new Pose(Eyes, Pitch(75f)), 1f), 1e-5f, "Looking down at the feet");
        Check.Near(start, follow.Update(new Pose(Eyes + new Vector3(0.2f, 0f, 0.1f), Make.Yaw(10f)), 1f), 1e-5f, "Small move");

        var turned = new Pose(Eyes, Make.Yaw(170f));
        var panel = start;
        for (var i = 0; i < 300; i++)
        {
            var next = follow.Update(turned, 0.01f);
            Check.That(Vector3.Distance(next.Position, panel.Position) < 0.2f, "No jump");
            Check.That(Vector3.Distance(next.Position, Eyes) > 0.9f, "Not through the head");
            panel = next;
        }
        Check.Near(turned.Point(new Vector3(0f, -0.2f, 1f)), panel.Position, 0.04f, "In front again");
        Check.Near(panel, follow.Update(turned with { Rotation = Make.Yaw(150f) }, 1f), 1e-5f, "Stays again");
    }
}
