using Elements.Core;
using FrooxEngine;

namespace BetterFbt.Mod;

/// <summary>Writes the offsets that fit an avatar to the user's capture.</summary>
internal static class CalibrationApplier
{
    /// <summary>
    /// Changes synced values of the avatar: height compensation, target offsets, calibrated flags. Nothing is written
    /// before everything is computed.
    /// </summary>
    /// <returns>Parts that now have our offsets.</returns>
    internal static HashSet<BodyPart> Apply(AvatarRig rig, UserCapture capture, ScaleMode scale, UndoLog undo,
        out bool armSpanMissing)
    {
        var avatar = rig.Avatar;
        var space = rig.Space;
        var userHeight = avatar.InputInterface.UserHeight;

        // The avatar takes on its new scale only in a later update, so everything is computed for that scale.
        var heightNow = avatar.Slot.LocalScaleToSpace(avatar.AvatarHeight.Value, space);
        if (!(heightNow > 0.01f))
            throw new InvalidOperationException("The avatar has no height.");
        var compensation = Calibration.HeightCompensation(scale, ModSettings.ScaleBlend.Value, capture.HeadHeight, userHeight,
            capture.ArmSpan, ArmSpan.OfAvatar(rig.Rest) * userHeight / heightNow, out armSpanMissing);
        // Below this height the engine keeps the avatar's scale as it is.
        var ratio = userHeight > 0.8f ? userHeight * compensation / heightNow : 1f;

        Pose Rest(Bone bone)
        {
            var pose = rig.Rest.Bones[(int)bone]!.Value;
            return pose with { Position = pose.Position * ratio };
        }

        var placement = Calibration.Place(HeadNode(rig, Rest(Bone.Head), ratio), capture.HeadHeight);
        var writes = new List<Action>();
        var done = new HashSet<BodyPart>();
        foreach (var (part, node) in capture.Nodes)
        {
            var target = rig.Proxy(part);
            var nodeSlot = rig.Node(part).Slot;
            var bone = rig.TargetBone(part);
            if (rig.Rest.Bones[(int)bone] == null || target.Parent != nodeSlot)
                continue; // no such bone, or an avatar with a target of its own
            var unit = nodeSlot.UnitIn(space) * ratio;
            var offset = Calibration.TargetOffset(part, node, Rest(bone), placement);
            Write(target, offset.Position / unit, offset.Rotation);
            if (part is BodyPart.LeftFoot or BodyPart.RightFoot && target.FindChild("KneeTarget") is { } knee)
            {
                var goal = Calibration.DefaultKneeGoal(node, Calibration.BoneAtCapture(part, Rest(bone), placement));
                Write(knee, new Pose(goal, Quaternion.Identity).RelativeTo(offset).Position / unit, null);
            }
            done.Add(part);
        }

        void Write(Slot slot, Vector3 position, Quaternion? rotation)
        {
            if (!new Pose(position, rotation ?? Quaternion.Identity).IsFinite())
                throw new InvalidOperationException($"The offset for {slot.Parent?.Name} is not a number.");
            var (oldPosition, oldRotation) = (slot.LocalPosition, slot.LocalRotation);
            writes.Add(() =>
            {
                undo.Add(() => { if (!slot.IsRemoved) (slot.LocalPosition, slot.LocalRotation) = (oldPosition, oldRotation); });
                slot.LocalPosition = position.ToEngine();
                if (rotation is { } r)
                    slot.LocalRotation = r.ToEngine();
            });
        }

        Set(avatar.HeightCompensation, compensation, undo);
        foreach (var write in writes)
            write();
        if (done.Contains(BodyPart.Hips))
            Set(avatar.PelvisCalibrated, true, undo);
        if (done.Contains(BodyPart.LeftFoot) && done.Contains(BodyPart.RightFoot))
            Set(avatar.FeetCalibrated, true, undo);
        return done;
    }

    /// <summary>Where the headset sits on the avatar in its rest pose, relative to the avatar root.</summary>
    internal static Vector3 HeadNode(AvatarRig rig, in Pose restHead, float ratio)
    {
        var node = rig.Avatar.HeadNode.Slot;
        var offset = rig.Avatar.HeadProxy.PoseIn(rig.Space).RelativeTo(node.PoseIn(rig.Space));
        offset = offset with { Position = offset.Position * ratio };
        return restHead.Compose(PoseMath.Identity.RelativeTo(offset)).Position;
    }

    /// <summary>
    /// Stock never touches the chest, elbow and knee targets, so after a new stock mapping our offsets there would be
    /// wrong for good.
    /// </summary>
    internal static void ResetJoints(AvatarRig rig, IEnumerable<BodyPart> calibrated)
    {
        foreach (var part in calibrated)
        {
            if (part is BodyPart.Hips or BodyPart.LeftFoot or BodyPart.RightFoot)
                continue;
            var target = rig.Proxy(part);
            target.LocalPosition = float3.Zero;
            target.LocalRotation = floatQ.Identity;
        }
    }

    internal static void Set<T>(Sync<T> field, T value, UndoLog undo)
    {
        var old = field.Value;
        undo.Add(() => { if (!field.IsRemoved) field.Value = old; });
        field.Value = value;
    }
}
