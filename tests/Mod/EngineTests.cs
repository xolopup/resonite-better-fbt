using System.Reflection;
using System.Runtime.CompilerServices;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.FinalIK;
using HarmonyLib;

namespace BetterFbt.Mod.Tests;

/// <summary>Against the installed game DLLs. No engine and no world is created.</summary>
public static class EngineTests
{
    private static readonly Harmony Harmony = new("resonite-better-fbt.tests");
    private static bool _patched;

    /// <summary>Really applies every patch, and fails when a target is missing or its parameters changed.</summary>
    public static void EveryPatchAppliesToTheInstalledGame()
    {
        Patch();
        var declared = typeof(ModPatches).Assembly.GetTypes().Where(t => t.GetCustomAttributes<HarmonyPatch>().Any()).ToArray();
        Check.That(declared.Length > 0 && declared.ToHashSet().SetEquals(ModPatches.All), "Every patch class is in the list");
        foreach (var type in ModPatches.All)
        {
            var used = Harmony.GetPatchedMethods().Any(m => Harmony.GetPatchInfo(m) is { } info
                && info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers).Any(p => p.PatchMethod.DeclaringType == type));
            Check.That(used, $"{type.Name} patched nothing");
        }
        Console.WriteLine($"      game version {typeof(Engine).Assembly.GetName().Version}, {Harmony.GetPatchedMethods().Count()} methods patched");
    }

    private static void Patch()
    {
        if (_patched)
            return;
        Startup.AddSettings(new NoLoader());
        foreach (var type in ModPatches.All)
        {
            var methods = Harmony.CreateClassProcessor(type).Patch();
            Check.That(methods is { Count: > 0 }, $"{type.Name} has no target");
        }
        _patched = true;
    }

    /// <summary>Private members that are found by name when the mod is used, not when it is compiled.</summary>
    public static void PrivateMembersExist()
    {
        foreach (var type in typeof(ModPatches).Assembly.GetTypes().Where(t => !t.ContainsGenericParameters && t.Namespace == "BetterFbt.Mod"))
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
    }

    public static void BoneOrderIsTheEnginesOrder()
    {
        var references = typeof(IKSolverVR.References).GetFields().Where(f => f.FieldType == typeof(SyncRef<Slot>))
            .Select(f => f.Name).ToArray();
        Check.That(references.Length == AvatarRig.BoneCount && AvatarRig.BoneOfIndex.Length == references.Length, "Number of bones");
        for (var i = 1; i < references.Length; i++)
        {
            var name = references[i].Replace("pelvis", "Hips").Replace("Forearm", "LowerArm").Replace("Thigh", "UpperLeg").Replace("Calf", "LowerLeg");
            Check.That(string.Equals(name, AvatarRig.BoneOfIndex[i].ToString(), StringComparison.OrdinalIgnoreCase),
                $"Index {i}: {references[i]} is not {AvatarRig.BoneOfIndex[i]}");
        }
    }

    public static void EngineMathAgreesWithOurs()
    {
        var r = new Random(20);
        for (var n = 0; n < 100; n++)
        {
            Quaternion a = Make.Rotation(r), b = Make.Rotation(r);
            var v = Make.Vector(r, 1f);
            Check.Near(Quaternion.Normalize(a * b), (a.ToEngine() * b.ToEngine()).ToNumerics(), 1e-5f, "a * b");
            Check.Near(Vector3.Transform(v, a), (a.ToEngine() * v.ToEngine()).ToNumerics(), 1e-5f, "a * v");
        }
    }

    private delegate void BendCall(IKSolverVR.Spine spine, Span<IKSolverVR.VirtualBone> bones, int first, int last,
        in floatQ target, in floatQ offset, float clamp, bool uniform, float weight);

    /// <summary>
    /// Runs the game's own method, first as it is and then with the patch: stock turns only the last bone, the fix
    /// turns all of them, and both end at the target.
    /// </summary>
    public static void SpineBendInTheRealSolver()
    {
        Patch();
        var method = AccessTools.GetDeclaredMethods(typeof(IKSolverVR.Spine)).Single(m => m.Name == "Bend" && m.GetParameters().Length == 8);
        var bend = method.CreateDelegate<BendCall>();
        var target = floatQ.Euler(40f, 25f, 10f);

        float[] Run(bool fix, float pelvisWeight)
        {
            var spine = (IKSolverVR.Spine)RuntimeHelpers.GetUninitializedObject(typeof(IKSolverVR.Spine));
            var weight = (Sync<float>)RuntimeHelpers.GetUninitializedObject(typeof(Sync<float>));
            AccessTools.Field(typeof(Sync<float>), "_value").SetValue(weight, pelvisWeight);
            AccessTools.Field(typeof(IKSolverVR.Spine), "PelvisRotationWeight").SetValue(spine, weight);
            var bones = new IKSolverVR.VirtualBone[5];
            for (var i = 0; i < bones.Length; i++)
                bones[i].Read(new float3(0f, i * 0.1f, 0f), floatQ.Identity);
            SolveContext.Begin(fix ? (VRIKAvatar)RuntimeHelpers.GetUninitializedObject(typeof(VRIKAvatar)) : null, own: true);
            try { bend(spine, bones, 0, 2, in target, floatQ.Identity, 0f, false, 1f); }
            finally { SolveContext.End(); }
            Check.Near(target.ToNumerics(), bones[2].solverRotation.ToNumerics(), 1e-3f, "Chest reaches its target");
            Check.Near(target.ToNumerics(), bones[4].solverRotation.ToNumerics(), 1e-3f, "Head follows");
            return bones.Select(b => MathX.Angle(floatQ.Identity, b.solverRotation)).ToArray();
        }

        var stock = Run(fix: false, 0f);
        Check.Near(0f, stock[0] + stock[1], 0.05f, "Stock leaves hips and spine straight");
        var free = Run(fix: true, 0f);
        Check.That(free[0] > 3f && free[1] > free[0] + 3f && free[2] > free[1] + 3f, $"Spread: {string.Join(", ", free)}");
        var tracked = Run(fix: true, 1f);
        Check.Near(0f, tracked[0], 0.05f, "Tracked hips are left alone");
        Check.That(tracked[1] > 5f && tracked[2] > tracked[1] + 5f, $"Spread: {string.Join(", ", tracked)}");
        string Show(float[] bones) => $"hips {bones[0]:F1}, spine {bones[1]:F1}, chest {bones[2]:F1} deg";
        Console.WriteLine($"      stock: {Show(stock)}\n      fixed: {Show(free)}\n      fixed, hips tracked: {Show(tracked)}");
    }

    /// <summary>The engine bends the elbow to the side that our bend axis means.</summary>
    public static void ElbowGoesToItsTargetInTheRealSolver()
    {
        var bones = new IKSolverVR.VirtualBone[4];
        for (var i = 0; i < 4; i++)
            bones[i].Read(new float3(i == 0 ? 0f : 0.15f + (i - 1) * 0.3f, 0f, 0f), floatQ.Identity);
        IKSolverVR.VirtualBone.PreSolve(bones);
        var hand = new float3(0.55f, 0.1f, 0.1f);
        var elbow = new Vector3(0.3f, -0.25f, 0f);
        var normal = ElbowShoulder.BendNormal(new Vector3(0.15f, 0f, 0f), elbow, hand.ToNumerics())!.Value;
        IKSolverVR.VirtualBone.SolveTrigonometric(bones, 1, 2, 3, hand, normal.ToEngine(), 1f);
        Check.Near(hand.ToNumerics(), bones[3].solverPosition.ToNumerics(), 1e-3f, "Hand");
        Check.That(bones[2].solverPosition.y < -0.1f, $"Elbow is below, at {bones[2].solverPosition}");
    }

    /// <summary>
    /// The laser remembers what it points at in synced fields. Only this kind may point at something local; any other
    /// would throw, and the buttons of the calibration panel could not be pressed.
    /// </summary>
    public static void TheLaserAcceptsLocalPanels()
    {
        foreach (var name in new[] { "_lastHit", "_lastInteractionTarget", "_lastInteractionModifier" })
            Check.That(AccessTools.Field(typeof(InteractionLaser), name)?.FieldType is { IsGenericType: true } type
                && type.GetGenericTypeDefinition() == typeof(AutoSyncRef<>), name);
    }

    /// <summary>The stock calibrator opens when ours is off or cannot start. The rest of the patch needs a running world.</summary>
    public static void TheStockCalibratorIsTheFallback()
    {
        Patch();
        var prefix = AccessTools.Method(typeof(OpenPatch), "Prefix").CreateDelegate<Func<FullBodyCalibrator, bool>>();
        var calibrator = (FullBodyCalibrator)RuntimeHelpers.GetUninitializedObject(typeof(FullBodyCalibrator));
        var failures = (HashSet<string>)AccessTools.Field(typeof(Guard), "Logged").GetValue(null)!;
        try
        {
            ModSettings.UseModCalibration.Value = false;
            Check.That(prefix(calibrator) && failures.Count == 0, "Setting off: ours is not even tried");
        }
        finally { ModSettings.UseModCalibration.Value = true; }
        // It belongs to no world, so ours fails to start.
        Check.That(prefix(calibrator) && failures.Remove("Starting the calibration"), "Ours cannot start");
        Check.That(CalibrationSession.Active == null, "Nothing is left running");
    }

    public static void TheSolverIsConnected() =>
        Check.That(SolverFactory.Create() is HumanoidSolver, "The custom solver is connected");
}

/// <summary>Keeps the settings in memory.</summary>
internal sealed class NoLoader : IModLoader
{
    public void Info(string text) { }
    public void Warn(string text) { }
    public void Error(string text) { }
    public string ConfigFolder => throw new NotSupportedException("Tests save nothing");

    public Setting<T> Add<T>(SettingInfo<T> info)
    {
        var value = info.Default;
        return new(() => value, v => value = v);
    }
}
