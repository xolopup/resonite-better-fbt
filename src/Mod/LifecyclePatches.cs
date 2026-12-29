using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.FinalIK;
using HarmonyLib;

namespace BetterFbt.Mod;

/// <summary>
/// Every patch of the mod. Each class is applied on its own: when a game update removes one target, only that feature
/// is missing.
/// </summary>
internal static class ModPatches
{
    internal static readonly Type[] All =
    {
        typeof(SolvePatch), typeof(WornUpdatePatch), typeof(DequipPatch), typeof(SavePatch), typeof(DuplicatePatch),
        typeof(HipsPatch), typeof(SpineBendPatch), typeof(ElbowPatch), typeof(UserRootPatch), typeof(OpenPatch),
        typeof(StockMapPatch), typeof(StockAvatarPatch),
    };

    internal static void Apply(Harmony harmony)
    {
        var failed = new List<string>();
        foreach (var type in All)
            if (!Guard.Run($"Patch {type.Name}", () => harmony.CreateClassProcessor(type).Patch()))
                failed.Add(type.Name);
        // Without these, a streamed avatar could be saved or taken off without its stock IK.
        StreamingAllowed = !failed.Contains(nameof(SolvePatch)) && !failed.Contains(nameof(WornUpdatePatch))
            && !failed.Contains(nameof(DequipPatch)) && !failed.Contains(nameof(SavePatch)) && !failed.Contains(nameof(DuplicatePatch));
    }

    internal static bool StreamingAllowed { get; private set; }
}

/// <summary>The solve of any avatar, inside the VRIK's own update.</summary>
[HarmonyPatch(typeof(VRIK), "SolveIK_Internal")]
internal static class SolvePatch
{
    private static bool Prefix(VRIK __instance)
    {
        try
        {
            // The IK calls back into its avatar, which is how the avatar is known.
            var avatar = __instance.Solver.OnPreUpdate.Target?.Target as VRIKAvatar;
            var own = avatar != null && WornAvatar.IsOwn(avatar);
            SolveContext.Begin(avatar, own);
            return !own || WornAvatar.Find(avatar) is not { } worn || !worn.SolveInsteadOfStock();
        }
        catch (Exception e)
        {
            Guard.Fail("Streamed pose", e);
            Guard.Run("Streamed pose: release", () => WornAvatar.Find(SolveContext.Avatar)?.ReleaseAll());
            return true;
        }
    }

    private static void Postfix(bool __runOriginal)
    {
        if (!__runOriginal || SolveContext.Avatar is not { } avatar || !WornAvatar.IsOwn(avatar))
            return;
        try { WornAvatar.Find(avatar)?.SolveAfterStock(); }
        catch (Exception e) { Guard.Fail("The custom pose", e); }
    }

    private static void Finalizer() => SolveContext.End();
}

/// <summary>Runs every frame right before the wearer's own solve.</summary>
[HarmonyPatch(typeof(VRIKAvatar), nameof(VRIKAvatar.BeforeInputUpdate))]
internal static class WornUpdatePatch
{
    private static void Prefix(VRIKAvatar __instance)
    {
        try
        {
            if (WornAvatar.IsOwn(__instance))
                WornAvatar.GetOrCreate(__instance).Tick();
        }
        catch (Exception e)
        {
            Guard.Fail("Avatar update", e);
        }
    }
}

[HarmonyPatch(typeof(VRIKAvatar), nameof(VRIKAvatar.OnDequip))]
internal static class DequipPatch
{
    private static void Prefix(VRIKAvatar __instance) =>
        Guard.Run("Dequip", () => WornAvatar.Find(__instance)?.Dequipped());
}

/// <summary>Saving an avatar while it is worn.</summary>
[HarmonyPatch(typeof(Slot), nameof(Slot.SaveObject))]
internal static class SavePatch
{
    internal static void Prefix(Slot __instance) => Guard.Run("Before saving or copying", () =>
    {
        if (WornAvatar.Current(__instance.World) is { } worn
            && (worn.Rig.Avatar.Slot.IsChildOf(__instance, includeSelf: true) || __instance.IsChildOf(worn.Rig.Avatar.Slot)))
            worn.ReleaseAll();
    });
}

[HarmonyPatch(typeof(Slot), nameof(Slot.Duplicate))]
internal static class DuplicatePatch
{
    private static void Prefix(Slot __instance) => SavePatch.Prefix(__instance);
}

/// <summary>After all trackers of this frame are read, before the avatar takes over the hips pose.</summary>
[HarmonyPatch(typeof(AvatarPoseNode), nameof(AvatarPoseNode.BeforeInputUpdate))]
internal static class HipsPatch
{
    private static void Prefix(AvatarPoseNode __instance)
    {
        if (__instance.Node.Value != Renderite.Shared.BodyNode.Hips || !__instance.IsUnderLocalUser || !__instance.IsEquipped)
            return;
        try { WornAvatar.Current(__instance.World)?.CorrectHips(__instance); }
        catch (Exception e) { Guard.Fail("Lock mode", e); }
    }
}

[HarmonyPatch(typeof(UserRoot), "OnCommonUpdate")]
internal static class UserRootPatch
{
    private static void Postfix(UserRoot __instance)
    {
        if (__instance.ActiveUser != __instance.LocalUser || __instance.World.IsUserspace())
            return;
        try
        {
            WornAvatar.ReleaseLost(__instance.World);
            CalibrationSession.UpdateActive(__instance.World);
        }
        catch (Exception e)
        {
            Guard.Fail("Calibration", e);
        }
    }
}

/// <summary>
/// Runs only for the user who opens the stock calibrator: our calibration starts instead. The stock one opens as usual
/// when ours cannot start.
/// </summary>
[HarmonyPatch(typeof(FullBodyCalibrator), "OnAttach")]
internal static class OpenPatch
{
    private static bool Prefix(FullBodyCalibrator __instance)
    {
        if (!ModSettings.UseModCalibration.Value
            || !Guard.Run("Starting the calibration", () => CalibrationSession.Toggle(__instance.World)))
            return true;
        // Not right away: the caller still places the slot.
        var slot = __instance.Slot;
        Guard.Run("Removing the stock calibrator", () => slot.RunInUpdates(1, () => slot.Destroy()));
        return false;
    }
}

/// <summary>The stock calibrator mapped the trackers anew: our offsets do not fit them.</summary>
[HarmonyPatch(typeof(FullBodyCalibrator), "MapTrackers")]
internal static class StockMapPatch
{
    private static void Postfix(FullBodyCalibrator __instance) => Guard.Run("After the stock calibration", () =>
    {
        if (__instance.TargetUser.Target == __instance.LocalUser)
            WornAvatar.Current(__instance.World)?.RecheckSoon();
    });
}

/// <summary>The user fits this avatar by hand in the stock calibrator: keep that.</summary>
[HarmonyPatch(typeof(FullBodyCalibrator), "CalibrateAvatar")]
internal static class StockAvatarPatch
{
    private static void Prefix(FullBodyCalibrator __instance) => Guard.Run("Before the stock avatar calibration", () =>
    {
        if (__instance.TargetUser.Target == __instance.LocalUser)
            WornAvatar.Current(__instance.World)?.MarkManuallyCalibrated();
    });
}
