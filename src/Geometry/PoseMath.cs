using System.Numerics;

namespace BetterFbt.Geometry;

/// <summary>A slot transform: position, rotation and scale relative to a parent.</summary>
public readonly record struct Frame(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public static readonly Frame Identity = new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    /// <summary>Puts a child given relative to this frame into this frame's parent space.</summary>
    public Frame Compose(in Frame child) => new(
        Position + Vector3.Transform(child.Position * Scale, Rotation),
        Quaternion.Normalize(Rotation * child.Rotation),
        Scale * child.Scale);
}

public static class PoseMath
{
    public static readonly Pose Identity = new(Vector3.Zero, Quaternion.Identity);

    /// <summary>parent * child: a child pose given relative to the parent, in the parent's own space.</summary>
    public static Pose Compose(this in Pose parent, in Pose child) => new(
        parent.Position + Vector3.Transform(child.Position, parent.Rotation),
        Quaternion.Normalize(parent.Rotation * child.Rotation));

    /// <summary>parent^-1 * pose.</summary>
    public static Pose RelativeTo(this in Pose pose, in Pose parent)
    {
        var inverse = Quaternion.Conjugate(parent.Rotation);
        return new(Vector3.Transform(pose.Position - parent.Position, inverse),
            Quaternion.Normalize(inverse * pose.Rotation));
    }

    public static Vector3 Point(this in Pose parent, Vector3 local) =>
        parent.Position + Vector3.Transform(local, parent.Rotation);

    public static float AngleDegrees(Quaternion a, Quaternion b)
    {
        var d = Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))), 0f, 1f);
        return 2f * MathF.Acos(d) * 180f / MathF.PI;
    }

    public static bool IsFinite(this in Pose p) =>
        float.IsFinite(p.Position.X + p.Position.Y + p.Position.Z) &&
        float.IsFinite(p.Rotation.X + p.Rotation.Y + p.Rotation.Z + p.Rotation.W) &&
        p.Rotation.LengthSquared() > 0.5f;

    /// <summary>
    /// Direction the head faces, on the floor. Uses the top of the head when looking straight up or down, where the
    /// forward axis says nothing.
    /// </summary>
    public static Quaternion Yaw(Quaternion head)
    {
        var forward = Vector3.Transform(Vector3.UnitZ, head);
        var up = Vector3.Transform(Vector3.UnitY, head);
        var flat = new Vector3(forward.X, 0f, forward.Z);
        var fromUp = new Vector3(up.X, 0f, up.Z) * -MathF.Sign(forward.Y);
        // Smoothly prefers the forward axis; the two agree in direction whenever both are usable without roll.
        var direction = flat + fromUp * (1f - Math.Clamp(MathF.Abs(up.Y), 0f, 1f));
        if (direction.LengthSquared() < 1e-8f)
            return Quaternion.Identity;
        return Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(direction.X, direction.Z));
    }
}
