namespace BetterFbt.Mod;

public enum FixScope { OwnAvatar, Everyone }

public enum ShowToOthers { Local, Streamed }

internal static class ModSettings
{
    internal static Setting<bool> UseModCalibration = null!, ReuseCapture = null!, OneTrigger = null!;
    internal static Setting<float> Countdown = null!, ScaleBlend = null!;
    internal static Setting<ScaleMode> Scale = null!;
    internal static Setting<LockMode> Lock = null!;
    internal static Setting<bool> FixSpine = null!, FixChest = null!, FixElbow = null!;
    internal static Setting<FixScope> Scope = null!;
    internal static Setting<bool> NoChestByHands = null!, NoWalkAnimation = null!;
    internal static Setting<bool> UseSolver = null!;
    internal static Setting<ShowToOthers> Show = null!;
    internal static Setting<float> ShoulderWeight = null!, SpineCurveKeep = null!, SoftReach = null!,
        TwistSpread = null!, ElbowAngle = null!, KneeAngle = null!;

    internal static void Bind(IModLoader loader)
    {
        Setting<T> Add<T>(string section, string key, T value, string text, (float, float)? range = null) =>
            loader.Add(new SettingInfo<T>(section, key, value, text, range));

        const string calibration = "Calibration", locks = "Hips and head", fixes = "Stock IK fixes",
            active = "While full body is active", solver = "Custom solver";

        UseModCalibration = Add(calibration, "Use the mod calibration", true,
            "Opening the full body calibrator starts the mod's calibration, where you stand inside your avatar. Off: the game's own calibrator opens.");
        ReuseCapture = Add(calibration, "Use calibration for every avatar", true,
            "Fits every avatar you put on to your last calibration, without calibrating again.");
        OneTrigger = Add(calibration, "One trigger is enough", false,
            "Finish the calibration with either trigger instead of both.");
        Countdown = Add(calibration, "Countdown", 0f,
            "Finish the calibration by itself after this many seconds. 0 turns it off.", (0f, 30f));
        Scale = Add(calibration, "Avatar scale", ScaleMode.Height,
            "Fit the avatar to your height, to your arm span, or to a mix of both. Arm span needs a T-pose while calibrating.");
        ScaleBlend = Add(calibration, "Arm span share", 0.5f,
            "For the mix: 0 is height only, 1 is arm span only.", (0f, 1f));

        Lock = Add(locks, "Lock mode", LockMode.Head,
            "Which one is exact when your body and the avatar do not match. Hip: stock behaviour. Head: the hips move so that the spine keeps its length. Both: the hips only move when the head is out of reach.");

        FixSpine = Add(fixes, "Bend the whole spine", true,
            "Spread the bend over the spine instead of putting all of it into the chest.");
        FixChest = Add(fixes, "Full chest tracker rotation", true,
            "Also follow the sideways lean of a chest tracker.");
        FixElbow = Add(fixes, "Elbow trackers move the shoulder", true,
            "Turn the shoulder towards a tracked elbow.");
        Scope = Add(fixes, "Apply to", FixScope.OwnAvatar,
            "Only you see these fixes. Everyone: you also see them on other people's avatars.");

        NoChestByHands = Add(active, "Hands do not turn the chest", true,
            "Stops the hands from turning the chest while your hips and feet are tracked.");
        NoWalkAnimation = Add(active, "No walk animation on tracked feet", true,
            "Tracked feet always follow the trackers, also while you move with the thumbstick.");

        UseSolver = Add(solver, "Use the custom solver", true,
            "Replaces the stock IK of your own avatar while your hips and feet are tracked.");
        Show = Add(solver, "Show to others", ShowToOthers.Local,
            "Local: only you see it. Streamed (experimental, not tested in VR): everyone sees it, also without the mod.");
        ShoulderWeight = Add(solver, "Shoulder movement", 1f, "How much the shoulders move with the arms.", (0f, 1f));
        SpineCurveKeep = Add(solver, "Keep spine curve", 1f, "How much of the avatar's own spine curve is kept.", (0f, 1f));
        SoftReach = Add(solver, "Soft reach", 1f, "Slows down knees and elbows near full stretch so they do not pop.", (0f, 1f));
        TwistSpread = Add(solver, "Twist spread", 1f, "How much of the hand's twist goes into the arm.", (0f, 1f));
        ElbowAngle = Add(solver, "Elbow angle", 0f, "Turns untracked elbows, in degrees.", (-90f, 90f));
        KneeAngle = Add(solver, "Knee angle", 0f, "Turns untracked knees, in degrees.", (-90f, 90f));
    }

    internal static void CopyTo(SolverSettings s, LockMode lockMode)
    {
        s.LockMode = lockMode;
        s.ShoulderWeight = ShoulderWeight.Value;
        s.SpineCurveKeep = SpineCurveKeep.Value;
        s.SoftReach = SoftReach.Value;
        s.TwistSpread = TwistSpread.Value;
        s.ElbowAngleOffset = ElbowAngle.Value;
        s.KneeAngleOffset = KneeAngle.Value;
    }
}
