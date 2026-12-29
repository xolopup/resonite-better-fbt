using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt.Tests;

/// <summary>Rest skeletons with very different proportions, missing bones and bone axes.</summary>
static class Skeletons
{
    public sealed record Shape
    {
        public float Leg = 0.86f, Torso = 0.60f, Arm = 0.52f, HeadUp = 0.09f, HipWidth = 0.09f, ShoulderWidth = 0.17f;
        /// <summary>Knee and elbow offset from the straight line; negative bends the wrong way.</summary>
        public float KneeBend = 0.012f, ElbowBend = 0.01f;
        /// <summary>Arm angle below horizontal.</summary>
        public float ArmDown = 0;
        public float Curve = 0.02f, Scale = 1;
        public Bone[] Missing = [];
        public int RollSeed = -1;
    }

    public static readonly (string Name, RestSkeleton Skeleton)[] All =
    [
        ("human", Build(new())),
        ("short legs", Build(new() { Leg = 0.42f, Torso = 0.80f, Arm = 0.45f })),
        ("chibi", Build(new() { Leg = 0.24f, Torso = 0.26f, Arm = 0.2f, HeadUp = 0.05f, HipWidth = 0.06f, ShoulderWidth = 0.08f, Curve = 0.008f, KneeBend = 0.004f, ElbowBend = 0.003f })),
        ("no neck", Build(new() { Missing = [Neck] })),
        ("no chest", Build(new() { Missing = [Chest, UpperChest] })),
        ("no upper chest", Build(new() { Missing = [UpperChest] })),
        ("no shoulders, toes", Build(new() { Missing = [LeftShoulder, RightShoulder, LeftToes, RightToes] })),
        ("required only", Build(new() { Missing = [Spine, Chest, UpperChest, Neck, LeftShoulder, RightShoulder, LeftToes, RightToes] })),
        ("random rolls", Build(new() { RollSeed = 7 })),
        ("random rolls 2", Build(new() { RollSeed = 99, Leg = 1.05f, ArmDown = 0.6f })),
        ("a-pose", Build(new() { ArmDown = 0.75f, ElbowBend = 0.03f })),
        ("straight", Build(new() { KneeBend = 0, ElbowBend = 0, Curve = 0 })),
        ("knees slightly back", Build(new() { KneeBend = -0.008f, ElbowBend = -0.006f })),
        ("tiny", Build(new() { Scale = 0.05f })),
        ("giant", Build(new() { Scale = 20 })),
    ];

    public static RestSkeleton Get(string name) => All.First(s => s.Name == name).Skeleton;

    public static RestSkeleton Build(Shape s)
    {
        var p = new Vector3[(int)Count];
        float hips = s.Leg + 0.10f;
        void Up(Bone b, float t, float curve) => p[(int)b] = new Vector3(0, hips + s.Torso * t, curve * s.Curve);
        Up(Hips, 0, 0); Up(Spine, 0.17f, 0.6f); Up(Chest, 0.38f, 0.3f); Up(UpperChest, 0.60f, -0.9f); Up(Neck, 0.86f, -1.0f);
        p[(int)Head] = p[(int)Neck] + new Vector3(0, s.HeadUp, 0.5f * s.Curve);
        float shoulderY = hips + s.Torso * 0.80f;
        foreach (int side in (int[])[-1, 1])
        {
            int arm = side < 0 ? (int)LeftShoulder : (int)RightShoulder, leg = side < 0 ? (int)LeftUpperLeg : (int)RightUpperLeg;
            var dir = new Vector3(side * MathF.Cos(s.ArmDown), -MathF.Sin(s.ArmDown), 0);
            p[arm] = new Vector3(side * 0.2f * s.ShoulderWidth, shoulderY, -s.Curve);
            p[arm + 1] = new Vector3(side * s.ShoulderWidth, shoulderY, -s.Curve);
            p[arm + 2] = p[arm + 1] + dir * (s.Arm * 0.52f) + new Vector3(0, 0, -s.ElbowBend);
            p[arm + 3] = p[arm + 1] + dir * s.Arm;
            p[leg] = new Vector3(side * s.HipWidth, hips - 0.03f, 0);
            p[leg + 1] = new Vector3(side * s.HipWidth, 0.07f + (hips - 0.10f) * 0.5f, s.KneeBend);
            p[leg + 2] = new Vector3(side * s.HipWidth, 0.07f, 0);
            p[leg + 3] = new Vector3(side * s.HipWidth, 0.02f, 0.11f);
        }
        var rest = new RestSkeleton();
        var random = new Random(s.RollSeed);
        for (int i = 0; i < p.Length; i++)
        {
            if (s.Missing.Contains((Bone)i)) continue;
            var q = s.RollSeed < 0 ? Quaternion.Identity : RandomRotation(random);
            rest.Bones[i] = new Pose(p[i] * s.Scale, q);
        }
        return rest;
    }

    public static Quaternion RandomRotation(Random r)
    {
        float G() => (float)(Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble()));
        return Quaternion.Normalize(new Quaternion(G(), G(), G(), G()));
    }
}
