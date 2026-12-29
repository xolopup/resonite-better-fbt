namespace BetterFbt.Mod.Tests;

public static class HelperTests
{
    private static UserCapture Capture() => new()
    {
        HeadHeight = 1.62f, ArmSpan = 1.4f, Head = new Pose(new Vector3(0f, 1.62f, 0f), Make.Yaw(3f)),
        Nodes = { [BodyPart.Hips] = new Pose(new Vector3(0f, 0.9f, 0f), Quaternion.Identity) },
        Mapping =
        {
            new TrackerMapping("A", BodyPart.Hips, new Vector3(0f, 0.1f, 0f), Make.Yaw(20f)),
            new TrackerMapping("B", BodyPart.LeftFoot, Vector3.Zero, Quaternion.Identity),
        },
    };

    public static void MappingChanges()
    {
        var c = Capture();
        TrackerMapping a = c.Mapping[0], b = c.Mapping[1];
        Check.That(c.Matches(new[] { b, a }), "Same, other order");
        Check.That(c.Matches(new[] { a }), "One tracker is off");
        Check.That(!c.Matches(Array.Empty<TrackerMapping>()), "No trackers");
        Check.That(!c.Matches(new[] { a, b with { Part = BodyPart.RightFoot } }), "Other body part");
        Check.That(!c.Matches(new[] { a, b with { Position = new Vector3(0.01f, 0f, 0f) } }), "Other position");
        Check.That(!c.Matches(new[] { a with { Rotation = Make.Yaw(22f) }, b }), "Other rotation");
        Check.That(c.Matches(new[] { a with { Rotation = -a.Rotation } }), "Same rotation, other sign");
        Check.That(!c.Matches(new[] { a, b, new TrackerMapping("C", BodyPart.Chest, default, Quaternion.Identity) }), "New tracker");
    }

    public static void CaptureSurvivesTheDisk()
    {
        var c = Capture();
        var back = UserCapture.Load(c.Save())!;
        Check.That(back.Id == c.Id && back.HeadHeight == c.HeadHeight && back.ArmSpan == c.ArmSpan, "Values");
        Check.That(back.Head == c.Head && back.Nodes[BodyPart.Hips] == c.Nodes[BodyPart.Hips], "Poses");
        Check.That(back.Matches(c.Mapping), "Mapping");
        foreach (var bad in new[] { "", "{", "null", "[]", "{}", c.Save().Replace("\"Version\": 1", "\"Version\": 99"), c.Save()[..^20] })
            Check.That(UserCapture.Load(bad) == null, $"Damaged file: {bad[..Math.Min(20, bad.Length)]}");
    }

    public static void AvatarKeysDoNotCollide()
    {
        string[][] different =
        {
            new[] { "ab", "c" }, new[] { "a", "bc" }, new[] { "abc" }, new[] { "abc", "" }, new[] { "abc", null! }, new[] { "", "abc" },
            new[] { "c", "ab" }, new[] { "1:a", "b" }, new[] { "1", ":a", "b" }, new[] { "a1:b" }, new[] { "a", "b" },
            new[] { "2", "abcdefghij" }, new[] { "10abcdefghij" }, // equal when the lengths have no separator
        };
        var keys = different.Select(AvatarKey.Create).ToArray();
        Check.That(keys.Distinct().Count() == keys.Length, "All keys differ");
        Check.That(AvatarKey.Create(new[] { "ab", "c" }) == keys[0], "Stable");
        Check.That(AvatarKey.Number(0.12341f) == AvatarKey.Number(0.12339f), "Tiny differences do not count");
    }

    public static void OverridesPerAvatar()
    {
        var o = new AvatarOverrides();
        o.Set("x", new AvatarOverride { Lock = LockMode.Both });
        o.Set("y", new AvatarOverride { Scale = ScaleMode.ArmSpan });
        o = AvatarOverrides.Load(o.Save());
        Check.That(o.Find("x") is { Lock: LockMode.Both, Scale: null } && o.Find("y") is { Lock: null, Scale: ScaleMode.ArmSpan }, "Kept apart");
        o.Set("x", new AvatarOverride());
        Check.That(o.Find("x") == null && AvatarOverrides.Load("broken").Find("y") == null, "Removed");
        LockMode? mode = null;
        var seen = new List<LockMode?>();
        do seen.Add(mode = AvatarOverrides.Next(mode)); while (mode != null && seen.Count < 10);
        Check.That(seen.SequenceEqual(new LockMode?[] { LockMode.Hip, LockMode.Head, LockMode.Both, null }), "Cycle");
    }

    public static void TriggersMustBeReleasedFirst()
    {
        var both = new TriggerGate(false, 0f);
        Check.That(!both.Update(true, true, 0.1f), "Still held from the button press");
        Check.That(!both.Update(false, false, 0.1f) && !both.Update(true, false, 0.1f), "One is not enough");
        Check.That(both.Update(true, true, 0.1f), "Both");
        var one = new TriggerGate(true, 0f);
        one.Update(false, false, 0.1f);
        Check.That(one.Update(false, true, 0.1f), "One");
        var timer = new TriggerGate(false, 0.25f);
        Check.That(!timer.Update(false, false, 0.1f) && !timer.Update(false, false, 0.1f) && timer.Update(false, false, 0.1f), "Countdown");
    }

    public static void ShortTrackingGapsAreBridged()
    {
        var fade = new ActivityFade(1f, 0.2f);
        Check.Near(0.5f, fade.Update(true, 0.1f), 1e-5f, "Fades in");
        Check.Near(1f, fade.Update(true, 0.1f), 1e-5f, "In");
        for (var i = 0; i < 9; i++)
            Check.Near(1f, fade.Update(false, 0.1f), 1e-5f, "Short gap");
        fade.Update(false, 0.2f);
        fade.Update(false, 0.2f);
        Check.Near(0f, fade.Weight, 1e-5f, "Long gap");
        Check.Near(0f, fade.Update(false, 0.1f), 1e-5f, "Stays off");
    }

    public static void HeldValuesComeBack()
    {
        var value = 30f;
        var sets = 0;
        var held = new HeldValue<float>(() => value, v => { value = v; sets++; }, 0f);
        held.Hold();
        held.Hold();
        Check.That(value == 0f && sets == 1, "Held, and written once");
        value = 45f; // changed by the user meanwhile
        held.Hold();
        Check.That(value == 0f, "Still held");
        held.Release();
        held.Release();
        Check.That(value == 45f && sets == 3, "The user's new value is back");
        held.Hold();
        value = 10f;
        held.Release();
        Check.That(value == 10f, "Somebody else's value is not overwritten");
    }

    public static void UndoRunsBackwardsAndPastFailures()
    {
        var log = new List<int>();
        var undo = new UndoLog();
        undo.Add(() => log.Add(1));
        undo.Add(() => throw new InvalidOperationException());
        undo.Add(() => log.Add(3));
        var errors = 0;
        undo.Rollback(_ => errors++);
        undo.Rollback(_ => errors++);
        Check.That(log.SequenceEqual(new[] { 3, 1 }) && errors == 1, "Order");
        undo.Add(() => log.Add(4));
        undo.Commit();
        undo.Rollback(_ => errors++);
        Check.That(log.Count == 2, "Nothing after a commit");
    }
}
