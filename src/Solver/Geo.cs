using System.Numerics;

namespace BetterFbt;

/// <summary>Small rotation and easing helpers. All of them are continuous wherever that is possible.</summary>
internal static class Geo
{
    public const float Deg = MathF.PI / 180f;

    public static Vector3 Rot(this Quaternion q, Vector3 v) => Vector3.Transform(v, q);
    public static Quaternion Inv(this Quaternion q) => Quaternion.Conjugate(q);

    public static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>Normalizes the rotation; false when the pose cannot be used.</summary>
    public static bool Clean(ref Pose p)
    {
        var q = p.Rotation;
        float n = q.LengthSquared();
        if (!Finite(p.Position) || !float.IsFinite(n) || n < 1e-8f) return false;
        p = new Pose(p.Position, Quaternion.Normalize(q));
        return true;
    }

    public static float Clamp01(float x) => x < 0 ? 0 : x > 1 ? 1 : x;

    public static float Smooth(float from, float to, float x)
    {
        float t = Clamp01((x - from) / (to - from));
        return t * t * (3 - 2 * t);
    }

    public static Vector3 Unit(Vector3 v, Vector3 fallback)
    {
        float l = v.Length();
        return l > 1e-9f ? v / l : fallback;
    }

    public static Vector3 Reject(Vector3 v, Vector3 unitAxis) => v - unitAxis * Vector3.Dot(v, unitAxis);

    public static Vector3 AnyPerpendicular(Vector3 unit)
    {
        var other = MathF.Abs(unit.X) < 0.7f ? Vector3.UnitX : Vector3.UnitY;
        return Vector3.Normalize(Vector3.Cross(unit, other));
    }

    public static Quaternion AxisAngle(Vector3 unitAxis, float angle) => Quaternion.CreateFromAxisAngle(unitAxis, angle);

    public static Quaternion Exp(Vector3 rotationVector)
    {
        float a = rotationVector.Length();
        return a < 1e-9f ? Quaternion.Identity : AxisAngle(rotationVector / a, a);
    }

    /// <summary>Shortest rotation between two unit vectors.</summary>
    public static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        float w = 1 + Vector3.Dot(a, b);
        if (w < 1e-6f) return AxisAngle(AnyPerpendicular(a), MathF.PI);
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(a, b), w));
    }

    /// <summary>Rotation that maps X to <paramref name="dir"/> and Y to the part of <paramref name="normal"/> across it.</summary>
    public static Quaternion Basis(Vector3 dir, Vector3 normal)
    {
        var y = Reject(normal, dir);
        y = y.LengthSquared() > 1e-12f ? Vector3.Normalize(y) : AnyPerpendicular(dir);
        var z = Vector3.Cross(dir, y);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            dir.X, dir.Y, dir.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    public static float SignedAngle(Vector3 from, Vector3 to, Vector3 unitAxis) =>
        MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), unitAxis), Vector3.Dot(from, to));

    /// <summary>
    /// Identity up to 130 degrees, then back to 0 at 180. Interpolating a rotation with the tapered angle stays
    /// continuous where the shortest path switches side.
    /// </summary>
    public static float Taper(float angle)
    {
        const float knee = 130 * Deg;
        float a = MathF.Abs(angle);
        return a <= knee ? angle : angle * MathF.Max(0, (MathF.PI - a) / (MathF.PI - knee));
    }

    /// <summary>
    /// Splits q = swing * twist about a unit axis. The twist is tapered and fades out towards a swing of 180 degrees,
    /// where it is undefined.
    /// </summary>
    public static void SwingTwist(Quaternion q, Vector3 axis, out Vector3 swing, out float twist)
    {
        if (q.W < 0) q = -q;
        float s = q.X * axis.X + q.Y * axis.Y + q.Z * axis.Z;
        float m = MathF.Sqrt(s * s + q.W * q.W);
        var t = m > 1e-6f ? new Quaternion(axis * (s / m), q.W / m) : Quaternion.Identity;
        twist = Taper(2 * MathF.Atan2(s, q.W)) * Smooth(0.1f, 0.5f, m);
        var r = q * t.Inv();
        if (r.W < 0) r = -r;
        var v = new Vector3(r.X, r.Y, r.Z);
        float l = v.Length();
        swing = l < 1e-9f ? Vector3.Zero : v * (2 * MathF.Atan2(l, r.W) / l);
    }

    /// <summary>Partial rotation from a to b, with separate shares for swing and for twist about the body's up axis.</summary>
    public static Quaternion Between(Quaternion a, Quaternion b, float swingShare, float twistShare)
    {
        SwingTwist(a.Inv() * b, Vector3.UnitY, out var swing, out float twist);
        float angle = swing.Length();
        if (angle > 1e-9f) swing *= Taper(angle) / angle;
        return Quaternion.Normalize(a * Exp(swing * swingShare) * AxisAngle(Vector3.UnitY, twist * twistShare));
    }

    /// <summary>0 with zero slope at 0, equal to y from <paramref name="zone"/> on. Differs from y by at most 0.15 zone.</summary>
    static float EaseIn(float y, float zone)
    {
        if (y <= 0) return 0;
        if (y >= zone) return y;
        float t = y / zone;
        return zone * t * t * (2 - t);
    }

    /// <summary>
    /// Chord length to use for a wanted distance. A joint angle depends on the chord with an infinite slope at full
    /// extension; easing the chord there makes the slope finite. The rest chord maps to itself.
    /// </summary>
    public static float SoftChord(float wanted, float rest, float max, float zone)
    {
        float slack = MathF.Max(0, max - rest);
        if (wanted < rest) return rest - EaseIn(rest - wanted, MathF.Max(0, zone - slack));
        if (slack >= zone) return max - EaseIn(max - wanted, zone);
        // Start on the easing curve where it gives the rest chord: solve t * t * (2 - t) = slack / zone.
        float goal = slack / zone, t = MathF.Sqrt(goal);
        for (int i = 0; i < 5 && t > 1e-6f; i++) t -= (t * t * (2 - t) - goal) / (t * (4 - 3 * t));
        return max - EaseIn(zone * t - (wanted - rest), zone);
    }

    /// <summary>max(x, min) with a rounded corner of the given half width.</summary>
    public static float SoftMax(float x, float min, float width)
    {
        if (width <= 0) return MathF.Max(x, min);
        float t = x - min + width;
        return t <= 0 ? min : t >= 2 * width ? x : min + t * t / (4 * width);
    }

    /// <summary>Limits to (-low, high) without a corner.</summary>
    public static float SoftLimit(float x, float low, float high) =>
        x >= 0 ? high * MathF.Tanh(x / high) : low * MathF.Tanh(x / low);
}
