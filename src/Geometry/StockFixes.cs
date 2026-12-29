using System.Numerics;

namespace BetterFbt.Geometry;

/// <summary>Moves the hips target of the stock IK for the lock modes.</summary>
public static class HipLock
{
    /// <summary>Straight distance between hips and head in the rest pose.</summary>
    public static float RestLength(RestSkeleton rest) =>
        rest.Bones[(int)Bone.Hips] is { } hips && rest.Bones[(int)Bone.Head] is { } head
            ? Vector3.Distance(hips.Position, head.Position) : 0f;

    /// <summary>Farthest the head can get from the hips: all spine bones in one line.</summary>
    public static float Reach(RestSkeleton rest)
    {
        var sum = 0f;
        Vector3? last = null;
        for (var b = Bone.Hips; b <= Bone.Head; b++)
        {
            if (rest.Bones[(int)b] is not { } bone)
                continue;
            if (last is { } p)
                sum += Vector3.Distance(p, bone.Position);
            last = bone.Position;
        }
        return sum;
    }

    /// <param name="hips">Target of the hips bone.</param>
    /// <param name="head">Target of the head bone.</param>
    /// <returns>Where the hips bone should go. Applying it twice changes nothing.</returns>
    public static Vector3 Correct(LockMode mode, Vector3 hips, Vector3 head, float restLength, float reach)
    {
        var line = hips - head;
        var distance = line.Length();
        if (mode == LockMode.Hip || !float.IsFinite(distance) || distance < 1e-3f || !(restLength > 1e-3f))
            return hips;
        if (mode == LockMode.Both && distance <= reach)
            return hips;
        return head + line / distance * (mode == LockMode.Head ? restLength : reach);
    }
}

/// <summary>Spreads one rotation over a chain in which every bone also turns the bones after it.</summary>
public static class SpineBend
{
    /// <summary>
    /// Fills one share per bone, growing along the chain. They add up to 1, because rotating a bone also rotates its
    /// descendants: the last bone gets the sum of all.
    /// </summary>
    /// <param name="firstWeight">0 leaves the first bone out, for hips that a tracker already drives.</param>
    public static void Shares(Span<float> shares, float firstWeight)
    {
        if (shares.Length == 0)
            return;
        var sum = 0f;
        for (var i = 0; i < shares.Length; i++)
        {
            shares[i] = i + 1;
            if (i == 0 && shares.Length > 1)
                shares[i] *= Math.Clamp(firstWeight, 0f, 1f);
            sum += shares[i];
        }
        for (var i = 0; i < shares.Length; i++)
            shares[i] /= sum;
    }

    /// <summary>The part of a rotation that one bone makes itself.</summary>
    public static Quaternion Step(Quaternion total, float share) =>
        Quaternion.Slerp(Quaternion.Identity, total.W < 0f ? -total : total, share);
}

/// <summary>Turns the shoulder so that the tracked elbow comes within reach of the upper arm.</summary>
public static class ElbowShoulder
{
    public const float MaxAngleDegrees = 35f;

    /// <summary>Rotation of the shoulder bone about its own joint. Identity when nothing can or must be done.</summary>
    public static Quaternion Rotation(Vector3 shoulder, Vector3 upperArm, Vector3 elbowTarget, float upperArmLength,
        float weight)
    {
        var toArm = upperArm - shoulder;
        var toElbow = elbowTarget - shoulder;
        float a = toArm.Length(), d = toElbow.Length();
        if (!float.IsFinite(a + d) || a < 1e-4f || d < 1e-4f || !(weight > 0f))
            return Quaternion.Identity;

        var axis = Vector3.Cross(toArm, toElbow);
        var sin = axis.Length() / (a * d);
        if (sin < 1e-4f)
            return Quaternion.Identity;
        axis = Vector3.Normalize(axis);

        var now = MathF.Atan2(sin, Vector3.Dot(toArm, toElbow) / (a * d));
        // Law of cosines: the angle at which the arm joint is exactly one upper arm away from the elbow.
        var wanted = MathF.Acos(Math.Clamp((a * a + d * d - upperArmLength * upperArmLength) / (2f * a * d), -1f, 1f));
        const float limit = MaxAngleDegrees * MathF.PI / 180f;
        // Fades out where the axis becomes undefined, so the shoulder does not jump there.
        var fade = Math.Clamp(sin / 0.1f, 0f, 1f);
        var angle = limit * MathF.Tanh((now - wanted) / limit) * fade * Math.Min(weight, 1f);
        return Quaternion.CreateFromAxisAngle(axis, angle);
    }

    /// <summary>Axis for bending the arm so that the elbow points at its target.</summary>
    public static Vector3? BendNormal(Vector3 upperArm, Vector3 elbowTarget, Vector3 hand)
    {
        var normal = Vector3.Cross(elbowTarget - upperArm, hand - upperArm);
        return normal.LengthSquared() > 1e-10f ? Vector3.Normalize(normal) : null;
    }
}
