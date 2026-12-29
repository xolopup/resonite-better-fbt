using System.Reflection;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.FinalIK;
using HarmonyLib;

namespace BetterFbt.Mod;

/// <summary>
/// The bend from the hips to the chest. Stock divides whole numbers here, so the last bone gets the whole rotation.
/// </summary>
[HarmonyPatch]
internal static class SpineBendPatch
{
    private static MethodBase TargetMethod() => AccessTools.GetDeclaredMethods(typeof(IKSolverVR.Spine))
        .Single(m => m.Name == "Bend" && m.GetParameters().Any(p => p.Name == "rotationOffset"));

    private static bool Prefix(IKSolverVR.Spine __instance, Span<IKSolverVR.VirtualBone> bones, int firstIndex, int lastIndex,
        ref floatQ targetRotation, ref floatQ rotationOffset, float clampWeight, bool uniformWeight, float w)
    {
        if (!SolveContext.Active || uniformWeight)
            return true;
        try
        {
            // Called once for the chest that follows the head, then once more when there is a chest target.
            var target = targetRotation;
            var chestTracker = ++SolveContext.SpineBends == 2;
            var chestTurned = chestTracker && ModSettings.FixChest.Value && ChestRotation(ref target);
            if (!ModSettings.FixSpine.Value && !chestTurned)
                return true;
            var count = lastIndex + 1 - firstIndex;
            if (!(w > 0f) || bones.Length == 0 || count < 1)
                return true;

            var bend = QuaTools.ClampRotation(floatQ.FromToRotation(bones[lastIndex].solverRotation, target), clampWeight, 2);
            // What stock gives its last bone, which gets everything.
            var total = MathX.Slerp(rotationOffset, bend, w).ToNumerics();

            Span<float> shares = stackalloc float[count];
            if (ModSettings.FixSpine.Value)
                SpineBend.Shares(shares, firstWeight: 1f - __instance.PelvisRotationWeight.Value);
            else
            {
                shares.Clear();
                shares[^1] = 1f;
            }
            for (var i = 0; i < count; i++)
                if (shares[i] > 0f)
                    IKSolverVR.VirtualBone.RotateAroundPoint(bones, firstIndex + i, in bones[firstIndex + i].solverPosition,
                        SpineBend.Step(total, shares[i]).ToEngine());
            return false;
        }
        catch (Exception e)
        {
            Guard.Fail("Spine bend fix", e);
            return true;
        }
    }

    /// <summary>The rotation of the chest target, when it has one.</summary>
    private static bool ChestRotation(ref floatQ target)
    {
        var avatar = SolveContext.Avatar!;
        if (avatar.ChestProxy is not { } proxy || !avatar.ChestNode.IsTrackingAndActive)
            return false;
        // Stock leaves this rotation at zero; only our calibration sets it. That is also how it is known for others.
        var own = WornAvatar.Find(avatar);
        if (own != null ? !own.HasChestRotation : MathX.Angle(floatQ.Identity, proxy.LocalRotation) < 1f)
            return false;
        target = avatar.IK.Target.Solver.GetSimulationSpace().GlobalRotationToLocal(proxy.GlobalRotation);
        return true;
    }
}

/// <summary>After the stock arm: turns the shoulder towards a tracked elbow, then bends the arm again.</summary>
[HarmonyPatch(typeof(IKSolverVR.Arm), nameof(IKSolverVR.Arm.Solve))]
internal static class ElbowPatch
{
    private static readonly AccessTools.FieldRef<IKSolverVR, IKSolverVR.VirtualBone[]> Bones =
        AccessTools.FieldRefAccess<IKSolverVR, IKSolverVR.VirtualBone[]>("bones");

    private static void Postfix(IKSolverVR.Arm __instance)
    {
        // Four bones: with a shoulder.
        if (!SolveContext.Active || !ModSettings.FixElbow.Value || __instance.BonesCount != 4 || !(__instance.BendGoalWeight.Value > 0f))
            return;
        try
        {
            var solver = __instance.Solver;
            var bones = Bones(solver).AsSpan(__instance.BonesOffset, 4);
            float3 goal = __instance.BendGoalPosition.Value;
            var elbow = solver.GetOffsetSpace().LocalPointToSpace(in goal, solver.GetSimulationSpace()).ToNumerics();
            var weight = __instance.BendGoalWeight.Value * __instance.PositionWeight.Value;
            var length = MathX.Distance(in bones[1].solverPosition, in bones[2].solverPosition);
            var turn = ElbowShoulder.Rotation(bones[0].solverPosition.ToNumerics(), bones[1].solverPosition.ToNumerics(),
                elbow, length, weight).ToEngine();
            var hand = __instance.position;
            var newArm = bones[0].solverPosition + turn * (bones[1].solverPosition - bones[0].solverPosition);
            if (ElbowShoulder.BendNormal(newArm.ToNumerics(), elbow, hand.ToNumerics()) is not { } normal || turn.IsNaN)
                return;
            IKSolverVR.VirtualBone.RotateAroundPoint(bones, 0, in bones[0].solverPosition, in turn);
            IKSolverVR.VirtualBone.SolveTrigonometric(bones, 1, 2, 3, hand, normal.ToEngine(), weight);
            if (__instance.RotationWeight.Value >= 1f)
                bones[3].solverRotation = __instance.rotation;
        }
        catch (Exception e)
        {
            Guard.Fail("Elbow fix", e);
        }
    }
}
