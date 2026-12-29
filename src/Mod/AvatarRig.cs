using Elements.Core;
using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.FinalIK;

namespace BetterFbt.Mod;

/// <summary>Reads what the solver and the calibration need from an avatar with the stock VRIK.</summary>
internal sealed class AvatarRig
{
    /// <summary>Our bone for each of the stock IK's 22 bone references. Index 0 is the avatar root.</summary>
    internal static readonly Bone?[] BoneOfIndex =
    {
        null, Bone.Hips, Bone.Spine, Bone.Chest, Bone.Neck, Bone.Head,
        Bone.LeftShoulder, Bone.LeftUpperArm, Bone.LeftLowerArm, Bone.LeftHand,
        Bone.RightShoulder, Bone.RightUpperArm, Bone.RightLowerArm, Bone.RightHand,
        Bone.LeftUpperLeg, Bone.LeftLowerLeg, Bone.LeftFoot, Bone.LeftToes,
        Bone.RightUpperLeg, Bone.RightLowerLeg, Bone.RightFoot, Bone.RightToes,
    };

    internal const int BoneCount = 22;

    private readonly Slot?[] _bones = new Slot?[BoneCount];
    private float _unit;

    internal AvatarRig(VRIKAvatar avatar) => Avatar = avatar;

    internal VRIKAvatar Avatar { get; }
    internal VRIK Ik => Avatar.IK.Target;
    internal IKSolverVR Solver => Ik.Solver;

    /// <summary>The user root. Tracking, targets and solved poses are all in its space, in metres of the user.</summary>
    internal Slot Space => Avatar.Slot.ActiveUserRoot.Slot;

    internal RestSkeleton Rest { get; private set; } = new();

    /// <summary>Goes up when <see cref="Rest"/> changed.</summary>
    internal int RestVersion { get; private set; }

    internal Slot? BoneSlot(int index) => _bones[index];

    /// <summary>False when the avatar cannot be used (no stock VRIK, or a skeleton that is not below its root).</summary>
    internal bool Refresh()
    {
        if (Avatar.IK.Target is not { } ik || !ik.Solver.Initiated || Avatar.Slot.ActiveUserRoot == null)
            return false;
        var references = ik.Solver.BoneReferences;
        if (!references.isFilled)
            return false;

        var changed = false;
        for (var i = 0; i < BoneCount; i++)
        {
            var slot = references[i];
            changed |= !ReferenceEquals(slot, _bones[i]);
            _bones[i] = slot;
        }
        var unit = _bones[0]!.UnitIn(Space);
        if (!(unit > 1e-5f) || !float.IsFinite(unit))
            return false;
        if (!changed && MathF.Abs(unit - _unit) <= unit * 1e-4f)
            return Rest.Bones[(int)Bone.Hips] != null;

        _unit = unit;
        Rest = ReadRest(unit) ?? new RestSkeleton();
        RestVersion++;
        return Rest.Bones[(int)Bone.Hips] != null;
    }

    /// <summary>The rest pose the stock IK itself resets to every frame, relative to the avatar root.</summary>
    private RestSkeleton? ReadRest(float unit)
    {
        var root = _bones[0]!;
        var rest = new RestSkeleton();
        var flip = Solver.ForwardFlipped.Value ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) : Quaternion.Identity;
        for (var i = 1; i < BoneCount; i++)
        {
            if (_bones[i] == null)
                continue;
            if (FrameBelow(root, _bones[i]!) is not { } frame)
                return null;
            rest.Bones[(int)BoneOfIndex[i]!.Value] = new Pose(Vector3.Transform(frame.Position * unit, flip),
                Quaternion.Normalize(flip * frame.Rotation));
        }
        return rest;
    }

    private Frame? FrameBelow(Slot root, Slot slot)
    {
        if (slot == root)
            return Frame.Identity;
        if (slot.Parent == null || FrameBelow(root, slot.Parent) is not { } parent)
            return null;
        var index = Array.IndexOf(_bones, slot);
        var (position, rotation) = index > 0 ? RestLocal(index) : (slot.LocalPosition, slot.LocalRotation);
        return parent.Compose(new Frame(position.ToNumerics(), rotation.ToNumerics(), slot.LocalScale.ToNumerics()));
    }

    internal (float3 Position, floatQ Rotation) RestLocal(int index) =>
        (Solver.defaultLocalPositions[index - 1], Solver.defaultLocalRotations[index - 1]);

    internal AvatarPoseNode Node(BodyPart part) => part switch
    {
        BodyPart.Hips => Avatar.PelvisNode,
        BodyPart.Chest => Avatar.ChestNode,
        BodyPart.LeftFoot => Avatar.LeftFootNode,
        BodyPart.RightFoot => Avatar.RightFootNode,
        BodyPart.LeftElbow => Avatar.LeftElbowNode,
        BodyPart.RightElbow => Avatar.RightElbowNode,
        BodyPart.LeftKnee => Avatar.LeftKneeNode,
        BodyPart.RightKnee => Avatar.RightKneeNode,
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };

    internal Slot Proxy(BodyPart part) => part switch
    {
        BodyPart.Hips => Avatar.PelvisProxy,
        BodyPart.Chest => Avatar.ChestProxy,
        BodyPart.LeftFoot => Avatar.LeftFootProxy,
        BodyPart.RightFoot => Avatar.RightFootProxy,
        BodyPart.LeftElbow => Avatar.LeftElbowProxy,
        BodyPart.RightElbow => Avatar.RightElbowProxy,
        BodyPart.LeftKnee => Avatar.LeftKneeProxy,
        BodyPart.RightKnee => Avatar.RightKneeProxy,
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };

    /// <summary>The bone the stock target stands for: the toes for a foot that has them.</summary>
    internal Bone TargetBone(BodyPart part) => part switch
    {
        BodyPart.LeftFoot when Rest.Bones[(int)Bone.LeftToes] != null => Bone.LeftToes,
        BodyPart.RightFoot when Rest.Bones[(int)Bone.RightToes] != null => Bone.RightToes,
        _ => part.ToBone(),
    };

    internal bool IsTracked(BodyPart part) =>
        Node(part) is { IsTrackingAndActive: true } node && !node.SourceIsSimulated.Value;

    internal bool IsFullBodyTracked =>
        IsTracked(BodyPart.Hips) && IsTracked(BodyPart.LeftFoot) && IsTracked(BodyPart.RightFoot);

    /// <param name="calibrated">
    /// Parts whose target has our offsets. Without them the stock chest, elbow and knee targets have no usable rotation.
    /// </param>
    internal SolveTargets ReadTargets(IReadOnlySet<BodyPart> calibrated)
    {
        var space = Space;
        var targets = new SolveTargets
        {
            Head = Avatar.HeadProxy.PoseIn(space),
            LeftHand = Avatar.LeftHandProxy.PoseIn(space),
            RightHand = Avatar.RightHandProxy.PoseIn(space),
        };
        // Hips and feet also count while the tracker is lost for a moment: the node then keeps its last pose.
        if (Avatar.PelvisCalibrated.Value)
            targets.Hips = Avatar.PelvisProxy.PoseIn(space);
        if (Avatar.FeetCalibrated.Value)
        {
            targets.LeftFoot = Foot(BodyPart.LeftFoot, Bone.LeftFoot);
            targets.RightFoot = Foot(BodyPart.RightFoot, Bone.RightFoot);
        }
        targets.Chest = Joint(BodyPart.Chest);
        targets.LeftElbow = Joint(BodyPart.LeftElbow);
        targets.RightElbow = Joint(BodyPart.RightElbow);
        targets.LeftKnee = Joint(BodyPart.LeftKnee);
        targets.RightKnee = Joint(BodyPart.RightKnee);
        return targets;

        Pose Foot(BodyPart part, Bone foot)
        {
            var target = Proxy(part).PoseIn(space);
            var bone = TargetBone(part);
            return bone == foot ? target
                : Calibration.FootFromToes(target, Rest.Bones[(int)bone]!.Value, Rest.Bones[(int)foot]!.Value);
        }

        Pose? Joint(BodyPart part) =>
            calibrated.Contains(part) && IsTracked(part) && Rest.Bones[(int)part.ToBone()] is { } rest
                ? Calibration.BoneFromTarget(part, Proxy(part).PoseIn(space), rest) : null;
    }

    /// <summary>Stable name of this avatar for the locally saved choices.</summary>
    internal string CreateKey()
    {
        var parts = new List<string?> { Avatar.Slot.GetObjectRoot().Name, AvatarKey.Number(Avatar.AvatarHeight.Value) };
        for (var i = 1; i < BoneCount; i++)
        {
            parts.Add(_bones[i]?.Name);
            if (_bones[i] == null)
                continue;
            var p = RestLocal(i).Position;
            parts.AddRange(new[] { AvatarKey.Number(p.x), AvatarKey.Number(p.y), AvatarKey.Number(p.z) });
        }
        parts.AddRange(Avatar.Slot.GetComponentsInChildren<StaticMesh>().Select(m => m.URL.Value?.ToString())
            .OrderBy(u => u, StringComparer.Ordinal));
        return AvatarKey.Create(parts);
    }
}
