using System.Numerics;

namespace BetterFbt.Geometry;

public enum ScaleMode { Height, ArmSpan, Blend }

/// <summary>The avatar's rest pose, standing in the user's capture space.</summary>
/// <param name="Root">Where the avatar root stands, relative to the capture root.</param>
/// <param name="HeadLift">
/// How much higher the user's head is than the avatar's. 0 when scaling by height. When scaling by arm span the two
/// differ; the torso then moves with the head, and the legs take up the difference.
/// </param>
public readonly record struct RestPlacement(Pose Root, float HeadLift);

public static class Calibration
{
    /// <summary>
    /// The stock IK uses the chest and knee targets as points to look at, and expects them this far in front of the
    /// joint (metres). Its own calibrator places them the same way.
    /// </summary>
    public static float GoalDistance(BodyPart part) => part switch
    {
        BodyPart.Chest => 0.25f,
        BodyPart.LeftKnee or BodyPart.RightKnee => 0.2f,
        _ => 0f,
    };

    private static float LiftShare(BodyPart part) => part switch
    {
        BodyPart.LeftFoot or BodyPart.RightFoot => 0f,
        BodyPart.LeftKnee or BodyPart.RightKnee => 0.5f,
        _ => 1f,
    };

    /// <summary>On the floor under the head, facing where the head faces. Input in the user root's space.</summary>
    public static Pose CaptureRoot(in Pose head) =>
        new(new Vector3(head.Position.X, 0f, head.Position.Z), PoseMath.Yaw(head.Rotation));

    /// <summary>
    /// Body node for a newly mapped tracker, relative to the capture root. It sits at the usual human joint and is not
    /// rotated, like the nodes of the stock calibrator, so avatars without our offsets keep working.
    /// </summary>
    public static Pose NodeAtCapture(BodyPart part, Vector3 tracker, float headHeight)
    {
        var p = part switch
        {
            BodyPart.Hips => new Vector3(0f, headHeight * 0.58f, 0f),
            BodyPart.Chest => new Vector3(0f, headHeight * 0.78f, 0f),
            BodyPart.LeftFoot or BodyPart.RightFoot => new Vector3(tracker.X, headHeight * 0.05f, tracker.Z),
            _ => tracker,
        };
        return new Pose(p + Vector3.UnitZ * GoalDistance(part), Quaternion.Identity);
    }

    /// <summary>Offset to store for the tracker: tracker^-1 * node.</summary>
    public static Pose TrackerOffset(in Pose tracker, in Pose captureRoot, in Pose node) =>
        captureRoot.Compose(node).RelativeTo(tracker);

    /// <param name="headNode">Where the headset sits on the avatar in its rest pose, relative to the avatar root.</param>
    public static RestPlacement Place(Vector3 headNode, float headHeight) =>
        new(new Pose(new Vector3(-headNode.X, 0f, -headNode.Z), Quaternion.Identity), headHeight - headNode.Y);

    /// <summary>Where the avatar's own bone is at the capture pose, relative to the capture root.</summary>
    /// <param name="restBone">Rest pose of the bone, relative to the avatar root, in metres.</param>
    public static Pose BoneAtCapture(BodyPart part, in Pose restBone, in RestPlacement placement)
    {
        var bone = placement.Root.Compose(restBone);
        return bone with { Position = bone.Position + Vector3.UnitY * placement.HeadLift * LiftShare(part) };
    }

    /// <summary>Offset of the IK target below the body node: node^-1 * bone, with the point-goal shift.</summary>
    public static Pose TargetOffset(BodyPart part, in Pose node, in Pose restBone, in RestPlacement placement)
    {
        var bone = BoneAtCapture(part, restBone, placement);
        return (bone with { Position = bone.Position + Vector3.UnitZ * GoalDistance(part) }).RelativeTo(node);
    }

    /// <summary>Undoes the point-goal shift: the pose for the bone itself.</summary>
    public static Pose BoneFromTarget(BodyPart part, in Pose target, in Pose restBone)
    {
        var distance = GoalDistance(part);
        if (distance == 0f)
            return target;
        var local = Vector3.Transform(Vector3.UnitZ * distance, Quaternion.Conjugate(restBone.Rotation));
        return target with { Position = target.Position - Vector3.Transform(local, target.Rotation) };
    }

    /// <summary>Position of the default knee goal below the foot node, for users without knee trackers.</summary>
    public static Vector3 DefaultKneeGoal(in Pose footNode, in Pose footBoneAtCapture) =>
        new Pose(footBoneAtCapture.Position + new Vector3(0f, 0.5f, 0.5f), Quaternion.Identity)
            .RelativeTo(footNode).Position;

    /// <summary>The stock foot target drives the toes when there are any. This gives the foot bone instead.</summary>
    public static Pose FootFromToes(in Pose toesTarget, in Pose restToes, in Pose restFoot) =>
        toesTarget.Compose(restFoot.RelativeTo(restToes));

    /// <summary>
    /// Factor on the stock avatar scale. Stock makes the avatar's head as high as the height in the user's settings;
    /// this corrects it to the measured head height, or to the arm span.
    /// </summary>
    /// <param name="avatarArmSpan">The avatar's arm span when its head is as high as <paramref name="userHeight"/>.</param>
    /// <param name="fellBack">True when arm span was asked for but could not be used.</param>
    public static float HeightCompensation(ScaleMode mode, float blend, float headHeight, float userHeight,
        float? armSpan, float avatarArmSpan, out bool fellBack)
    {
        fellBack = false;
        var byHeight = headHeight / userHeight;
        if (mode != ScaleMode.Height)
        {
            if (armSpan is { } span && avatarArmSpan > 0.05f)
            {
                var weight = mode == ScaleMode.ArmSpan ? 1f : Math.Clamp(blend, 0f, 1f);
                byHeight += (span / avatarArmSpan - byHeight) * weight;
            }
            else
                fellBack = true;
        }
        return Math.Clamp(byHeight, 0.25f, 2f); // the engine clamps to the same range
    }
}

public static class ArmSpan
{
    /// <summary>Wrist to wrist with straight arms, from a rest pose in any arm position.</summary>
    public static float OfAvatar(RestSkeleton rest)
    {
        if (rest.Bones[(int)Bone.LeftUpperArm] is not { } lu || rest.Bones[(int)Bone.LeftLowerArm] is not { } ll
            || rest.Bones[(int)Bone.LeftHand] is not { } lh || rest.Bones[(int)Bone.RightUpperArm] is not { } ru
            || rest.Bones[(int)Bone.RightLowerArm] is not { } rl || rest.Bones[(int)Bone.RightHand] is not { } rh)
            return 0f;
        return Vector3.Distance(lu.Position, ru.Position)
               + Vector3.Distance(lu.Position, ll.Position) + Vector3.Distance(ll.Position, lh.Position)
               + Vector3.Distance(ru.Position, rl.Position) + Vector3.Distance(rl.Position, rh.Position);
    }

    /// <summary>Null unless the hands look like a T-pose. Positions relative to the capture root.</summary>
    public static float? Measure(Vector3 leftHand, Vector3 rightHand, float headHeight)
    {
        bool AtShoulder(Vector3 hand) =>
            hand.Y > headHeight * 0.72f && hand.Y < headHeight * 1.0f && MathF.Abs(hand.Z) < headHeight * 0.18f;

        if (!AtShoulder(leftHand) || !AtShoulder(rightHand) || leftHand.X >= 0f || rightHand.X <= 0f)
            return null;
        if (MathF.Abs(leftHand.X + rightHand.X) > headHeight * 0.15f)
            return null; // one arm bent
        var span = Vector3.Distance(leftHand, rightHand);
        return span > headHeight * 0.65f && span < headHeight * 1.15f ? span : null;
    }
}
