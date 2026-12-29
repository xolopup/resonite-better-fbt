global using Vector3 = System.Numerics.Vector3;
global using Quaternion = System.Numerics.Quaternion;
using Elements.Core;
using FrooxEngine;
using Renderite.Shared;

namespace BetterFbt.Mod;

/// <summary>Between engine types and the engine-free ones. Both are left-handed with Y up and Z forward.</summary>
internal static class Convert
{
    internal static Vector3 ToNumerics(this float3 v) => new(v.x, v.y, v.z);
    internal static Quaternion ToNumerics(this floatQ q) => new(q.x, q.y, q.z, q.w);
    internal static float3 ToEngine(this Vector3 v) => new(v.X, v.Y, v.Z);
    internal static floatQ ToEngine(this Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    internal static Pose PoseIn(this Slot slot, Slot space) =>
        new(space.GlobalPointToLocal(slot.GlobalPosition).ToNumerics(),
            Quaternion.Normalize(space.GlobalRotationToLocal(slot.GlobalRotation).ToNumerics()));

    /// <summary>Length of one local unit of the slot, measured in the given space.</summary>
    internal static float UnitIn(this Slot slot, Slot space) => slot.LocalScaleToSpace(1f, space);

    internal static BodyNode ToNode(this BodyPart part) => part switch
    {
        BodyPart.Hips => BodyNode.Hips,
        BodyPart.Chest => BodyNode.Chest,
        BodyPart.LeftFoot => BodyNode.LeftFoot,
        BodyPart.RightFoot => BodyNode.RightFoot,
        BodyPart.LeftElbow => BodyNode.LeftLowerArm,
        BodyPart.RightElbow => BodyNode.RightLowerArm,
        BodyPart.LeftKnee => BodyNode.LeftLowerLeg,
        BodyPart.RightKnee => BodyNode.RightLowerLeg,
        _ => BodyNode.NONE,
    };

    internal static BodyPart? ToPart(this BodyNode node)
    {
        foreach (var part in BodyParts.All)
            if (part.ToNode() == node)
                return part;
        return null;
    }
}
