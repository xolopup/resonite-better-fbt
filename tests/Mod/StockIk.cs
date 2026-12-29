using System.Reflection;
using System.Runtime.CompilerServices;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.FinalIK;
using HarmonyLib;

namespace BetterFbt.Mod.Tests;

/// <summary>
/// Runs the installed game's own <see cref="IKSolverVR"/> without a world. Every space is one and the same slot, for which
/// the game's conversions return their input. The only code of the game that is replaced is the check that a synced
/// field belongs to a running world; the IK itself is untouched.
/// </summary>
internal sealed class StockIk
{
    /// <summary>What a perfect stock calibration gives: the goals lie where the stock calibrator puts them.</summary>
    private const float ChestGoalForward = 0.25f, KneeGoalForward = 0.2f, DefaultKneeUp = 0.5f, DefaultKneeForward = 0.5f;

    private static readonly Bone[] Order =
    {
        Bone.Hips, Bone.Hips, Bone.Spine, Bone.Chest, Bone.Neck, Bone.Head,
        Bone.LeftShoulder, Bone.LeftUpperArm, Bone.LeftLowerArm, Bone.LeftHand,
        Bone.RightShoulder, Bone.RightUpperArm, Bone.RightLowerArm, Bone.RightHand,
        Bone.LeftUpperLeg, Bone.LeftLowerLeg, Bone.LeftFoot, Bone.LeftToes,
        Bone.RightUpperLeg, Bone.RightLowerLeg, Bone.RightFoot, Bone.RightToes,
    };

    private static bool _patched;
    private readonly IKSolverVR _ik = new();
    private readonly RestSkeleton _rest;
    private readonly float3[] _positions = new float3[22];
    private readonly floatQ[] _rotations = new floatQ[22];
    private readonly MethodInfo _read = AccessTools.Method(typeof(IKSolverVR), "Read");
    private readonly MethodInfo _solve = AccessTools.Method(typeof(IKSolverVR), "Solve");

    public StockIk(RestSkeleton rest)
    {
        AllowWorldlessFields();
        _rest = rest;
        Create(_ik);
        var slot = (Slot)RuntimeHelpers.GetUninitializedObject(typeof(Slot));
        SetTarget(_ik.SimulationSpace, slot);
        SetTarget(_ik.OffsetSpace, slot);
        var references = typeof(IKSolverVR.References).GetFields().Where(f => f.FieldType == typeof(SyncRef<Slot>)).ToArray();
        foreach (var field in references)
            SetTarget((SyncRef<Slot>)field.GetValue(_ik.BoneReferences)!, slot);

        // What VRIK works out from the bones when the avatar is made.
        foreach (var (arm, hand, lower) in new[] { (_ik.leftArm, Bone.LeftHand, Bone.LeftLowerArm), (_ik.rightArm, Bone.RightHand, Bone.RightLowerArm) })
        {
            var turn = Quaternion.Conjugate(Rest(hand).Rotation);
            arm.WristToPalmAxis.Value = Axis(Vector3.Transform(Rest(hand).Position - Rest(lower).Position, turn)).ToEngine();
            arm.PalmToThumbAxis.Value = Axis(Vector3.Transform(Vector3.UnitZ, turn)).ToEngine();
        }
        _ik.leftLeg.CalfBendNormal.Value = Vector3.Transform(Vector3.UnitX, Quaternion.Conjugate(Rest(Bone.LeftLowerLeg).Rotation)).ToEngine();
        _ik.rightLeg.CalfBendNormal.Value = Vector3.Transform(Vector3.UnitX, Quaternion.Conjugate(Rest(Bone.RightLowerLeg).Rotation)).ToEngine();
        AccessTools.Method(typeof(IKSolverVR), "DefaultAnimationCurves").Invoke(_ik, null);

        // Procedural steps are for avatars without foot trackers.
        AccessTools.Field(typeof(IKSolverVR.Locomotion), "footstepsInitialized").SetValue(_ik.locomotion, true);
        _ik.locomotion.Weight.Value = 0f;
        AccessTools.Field(typeof(IKSolverVR), "readPositions").SetValue(_ik, _positions);
        AccessTools.Field(typeof(IKSolverVR), "readRotations").SetValue(_ik, _rotations);
        _rotations[0] = floatQ.Identity;
        ReadRest();
        ((Sync<bool>)AccessTools.Field(typeof(IKSolver), "_initiated").GetValue(_ik)!).Value = true;
    }

    /// <summary>Global poses, index by <see cref="Bone"/>. Bone lengths may change: the stock arm stretches.</summary>
    public Pose[] Solve(in SolveTargets g, Pose leftToes, Pose rightToes)
    {
        var spine = _ik.spine;
        Set(spine.IKPositionHead, spine.IKRotationHead, g.Head);
        Set(_ik.leftArm.IKPosition, _ik.leftArm.IKRotation, g.LeftHand);
        Set(_ik.rightArm.IKPosition, _ik.rightArm.IKRotation, g.RightHand);
        Set(spine.IKPositionPelvis, spine.IKRotationPelvis, g.Hips!.Value);
        spine.PelvisPositionWeight.Value = spine.PelvisRotationWeight.Value = 1f;
        // The stock leg aims with the toes when the avatar has them.
        Set(_ik.leftLeg.IKPosition, _ik.leftLeg.IKRotation, leftToes);
        Set(_ik.rightLeg.IKPosition, _ik.rightLeg.IKRotation, rightToes);
        _ik.leftLeg.PositionWeight.Value = _ik.leftLeg.RotationWeight.Value = 1f;
        _ik.rightLeg.PositionWeight.Value = _ik.rightLeg.RotationWeight.Value = 1f;

        spine.ChestGoalWeight.Value = g.Chest is null ? 0f : 1f;
        if (g.Chest is { } chest)
            spine.GoalPositionChest.Value = Goal(chest, Bone.Chest, new Vector3(0f, 0f, ChestGoalForward));
        Knee(_ik.leftLeg, g.LeftKnee, Bone.LeftLowerLeg, g.LeftFoot!.Value, Bone.LeftFoot);
        Knee(_ik.rightLeg, g.RightKnee, Bone.RightLowerLeg, g.RightFoot!.Value, Bone.RightFoot);
        Elbow(_ik.leftArm, g.LeftElbow);
        Elbow(_ik.rightArm, g.RightElbow);

        // The root keeps its rotation from frame to frame; a few frames let it settle.
        for (var frame = 0; frame < 10; frame++)
        {
            ReadRest();
            _solve.Invoke(_ik, null);
            _rotations[0] = Solved<floatQ>("solvedRotations")[0];
        }
        _rotations[0] = floatQ.Identity;

        var result = new Pose[(int)Bone.Count];
        var positions = Solved<float3>("solvedPositions");
        var rotations = Solved<floatQ>("solvedRotations");
        for (var i = 1; i < 22; i++)
            result[(int)Order[i]] = new Pose(positions[i].ToNumerics(), rotations[i].ToNumerics());
        // The game writes positions only for the hips and arms, and rotations for the rest: the legs and spine follow from those.
        foreach (var bone in new[] { Bone.Spine, Bone.Chest, Bone.Neck, Bone.Head, Bone.LeftUpperLeg, Bone.LeftLowerLeg, Bone.LeftFoot, Bone.RightUpperLeg, Bone.RightLowerLeg, Bone.RightFoot })
        {
            var parent = bone switch { Bone.Neck => Bone.Chest, Bone.LeftUpperLeg or Bone.RightUpperLeg => Bone.Hips, _ => bone - 1 };
            var from = result[(int)parent];
            var offset = Rest(bone).RelativeTo(Rest(parent)).Position;
            result[(int)bone] = result[(int)bone] with { Position = from.Position + Vector3.Transform(offset, from.Rotation) };
        }
        return result;
    }

    private void Knee(IKSolverVR.Leg leg, Pose? tracked, Bone knee, Pose foot, Bone footBone)
    {
        leg.BendGoalWeight.Value = 1f;
        leg.BendGoalPosition.Value = tracked is { } pose
            ? Goal(pose, knee, new Vector3(0f, 0f, KneeGoalForward))
            : Goal(foot, footBone, new Vector3(0f, DefaultKneeUp, DefaultKneeForward));
    }

    private static void Elbow(IKSolverVR.Arm arm, Pose? tracked)
    {
        arm.BendGoalWeight.Value = tracked is null ? 0f : 1f;
        if (tracked is { } pose)
            arm.BendGoalPosition.Value = pose.Position.ToEngine();
    }

    /// <summary>A point that was at this offset from the bone in the rest pose, and moves with it.</summary>
    private float3 Goal(Pose now, Bone bone, Vector3 offset) =>
        (now.Position + Vector3.Transform(offset, now.Rotation * Quaternion.Conjugate(Rest(bone).Rotation))).ToEngine();

    private void ReadRest()
    {
        for (var i = 1; i < 22; i++)
        {
            _positions[i] = Rest(Order[i]).Position.ToEngine();
            _rotations[i] = Rest(Order[i]).Rotation.ToEngine();
        }
        _read.Invoke(_ik, new object[] { _positions, _rotations, true, true, true, true });
    }

    private Pose Rest(Bone bone) => _rest.Bones[(int)bone]!.Value;
    private T[] Solved<T>(string field) => (T[])AccessTools.Field(typeof(IKSolverVR), field).GetValue(_ik)!;

    private static void Set(Sync<float3> position, Sync<floatQ> rotation, Pose pose)
    {
        position.Value = pose.Position.ToEngine();
        rotation.Value = pose.Rotation.ToEngine();
    }

    private static Vector3 Axis(Vector3 v)
    {
        var a = Vector3.Abs(v);
        return a.X >= a.Y && a.X >= a.Z ? new Vector3(MathF.Sign(v.X), 0f, 0f)
            : a.Y >= a.Z ? new Vector3(0f, MathF.Sign(v.Y), 0f) : new Vector3(0f, 0f, MathF.Sign(v.Z));
    }

    private static void SetTarget(SyncRef<Slot> reference, Slot slot) =>
        AccessTools.Field(typeof(SyncRef<Slot>), "_target").SetValue(reference, slot);

    /// <summary>Makes the members of a sync object and gives them the defaults that the game declares.</summary>
    private static void Create(SyncObject o)
    {
        AccessTools.Method(o.GetType(), "InitializeSyncMembers").Invoke(o, null);
        for (var type = o.GetType(); type != null && type != typeof(object); type = type.BaseType)
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (!typeof(ISyncMember).IsAssignableFrom(field.FieldType) || field.GetValue(o) is not { } member)
                continue;
            if (member is SyncObject child)
                Create(child);
            else if (field.GetCustomAttribute<DefaultValue>() is { } value)
                AccessTools.Field(member.GetType(), "_value").SetValue(member, AccessTools.GetDeclaredFields(typeof(DefaultValue)).First().GetValue(value));
            else if (member is Sync<floatQ> rotation)
                rotation.Value = floatQ.Identity;
        }
    }

    private static void AllowWorldlessFields()
    {
        if (_patched)
            return;
        _patched = true;
        var harmony = new Harmony("resonite-better-fbt.tests.stock");
        harmony.Patch(AccessTools.Method(typeof(SyncElement), "BeginModification"), prefix: new HarmonyMethod(typeof(StockIk), nameof(Allow)));
        foreach (var name in new[] { "EndModification", "BlockModification", "UnblockModification", "SyncElementChanged" })
            harmony.Patch(AccessTools.Method(typeof(SyncElement), name), prefix: new HarmonyMethod(typeof(StockIk), nameof(Skip)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(SyncElement), "GenerateSyncData"), prefix: new HarmonyMethod(typeof(StockIk), nameof(Deny)));
    }

    private static bool Allow(ref bool __result) { __result = true; return false; }
    private static bool Deny(ref bool __result) { __result = false; return false; }
    private static bool Skip() => false;
}
