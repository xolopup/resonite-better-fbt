using System.Numerics;

namespace BetterFbt;

// Everything is in avatar root space at avatar scale: left-handed, Y up, Z forward, +X right.
// Rotations are global within that space, not parent-relative. Quaternions multiply as parent * child.

public enum Bone
{
    Hips, Spine, Chest, UpperChest, Neck, Head,
    LeftShoulder, LeftUpperArm, LeftLowerArm, LeftHand,
    RightShoulder, RightUpperArm, RightLowerArm, RightHand,
    LeftUpperLeg, LeftLowerLeg, LeftFoot, LeftToes,
    RightUpperLeg, RightLowerLeg, RightFoot, RightToes,
    Count
}

public enum LockMode { Hip, Head, Both }

public readonly record struct Pose(Vector3 Position, Quaternion Rotation);

/// <summary>Rest pose of the avatar. A missing bone is null. Required: hips, head, and both arms and legs.</summary>
public sealed class RestSkeleton
{
    public Pose?[] Bones { get; } = new Pose?[(int)Bone.Count];
}

/// <summary>Where the avatar's own bones should go. Calibration offsets are already applied.</summary>
public struct SolveTargets
{
    public Pose Head;
    public Pose LeftHand, RightHand;
    public Pose? Hips, Chest;

    /// <summary>Foot bone targets (not toes).</summary>
    public Pose? LeftFoot, RightFoot;

    /// <summary>Tracked joint: the target pose of the lower arm / lower leg bone, whose origin is the elbow / knee.</summary>
    public Pose? LeftElbow, RightElbow, LeftKnee, RightKnee;
}

public sealed class SolverSettings
{
    public LockMode LockMode { get; set; } = LockMode.Head;
    public float ShoulderWeight { get; set; } = 1f;
    public float SpineCurveKeep { get; set; } = 1f;
    public float SoftReach { get; set; } = 1f;
    public float TwistSpread { get; set; } = 1f;
    /// <summary>Degrees, applied only when the joint is not tracked.</summary>
    public float ElbowAngleOffset { get; set; }
    public float KneeAngleOffset { get; set; }
}

public sealed class SolvedPose
{
    /// <summary>Bones missing from the rest skeleton keep default values.</summary>
    public Pose[] Bones { get; } = new Pose[(int)Bone.Count];
}

public interface IHumanoidSolver
{
    void SetSkeleton(RestSkeleton rest);

    /// <summary>Clears state kept between frames.</summary>
    void Reset();

    /// <summary>False when the input is unusable; <paramref name="output"/> then keeps the last good pose.</summary>
    bool Solve(in SolveTargets targets, SolverSettings settings, float deltaTime, SolvedPose output);
}
