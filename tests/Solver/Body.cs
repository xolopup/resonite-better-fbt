using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt.Tests;

/// <summary>
/// A posed body made by forward kinematics from joint angles. It gives targets that are known to be reachable, and the
/// joints the solver should find.
/// </summary>
sealed class Body
{
    public readonly RestSkeleton Rest;
    public readonly Quaternion[] D = new Quaternion[(int)Count];
    public readonly Vector3[] P = new Vector3[(int)Count];

    static readonly int[] FullParent = [-1, 0, 1, 2, 3, 4, 3, 6, 7, 8, 3, 10, 11, 12, 0, 14, 15, 16, 0, 18, 19, 20];

    public Body(RestSkeleton rest, Joints j)
    {
        Rest = rest;
        for (int i = 0; i < (int)Count; i++)
        {
            if (FullParent[i] < 0) { D[i] = j.Local[i]; P[i] = rest.Bones[i]!.Value.Position + j.Move * Leg(rest); continue; }
            // A missing bone still turns its children, so the angles add up the same on every skeleton.
            D[i] = Quaternion.Normalize(D[FullParent[i]] * j.Local[i]);
            if (rest.Bones[i] is not { } bone) continue;
            int p = Parent(rest, i);
            P[i] = P[p] + Vector3.Transform(bone.Position - rest.Bones[p]!.Value.Position, D[p]);
        }
    }

    public static int Parent(RestSkeleton rest, int bone)
    {
        int p = FullParent[bone];
        while (p > 0 && rest.Bones[p] is null) p = FullParent[p];
        return p;
    }

    public static float Leg(RestSkeleton r) => r.Bones[(int)Hips]!.Value.Position.Y;

    public Pose this[Bone b] => new(P[(int)b], D[(int)b] * Rest.Bones[(int)b]!.Value.Rotation);

    public Pose? Try(Bone b) => Rest.Bones[(int)b] is null ? null : this[b];

    public SolveTargets Targets(Trackers t) => new()
    {
        Head = this[Head], LeftHand = this[LeftHand], RightHand = this[RightHand],
        Hips = t.HasFlag(Trackers.Hips) ? this[Hips] : null,
        Chest = t.HasFlag(Trackers.Chest) ? Try(Chest) ?? Try(UpperChest) ?? Try(Spine) : null,
        LeftFoot = t.HasFlag(Trackers.Feet) ? this[LeftFoot] : null,
        RightFoot = t.HasFlag(Trackers.Feet) ? this[RightFoot] : null,
        LeftElbow = t.HasFlag(Trackers.Elbows) ? this[LeftLowerArm] : null,
        RightElbow = t.HasFlag(Trackers.Elbows) ? this[RightLowerArm] : null,
        LeftKnee = t.HasFlag(Trackers.Knees) ? this[LeftLowerLeg] : null,
        RightKnee = t.HasFlag(Trackers.Knees) ? this[RightLowerLeg] : null,
    };
}

[Flags]
enum Trackers
{
    None = 0, Hips = 1, Chest = 2, Feet = 4, Elbows = 8, Knees = 16,
    Basic = Hips | Feet, WithChest = Basic | Chest, All = WithChest | Elbows | Knees,
}

/// <summary>Joint rotations in the body frame of the parent, plus a hips move in leg lengths.</summary>
sealed class Joints
{
    public readonly Quaternion[] Local = Enumerable.Repeat(Quaternion.Identity, (int)Count).ToArray();
    public Vector3 Move;

    public Joints Set(Bone b, float x, float y = 0, float z = 0)
    {
        Local[(int)b] = Q(x, y, z);
        return this;
    }

    /// <summary>Degrees; z first, then x, then y.</summary>
    public static Quaternion Q(float x, float y, float z) => Quaternion.CreateFromYawPitchRoll(y * MathF.PI / 180, x * MathF.PI / 180, z * MathF.PI / 180);

    /// <summary>Bends the torso; x forward, y to the right, z sideways, shared over the torso bones.</summary>
    public Joints Torso(float x, float y = 0, float z = 0) =>
        Set(Spine, x / 3, y / 3, z / 3).Set(Chest, x / 3, y / 3, z / 3).Set(UpperChest, x / 3, y / 3, z / 3);

    public Joints HeadTurn(float x, float y = 0, float z = 0) => Set(Neck, x / 2, y / 2, z / 2).Set(Head, x / 2, y / 2, z / 2);

    /// <summary>Both arms, given for the right one. Elbow bend is around the rest hinge.</summary>
    public Joints Arms(float x, float y, float z, float elbow)
    {
        Set(RightUpperArm, x, y, z).Set(LeftUpperArm, x, -y, -z);
        return Set(RightLowerArm, 0, -elbow).Set(LeftLowerArm, 0, elbow);
    }

    public Joints Legs(float thigh, float knee, float foot, float outward = 0)
    {
        Set(RightUpperLeg, -thigh, outward).Set(LeftUpperLeg, -thigh, -outward);
        Set(RightLowerLeg, knee).Set(LeftLowerLeg, knee);
        return Set(RightFoot, foot).Set(LeftFoot, foot);
    }

    public Joints Whole(Quaternion q)
    {
        Local[0] = q * Local[0];
        return this;
    }

    public static Joints Mix(Joints a, Joints b, float t)
    {
        var r = new Joints { Move = Vector3.Lerp(a.Move, b.Move, t) };
        for (int i = 0; i < r.Local.Length; i++) r.Local[i] = Quaternion.Slerp(a.Local[i], b.Local[i], t);
        return r;
    }

    static Joints Relaxed() => new Joints().Torso(6).Arms(0, 0, -75, 20).Legs(20, 35, -10, 8);

    public static readonly (string Name, Joints J)[] Poses =
    [
        ("rest", new Joints()),
        ("t-pose", new Joints().Arms(0, 0, 0, 2)),
        ("sit", new Joints { Move = new(0, -0.45f, 0) }.Torso(8).Arms(0, -50, -50, 40).Legs(88, 88, 0, 8)),
        ("deep crouch", new Joints { Move = new(0, -0.7f, 0) }.Set(Hips, 25).Torso(30).HeadTurn(-35).Arms(0, -70, -30, 30).Legs(125, 135, -20, 15)),
        ("bow", new Joints { Move = new(0, -0.03f, -0.15f) }.Set(Hips, 35).Torso(40).HeadTurn(15).Arms(0, -30, -60, 15).Legs(35, 5, -5)),
        ("lying on back", Relaxed().Whole(Q(-90, 0, 0))),
        ("lying on front", Relaxed().HeadTurn(-30, 30).Whole(Q(90, 0, 0))),
        ("lying on left side", Relaxed().Legs(60, 80, 0).Whole(Q(0, 0, 90))),
        ("lying on right side", Relaxed().Legs(75, 95, 0).Torso(25).Whole(Q(0, 0, -90))),
        ("upside down", Relaxed().Whole(Q(180, 0, 0))),
        ("arms overhead", new Joints().Arms(0, -20, 75, 20)),
        ("arms behind", new Joints().Arms(0, 45, -60, 40)),
        ("head turned", new Joints().HeadTurn(5, 80).Arms(0, 0, -70, 15)),
        ("chest leaning", new Joints().Torso(5, 10, 35).HeadTurn(0, 0, -20).Arms(0, -20, -60, 25)),
        ("kneeling", new Joints { Move = new(0, -0.5f, 0) }.Arms(0, -20, -70, 30).Legs(5, 95, 30)),
        ("twisted", new Joints().Torso(5, 45, 5).HeadTurn(0, 20).Arms(0, -40, -40, 50)),
        ("cross-legged", new Joints { Move = new(0, -0.8f, 0) }.Torso(15).HeadTurn(-10).Arms(0, -40, -60, 50).Legs(85, 120, 0, 55)),
    ];

    public static Joints Get(string name) => Poses.First(p => p.Name == name).J;
}
