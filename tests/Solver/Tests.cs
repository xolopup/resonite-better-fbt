using System.Diagnostics;
using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt.Tests;

static class Tests
{
    const float Deg = MathF.PI / 180;
    static readonly LockMode[] Modes = [LockMode.Hip, LockMode.Head, LockMode.Both];
    static readonly Trackers[] Sets =
        [Trackers.All, Trackers.WithChest, Trackers.Basic, Trackers.Hips, Trackers.Feet, Trackers.None, Trackers.Chest, Trackers.Basic | Trackers.Knees | Trackers.Elbows];

    public static IEnumerable<Test> Parallel()
    {
        foreach (var (name, rest) in Skeletons.All)
        {
            yield return new($"rest gives rest / {name}", t => RestGivesRest(t, rest));
            yield return new($"poses / {name}", t => Poses(t, rest));
            yield return new($"random targets / {name}", t => RandomTargets(t, rest));
            yield return new($"degenerate / {name}", t => Degenerate(t, rest));
        }
        yield return new("quality against the posed body", Quality);
        yield return new("spine bend distribution", SpineDistribution);
        yield return new("no neck scrunch when compressed", Compression);
        yield return new("chest tracker roll", ChestRoll);
        yield return new("lock modes", LockModes);
        yield return new("shoulder follows elbow tracker", ShoulderFollowsElbow);
        yield return new("elbow and knee angle settings", AngleSettings);
        yield return new("twist spread", TwistSpread);
        yield return new("without hips tracker", WithoutHips);
        yield return new("out of reach", OutOfReach);
        yield return new("no world up", NoWorldUp);
        yield return new("no memory between frames", NoMemory);
        yield return new("bad input keeps last pose", BadInput);
        yield return new("missing required bone", MissingRequired);
        foreach (var s in (string[])["human", "short legs", "chibi", "random rolls 2", "straight", "no chest", "knees slightly back"])
            foreach (var test in Sweeps.For(s)) yield return test;
    }

    public static IEnumerable<Test> Alone()
    {
        yield return new("no allocation", NoAllocation);
        yield return new("solve time", SolveTime);
    }

    public static float Angle(Quaternion a, Quaternion b)
    {
        var d = Quaternion.Conjugate(a) * b;
        return 2 * MathF.Atan2(new Vector3(d.X, d.Y, d.Z).Length(), MathF.Abs(d.W));
    }

    public static HumanoidSolver Solver(RestSkeleton rest)
    {
        var s = new HumanoidSolver();
        s.SetSkeleton(rest);
        return s;
    }

    static float Size(RestSkeleton r) => (r.Bones[(int)Head]!.Value.Position - r.Bones[(int)LeftFoot]!.Value.Position).Length();
    static float Length(RestSkeleton r, Bone a, Bone b) => (r.Bones[(int)a]!.Value.Position - r.Bones[(int)b]!.Value.Position).Length();
    static Quaternion Delta(RestSkeleton r, SolvedPose p, Bone b) => p.Bones[(int)b].Rotation * Quaternion.Conjugate(r.Bones[(int)b]!.Value.Rotation);

    /// <summary>What must hold for any usable input: finite, bone lengths, output equals forward kinematics, exact rotations.</summary>
    static void Invariants(Test t, RestSkeleton rest, SolvedPose o, in SolveTargets g, string at)
    {
        float size = Size(rest);
        for (int i = 0; i < (int)Count; i++)
        {
            var b = o.Bones[i];
            if (rest.Bones[i] is not { } r) { t.Check(b == default, $"{at}: missing {(Bone)i} was written"); continue; }
            float magnitude = MathF.Max(size, b.Position.Length());
            t.Below(MathF.Abs(b.Rotation.Length() - 1), 1e-5f, $"{at} {(Bone)i} rotation length");
            if (i == 0) { t.Check(float.IsFinite(b.Position.LengthSquared()), $"{at}: hips not finite"); continue; }
            int p = Body.Parent(rest, i);
            var rp = rest.Bones[p]!.Value;
            var expected = o.Bones[p].Position + Vector3.Transform(Vector3.Transform(r.Position - rp.Position, Quaternion.Conjugate(rp.Rotation)), o.Bones[p].Rotation);
            t.Below((expected - b.Position).Length() / magnitude, 3e-6f, $"{at} {(Bone)i} differs from FK");
            t.Below(MathF.Abs((b.Position - o.Bones[p].Position).Length() - (r.Position - rp.Position).Length()) / magnitude, 3e-6f, $"{at} {(Bone)i} length");
        }
        t.Below(Angle(o.Bones[(int)Head].Rotation, g.Head.Rotation), 1e-3f, at + " head rotation");
        t.Below(Angle(o.Bones[(int)LeftHand].Rotation, g.LeftHand.Rotation), 1e-3f, at + " left hand rotation");
        t.Below(Angle(o.Bones[(int)RightHand].Rotation, g.RightHand.Rotation), 1e-3f, at + " right hand rotation");
        if (g.Hips is { } h) t.Below(Angle(o.Bones[0].Rotation, h.Rotation), 1e-3f, at + " hips rotation");
        if (g.LeftFoot is { } f) t.Below(Angle(o.Bones[(int)LeftFoot].Rotation, f.Rotation), 1e-3f, at + " left foot rotation");
        if (g.RightFoot is { } e) t.Below(Angle(o.Bones[(int)RightFoot].Rotation, e.Rotation), 1e-3f, at + " right foot rotation");
    }

    /// <summary>Limb end error beyond what the limb length explains, as a part of the limb length.</summary>
    static float LimbMiss(RestSkeleton rest, SolvedPose o, Bone upper, Vector3 target)
    {
        float a = Length(rest, upper, upper + 1), b = Length(rest, upper + 1, upper + 2);
        float distance = (target - o.Bones[(int)upper].Position).Length();
        float unreachable = MathF.Max(MathF.Max(0, distance - a - b), 1.1f * MathF.Abs(a - b) + 0.15f * (a + b) - distance);
        return MathF.Max(0, (o.Bones[(int)upper + 2].Position - target).Length() - MathF.Max(0, unreachable)) / (a + b);
    }

    static void Limbs(Test t, RestSkeleton rest, SolvedPose o, in SolveTargets g, string at, ref Worst worst)
    {
        worst.Add(LimbMiss(rest, o, LeftUpperArm, g.LeftHand.Position), at + " left hand");
        worst.Add(LimbMiss(rest, o, RightUpperArm, g.RightHand.Position), at + " right hand");
        if (g.LeftFoot is { } l) worst.Add(LimbMiss(rest, o, LeftUpperLeg, l.Position), at + " left foot");
        if (g.RightFoot is { } r) worst.Add(LimbMiss(rest, o, RightUpperLeg, r.Position), at + " right foot");
    }

    static void RestGivesRest(Test t, RestSkeleton rest)
    {
        var body = new Body(rest, new Joints());
        var solver = Solver(rest);
        var o = new SolvedPose();
        Worst p = default, r = default;
        foreach (var set in Sets)
            foreach (var mode in Modes)
            {
                t.Check(solver.Solve(body.Targets(set), new() { LockMode = mode }, 0.01f, o), $"{set} {mode} returned false");
                for (int i = 0; i < (int)Count; i++)
                {
                    if (rest.Bones[i] is not { } bone) continue;
                    p.Add((o.Bones[i].Position - bone.Position).Length() / Size(rest), $"{set} {mode} {(Bone)i}");
                    r.Add(Angle(o.Bones[i].Rotation, bone.Rotation) / Deg, $"{set} {mode} {(Bone)i}");
                }
            }
        t.Note = $"position {p}, degrees {r}";
        t.Below(p.Value, 2e-4f, "position / size " + p.Where);
        t.Below(r.Value, 0.2f, "degrees " + r.Where);
    }

    /// <summary>Every pose, tracker set and lock mode: invariants, head and hips per mode, limb ends.</summary>
    static void Poses(Test t, RestSkeleton rest)
    {
        var solver = Solver(rest);
        var o = new SolvedPose();
        Worst limb = default, headFree = default, headHip = default, hips = default;
        float size = Size(rest);
        foreach (var (name, joints) in Joints.Poses)
        {
            var body = new Body(rest, joints);
            foreach (var set in Sets)
                foreach (var mode in Modes)
                {
                    string at = $"{name} {set} {mode}";
                    var g = body.Targets(set);
                    t.Check(solver.Solve(g, new() { LockMode = mode }, 0.01f, o), at + " returned false");
                    Invariants(t, rest, o, g, at);
                    Limbs(t, rest, o, g, at, ref limb);
                    float head = (o.Bones[(int)Head].Position - g.Head.Position).Length() / size;
                    if (mode == LockMode.Hip && g.Hips is { } h)
                    {
                        headHip.Add(head, at);
                        hips.Add((o.Bones[0].Position - h.Position).Length() / size, at);
                    }
                    else headFree.Add(head, at);
                }
        }
        t.Note = $"head {headFree}, head in Hip {headHip}, limb end / limb length {limb}";
        t.Below(headFree.Value, 5e-6f, "head / size " + headFree.Where);
        t.Below(headHip.Value, 0.003f, "head in Hip mode / size " + headHip.Where);
        t.Below(hips.Value, 1e-6f, "hips in Hip mode " + hips.Where);
        t.Below(limb.Value, 0.0055f, "limb end / limb length " + limb.Where);
    }

    /// <summary>Targets with no relation to a real body. Invariants and limb ends still hold.</summary>
    static void RandomTargets(Test t, RestSkeleton rest)
    {
        var random = new Random(5);
        var solver = Solver(rest);
        var o = new SolvedPose();
        float size = Size(rest);
        Worst limb = default, head = default;
        Pose Any() => new(new Vector3(random.NextSingle() - 0.5f, random.NextSingle(), random.NextSingle() - 0.5f) * (1.5f * size), Skeletons.RandomRotation(random));
        Pose? Maybe() => random.Next(3) > 0 ? Any() : null;
        for (int n = 0; n < 6000; n++)
        {
            var g = new SolveTargets
            {
                Head = Any(), LeftHand = Any(), RightHand = Any(), Hips = Maybe(), Chest = Maybe(), LeftFoot = Maybe(), RightFoot = Maybe(),
                LeftElbow = Maybe(), RightElbow = Maybe(), LeftKnee = Maybe(), RightKnee = Maybe(),
            };
            var mode = Modes[n % 3];
            string at = $"#{n} {mode}";
            t.Check(solver.Solve(g, new() { LockMode = mode, SpineCurveKeep = random.NextSingle(), TwistSpread = random.NextSingle() }, 0.01f, o), at + " returned false");
            Invariants(t, rest, o, g, at);
            Limbs(t, rest, o, g, at, ref limb);
            if (mode != LockMode.Hip || g.Hips is null) head.Add((o.Bones[(int)Head].Position - g.Head.Position).Length() / size, at);
        }
        t.Note = $"head {head}, limb {limb}";
        t.Below(head.Value, 5e-6f, "head / size " + head.Where);
        t.Below(limb.Value, 0.0055f, "limb end / limb length " + limb.Where);
    }

    static void Degenerate(Test t, RestSkeleton rest)
    {
        var solver = Solver(rest);
        var o = new SolvedPose();
        var bones = rest.Bones;
        var id = Quaternion.Identity;
        var body = new Body(rest, Joints.Get("sit"));
        int n = 0;
        void Try(string what, SolveTargets g)
        {
            foreach (var mode in Modes)
            {
                n++;
                t.Check(solver.Solve(g, new() { LockMode = mode }, 0, o), $"{what} {mode} returned false");
                Invariants(t, rest, o, g, $"{what} {mode}");
            }
        }

        // Everything at one point, at the origin and at the head.
        foreach (var at in (Vector3[])[Vector3.Zero, bones[(int)Head]!.Value.Position])
        {
            var p = new Pose(at, id);
            Try("one point", new() { Head = p, LeftHand = p, RightHand = p, Hips = p, Chest = p, LeftFoot = p, RightFoot = p, LeftElbow = p, RightElbow = p, LeftKnee = p, RightKnee = p });
            Try("one point, hands only", new() { Head = p, LeftHand = p, RightHand = p });
        }
        // Limb targets exactly on their roots; joints exactly on the limb axis.
        foreach (var set in Sets)
        {
            var g = body.Targets(set);
            g.LeftHand = body[LeftUpperArm]; g.RightHand = body[RightUpperArm];
            if (g.LeftFoot is not null) { g.LeftFoot = body[LeftUpperLeg]; g.RightFoot = body[RightUpperLeg]; }
            Try($"limb ends on roots {set}", g);
            g = body.Targets(set);
            if (g.LeftElbow is not null) g.LeftElbow = g.RightElbow = body[LeftUpperArm];
            if (g.LeftKnee is not null) { g.LeftKnee = body[LeftUpperLeg]; g.RightKnee = body[RightFoot]; }
            Try($"joints on the axis {set}", g);
            // Opposite orientations, where the shortest rotation is not unique.
            g = body.Targets(set);
            foreach (var axis in (Vector3[])[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ])
            {
                g.Head = g.Head with { Rotation = Quaternion.CreateFromAxisAngle(axis, MathF.PI) * g.Head.Rotation };
                g.LeftHand = g.LeftHand with { Rotation = Quaternion.CreateFromAxisAngle(axis, MathF.PI) * g.LeftHand.Rotation };
                Try($"opposite {axis} {set}", g);
            }
            // Far away.
            g = body.Targets(set);
            g.LeftHand = new(new(1e4f, 0, 0), id);
            Try($"far hand {set}", g);
        }
        t.Note = n + " solves";
    }

    /// <summary>Joints that have no tracker, compared with the body the targets came from.</summary>
    static void Quality(Test t)
    {
        Worst elbow = default, knee = default, chest = default, elbowTracked = default, kneeTracked = default;
        float meanElbow = 0, meanKnee = 0;
        int n = 0;
        foreach (var name in (string[])["human", "short legs", "random rolls", "a-pose", "straight", "knees slightly back"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            var o = new SolvedPose();
            foreach (var (pose, joints) in Joints.Poses)
            {
                var body = new Body(rest, joints);
                foreach (var set in (Trackers[])[Trackers.Basic, Trackers.All])
                    foreach (var mode in Modes)
                    {
                        solver.Solve(body.Targets(set), new() { LockMode = mode }, 0.01f, o);
                        string at = $"{name}, {pose}, {mode}";
                        float Off(Bone b, Bone root, Bone tip) => (o.Bones[(int)b].Position - body.P[(int)b]).Length() / (Length(rest, root, b) + Length(rest, b, tip));
                        bool all = set == Trackers.All;
                        ref var e = ref all ? ref elbowTracked : ref elbow;
                        ref var k = ref all ? ref kneeTracked : ref knee;
                        e.Add(Off(LeftLowerArm, LeftUpperArm, LeftHand), at);
                        e.Add(Off(RightLowerArm, RightUpperArm, RightHand), at);
                        k.Add(Off(LeftLowerLeg, LeftUpperLeg, LeftFoot), at);
                        k.Add(Off(RightLowerLeg, RightUpperLeg, RightFoot), at);
                        if (!all && mode == LockMode.Head)
                        {
                            meanElbow += Off(LeftLowerArm, LeftUpperArm, LeftHand);
                            meanKnee += Off(LeftLowerLeg, LeftUpperLeg, LeftFoot);
                            n++;
                        }
                        if (!all) chest.Add(Angle(Delta(rest, o, UpperChest), body.D[(int)UpperChest]) / Deg, at);
                    }
            }
        }
        t.Note = $"\n       elbow / arm {elbow}, mean {meanElbow / n:0.000}\n       knee / leg {knee}, mean {meanKnee / n:0.000}\n       tracked elbow {elbowTracked}\n       tracked knee {kneeTracked}\n       chest degrees without tracker {chest}";
        t.Below(elbow.Value, 0.22f, "elbow " + elbow.Where);
        t.Below(knee.Value, 0.1f, "knee " + knee.Where);
        t.Below(elbowTracked.Value, 0.06f, "tracked elbow " + elbowTracked.Where);
        t.Below(kneeTracked.Value, 0.06f, "tracked knee " + kneeTracked.Where);
        t.Below(chest.Value, 35, "chest " + chest.Where);
    }

    static float[] SpineJoints(RestSkeleton rest, SolvedPose o)
    {
        var bones = Enumerable.Range(0, (int)Head + 1).Where(i => rest.Bones[i] is not null).ToArray();
        return bones.Zip(bones.Skip(1), (a, b) => Angle(Delta(rest, o, (Bone)a), Delta(rest, o, (Bone)b)) / Deg).ToArray();
    }

    static void SpineDistribution(Test t)
    {
        Worst share = default;
        foreach (var name in (string[])["human", "short legs", "chibi", "random rolls", "straight"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            var o = new SolvedPose();
            var start = new Body(rest, new Joints());
            float spine = Length(rest, Hips, Head);
            void Look(string what, SolveTargets g)
            {
                foreach (var mode in Modes)
                {
                    solver.Solve(g, new() { LockMode = mode }, 0.01f, o);
                    var j = SpineJoints(rest, o);
                    float sum = j.Sum();
                    if (sum > 15) share.Add(j.Max() / sum, $"{name}, {what}, {mode}: {string.Join(" ", j.Select(x => x.ToString("0")))}");
                }
            }
            foreach (var (pose, joints) in Joints.Poses) Look(pose, new Body(rest, joints).Targets(Trackers.Basic));
            foreach (var d in (Vector3[])[new(0.3f, -0.05f, 0), new(-0.3f, -0.05f, 0), new(0, -0.1f, 0.4f), new(0, -0.05f, -0.25f), new(0, -0.15f, 0), new(0, -0.25f, 0)])
            {
                var g = start.Targets(Trackers.Basic);
                g.Head = g.Head with { Position = g.Head.Position + d * spine };
                Look($"head moved {d}", g);
            }
        }
        t.Note = "largest share of one joint " + share;
        t.Below(share.Value, 0.5f, share.Where);
    }

    static void Compression(Test t)
    {
        Worst neck = default, joint = default;
        foreach (var name in (string[])["human", "short legs", "chibi", "straight"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            var o = new SolvedPose();
            float spine = Length(rest, Hips, Head);
            foreach (var mode in Modes)
                for (float down = 0; down <= 0.25f; down += 0.01f)
                {
                    var g = new Body(rest, new Joints()).Targets(Trackers.Basic);
                    g.Head = g.Head with { Position = g.Head.Position - new Vector3(0, down * spine, 0) };
                    solver.Solve(g, new() { LockMode = mode }, 0.01f, o);
                    string at = $"{name} {mode} {down:0.00}";
                    neck.Add(Angle(Delta(rest, o, Neck), Quaternion.Identity) / Deg, at);
                    joint.Add(SpineJoints(rest, o).Max(), at);
                    if (mode == LockMode.Hip && down < 0.17f) t.Below((o.Bones[(int)Head].Position - g.Head.Position).Length() / spine, 0.005f, at + " head");
                    // The back rounds, it does not cave in.
                    if (down > 0.05f && mode != LockMode.Head)
                        t.Check(o.Bones[(int)UpperChest].Position.Z < o.Bones[0].Position.Z, at + " bulges forward");
                }
        }
        t.Note = $"neck tilt {neck}, joint {joint}";
        t.Below(neck.Value, 60, "neck tilt " + neck.Where);
        t.Below(joint.Value, 60, "joint " + joint.Where);
    }

    static void ChestRoll(Test t)
    {
        Worst w = default;
        foreach (var name in (string[])["human", "short legs", "random rolls", "no upper chest", "no chest"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            var o = new SolvedPose();
            var bone = rest.Bones[(int)Chest] is null ? Spine : Chest;
            foreach (var mode in Modes)
                foreach (float roll in (float[])[-40, -15, 20, 40])
                    foreach (var pose in (string[])["rest", "sit", "lying on left side", "bow"])
                    {
                        var body = new Body(rest, Joints.Get(pose));
                        var g = body.Targets(Trackers.WithChest);
                        g.Chest = g.Chest!.Value with { Rotation = Quaternion.Normalize(body.D[0] * Joints.Q(0, 0, roll) * Quaternion.Conjugate(body.D[0]) * g.Chest.Value.Rotation) };
                        solver.Solve(g, new() { LockMode = mode }, 0.01f, o);
                        float off = Angle(o.Bones[(int)bone].Rotation, g.Chest.Value.Rotation) / Deg;
                        w.Add(off, $"{name} {pose} {mode} {roll}");
                    }
        }
        t.Note = "degrees off " + w;
        t.Below(w.Value, 0.1f, w.Where);
    }

    static void LockModes(Test t)
    {
        foreach (var name in (string[])["human", "short legs", "chibi", "random rolls"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            var o = new SolvedPose();
            float spine = Length(rest, Hips, Head);
            foreach (var pose in (string[])["rest", "lying on back"])
            {
                var body = new Body(rest, Joints.Get(pose));
                var up = Vector3.Transform(Vector3.UnitY, body.D[0]);
                float natural = (body.P[(int)Head] - body.P[0]).Length();
                foreach (float stretch in (float[])[-0.4f, -0.12f, 0, 0.1f, 0.5f])
                    foreach (var mode in Modes)
                    {
                        string at = $"{name} {pose} {stretch} {mode}";
                        var g = body.Targets(Trackers.Basic);
                        g.Head = g.Head with { Position = g.Head.Position + up * stretch * spine };
                        g.LeftFoot = g.RightFoot = null;
                        solver.Solve(g, new() { LockMode = mode }, 0.01f, o);
                        var hips = o.Bones[0].Position;
                        var head = o.Bones[(int)Head].Position;
                        float moved = (hips - body.P[0]).Length() / spine, miss = (head - g.Head.Position).Length() / spine;
                        switch (mode)
                        {
                            case LockMode.Hip:
                                t.Below(moved, 1e-5f, at + " hips moved");
                                if (stretch == 0.5f) t.Check(miss > 0.4f, at + " head cannot be reached, but is");
                                if (MathF.Abs(stretch) < 0.13f && stretch <= 0) t.Below(miss, 0.005f, at + " head");
                                break;
                            case LockMode.Head:
                                t.Below(miss, 1e-5f, at + " head");
                                t.Below(MathF.Abs((head - hips).Length() - natural) / spine, 0.004f, at + " spine length");
                                var line = Vector3.Normalize(g.Head.Position - body.P[0]);
                                t.Below(Vector3.Cross(line, head - hips).Length() / spine, 0.001f, at + " off the line");
                                break;
                            default:
                                t.Below(miss, 1e-5f, at + " head");
                                if (stretch is -0.12f or 0) t.Below(moved, 0.006f, at + " hips moved");
                                else t.Below(MathF.Abs(moved - (stretch > 0 ? stretch : -stretch - 0.25f * (1 - Length(rest, Hips, Spine) / spine))), 0.03f, at + " hips move only what the spine cannot do");
                                break;
                        }
                    }
            }
        }
    }

    static void ShoulderFollowsElbow(Test t)
    {
        var rest = Skeletons.Get("human");
        var solver = Solver(rest);
        var with = new SolvedPose();
        var without = new SolvedPose();
        // A shrug: the whole arm is 4 cm higher than the shoulder bone allows without moving.
        var g = new Body(rest, Joints.Get("head turned")).Targets(Trackers.WithChest | Trackers.Elbows);
        var up = new Vector3(0, 0.04f, 0);
        g.LeftHand = g.LeftHand with { Position = g.LeftHand.Position + up };
        g.LeftElbow = g.LeftElbow!.Value with { Position = g.LeftElbow.Value.Position + up };
        solver.Solve(g, new(), 0.01f, with);
        float rise = with.Bones[(int)LeftUpperArm].Position.Y - with.Bones[(int)RightUpperArm].Position.Y;
        float error = (with.Bones[(int)LeftLowerArm].Position - g.LeftElbow.Value.Position).Length();
        g.LeftElbow = null;
        solver.Solve(g, new(), 0.01f, without);
        float riseWithout = without.Bones[(int)LeftUpperArm].Position.Y - without.Bones[(int)RightUpperArm].Position.Y;
        t.Note = $"shoulder up {rise * 1000:0} mm with elbow tracker, {riseWithout * 1000:0} mm without; elbow error {error * 1000:0.0} mm";
        t.Check(rise > 0.02f, "shoulder rose only " + rise);
        t.Check(rise > riseWithout + 0.01f, "elbow tracker does not matter");
        t.Below(error, 0.015f, "elbow");
        solver.Solve(g, new() { ShoulderWeight = 0 }, 0.01f, without);
        t.Below(Angle(without.Bones[(int)LeftShoulder].Rotation, without.Bones[(int)UpperChest].Rotation), 1e-3f, "weight 0 still turns the shoulder");
    }

    static void AngleSettings(Test t)
    {
        var rest = Skeletons.Get("human");
        var solver = Solver(rest);
        SolvedPose a = new(), b = new();
        var g = new Body(rest, Joints.Get("sit")).Targets(Trackers.Basic);
        solver.Solve(g, new(), 0.01f, a);
        solver.Solve(g, new() { ElbowAngleOffset = 25, KneeAngleOffset = 25 }, 0.01f, b);
        foreach (var (bone, side) in ((Bone, int)[])[(LeftLowerArm, -1), (RightLowerArm, 1), (LeftLowerLeg, -1), (RightLowerLeg, 1)])
            t.Check((b.Bones[(int)bone].Position.X - a.Bones[(int)bone].Position.X) * side > 0.02f, $"{bone} did not move out");
        var tracked = new Body(rest, Joints.Get("sit")).Targets(Trackers.All);
        solver.Solve(tracked, new(), 0.01f, a);
        solver.Solve(tracked, new() { ElbowAngleOffset = 25, KneeAngleOffset = 25 }, 0.01f, b);
        t.Check(a.Bones.SequenceEqual(b.Bones), "offsets change tracked joints");
    }

    static void TwistSpread(Test t)
    {
        var rest = Skeletons.Get("human");
        var solver = Solver(rest);
        var o = new SolvedPose();
        var g = new Body(rest, new Joints().Arms(0, 0, 0, 30)).Targets(Trackers.WithChest);
        float Forearm(float spread, float wrist)
        {
            var h = g;
            var along = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, g.RightHand.Rotation));
            h.RightHand = h.RightHand with { Rotation = Quaternion.CreateFromAxisAngle(along, wrist * Deg) * h.RightHand.Rotation };
            solver.Solve(h, new() { TwistSpread = spread }, 0.01f, o);
            var rel = Quaternion.Conjugate(o.Bones[(int)RightLowerArm].Rotation) * o.Bones[(int)RightHand].Rotation;
            return 2 * MathF.Atan2(MathF.Abs(rel.X), MathF.Abs(rel.W)) / Deg;
        }
        float none = Forearm(0, 80), spread = Forearm(1, 80);
        t.Note = $"twist left at the wrist for 80 degrees: {none:0} without spread, {spread:0} with";
        t.Check(spread < 0.65f * none, "twist is not spread");
    }

    /// <summary>Head and hands only, and feet without hips: the body stays under the head and the feet on the floor.</summary>
    static void WithoutHips(Test t)
    {
        foreach (var name in (string[])["human", "short legs", "chibi", "random rolls"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            var o = new SolvedPose();
            float spine = Length(rest, Hips, Head), floor = rest.Bones[(int)LeftFoot]!.Value.Position.Y;
            foreach (var set in (Trackers[])[Trackers.None, Trackers.Feet])
                foreach (var (what, down, pitch, yaw) in ((string, float, float, float)[])[("looks down", 0, 70, 0), ("looks up", 0, -45, 0), ("turns", 0, 0, 60), ("crouches", 0.3f, 10, 0)])
                {
                    string at = $"{name} {set} {what}";
                    var g = new Body(rest, new Joints()).Targets(set);
                    var turn = Joints.Q(pitch, yaw, 0);
                    g.Head = new(g.Head.Position - new Vector3(0, down * rest.Bones[0]!.Value.Position.Y, 0), turn * g.Head.Rotation);
                    solver.Solve(g, new(), 0.01f, o);
                    var hips = o.Bones[0].Position;
                    var up = Vector3.Transform(Vector3.UnitY, Delta(rest, o, Hips));
                    t.Below(MathF.Acos(Math.Clamp(up.Y, -1, 1)) / Deg, 25, at + " hips tilt");
                    var offset = g.Head.Position - hips;
                    t.Below(new Vector2(offset.X, offset.Z).Length() / spine, 0.35f, at + " hips not under the head");
                    t.Check(offset.Y > 0.6f * spine, at + " hips not below the head");
                    foreach (var foot in (Bone[])[LeftFoot, RightFoot])
                        t.Below(MathF.Abs(o.Bones[(int)foot].Position.Y - floor) / spine, 0.03f, at + $" {foot} not on the floor");
                    foreach (var side in (Bone[])[LeftUpperLeg, RightUpperLeg])
                    {
                        var forward = Vector3.Transform(Vector3.UnitZ, Delta(rest, o, Hips));
                        var knee = o.Bones[(int)side + 1].Position - (o.Bones[(int)side].Position + o.Bones[(int)side + 2].Position) / 2;
                        t.Check(Vector3.Dot(knee, forward) > -0.01f * spine, at + $" {side} knee backwards");
                    }
                }
        }
    }

    /// <summary>What lies out of reach is met as far as the higher priorities allow.</summary>
    static void OutOfReach(Test t)
    {
        var rest = Skeletons.Get("human");
        var solver = Solver(rest);
        var o = new SolvedPose();
        float arm = Length(rest, LeftUpperArm, LeftLowerArm) + Length(rest, LeftLowerArm, LeftHand);
        float Miss(SolveTargets g, Bone b, Vector3 target, SolverSettings s)
        {
            solver.Solve(g, s, 0.01f, o);
            t.Below((o.Bones[(int)Head].Position - g.Head.Position).Length(), 1e-5f, "head gave way");
            return (o.Bones[(int)b].Position - target).Length();
        }

        // A hand 10 cm too far forward: shoulder and torso help.
        var g = new Body(rest, Joints.Get("rest")).Targets(Trackers.Basic);
        g.RightHand = g.RightHand with { Position = rest.Bones[(int)RightUpperArm]!.Value.Position + new Vector3(0, 0, arm + 0.10f) };
        float hand = Miss(g, RightHand, g.RightHand.Position, new() { LockMode = LockMode.Both });
        // A foot 10 cm too far to the side: the hips help, the head stays.
        var f = new Body(rest, Joints.Get("rest")).Targets(Trackers.Basic);
        var leg = rest.Bones[(int)RightFoot]!.Value.Position - rest.Bones[(int)RightUpperLeg]!.Value.Position;
        f.RightFoot = f.RightFoot!.Value with { Position = rest.Bones[(int)RightUpperLeg]!.Value.Position + Vector3.Transform(leg, Joints.Q(0, 0, 70)) * (1 + 0.10f / leg.Length()) };
        float foot = Miss(f, RightFoot, f.RightFoot.Value.Position, new() { LockMode = LockMode.Head });
        t.Note = $"100 mm too far: hand misses {hand * 1000:0} mm, foot {foot * 1000:0} mm";
        t.Below(hand, 0.03f, "hand");
        t.Below(foot, 0.06f, "foot");
    }

    /// <summary>With hips and feet tracked, turning all targets turns the result and changes nothing else.</summary>
    static void NoWorldUp(Test t)
    {
        var random = new Random(3);
        Worst w = default;
        foreach (var name in (string[])["human", "short legs", "random rolls 2", "chibi"])
        {
            var rest = Skeletons.Get(name);
            var solver = Solver(rest);
            SolvedPose a = new(), b = new();
            foreach (var (pose, joints) in Joints.Poses)
                foreach (var set in (Trackers[])[Trackers.Basic, Trackers.All])
                    foreach (var mode in Modes)
                    {
                        var q = Skeletons.RandomRotation(random);
                        Pose Turn(Pose p) => new(Vector3.Transform(p.Position, q), Quaternion.Normalize(q * p.Rotation));
                        Pose? TurnMaybe(Pose? p) => p is { } x ? Turn(x) : null;
                        var g = new Body(rest, joints).Targets(set);
                        var turned = new SolveTargets
                        {
                            Head = Turn(g.Head), LeftHand = Turn(g.LeftHand), RightHand = Turn(g.RightHand), Hips = TurnMaybe(g.Hips), Chest = TurnMaybe(g.Chest),
                            LeftFoot = TurnMaybe(g.LeftFoot), RightFoot = TurnMaybe(g.RightFoot), LeftElbow = TurnMaybe(g.LeftElbow),
                            RightElbow = TurnMaybe(g.RightElbow), LeftKnee = TurnMaybe(g.LeftKnee), RightKnee = TurnMaybe(g.RightKnee),
                        };
                        solver.Solve(g, new() { LockMode = mode }, 0.01f, a);
                        solver.Solve(turned, new() { LockMode = mode }, 0.01f, b);
                        for (int i = 0; i < (int)Count; i++)
                            if (rest.Bones[i] is not null)
                                w.Add((Turn(a.Bones[i]).Position - b.Bones[i].Position).Length() / Size(rest), $"{name} {pose} {set} {mode} {(Bone)i}");
                    }
        }
        t.Note = "difference / size " + w;
        t.Below(w.Value, 0.001f, w.Where);
    }

    /// <summary>The result depends on the targets alone, so frame rate and history cannot matter.</summary>
    static void NoMemory(Test t)
    {
        var rest = Skeletons.Get("human");
        var used = Solver(rest);
        SolvedPose a = new(), b = new();
        foreach (var (pose, joints) in Joints.Poses)
            foreach (var set in Sets)
            {
                var g = new Body(rest, joints).Targets(set);
                used.Solve(g, new(), 0.03f, a);
                Solver(rest).Solve(g, new(), 0.001f, b);
                t.Check(a.Bones.SequenceEqual(b.Bones), $"{pose} {set} depends on history");
            }
    }

    static void BadInput(Test t)
    {
        var rest = Skeletons.Get("random rolls");
        var solver = Solver(rest);
        SolvedPose o = new(), good = new();
        var nan = new Pose(new(0, float.NaN, 0), Quaternion.Identity);
        var infinite = new Pose(new(float.PositiveInfinity, 0, 0), Quaternion.Identity);
        var turnNan = new Pose(Vector3.Zero, new(0, 0, float.NaN, 1));
        Pose zero = default, huge = new(new(1e30f, 0, 0), Quaternion.Identity);
        var g = new Body(rest, Joints.Get("sit")).Targets(Trackers.All);

        t.Check(!solver.Solve(g with { Head = nan }, new(), 0.01f, o), "NaN head accepted");
        for (int i = 0; i < (int)Count; i++) t.Below(Angle(o.Bones[i].Rotation, rest.Bones[i]!.Value.Rotation), 1e-3f, "before any good pose: rest expected");

        solver.Solve(g, new(), 0.01f, good);
        foreach (var bad in (Pose[])[nan, infinite, turnNan, zero, huge])
        {
            foreach (var h in (SolveTargets[])[g with { Head = bad }, g with { LeftHand = bad }, g with { RightHand = bad }])
            {
                Array.Clear(o.Bones);
                if (solver.Solve(h, new(), 0.01f, o)) t.Check(bad == huge, "accepted " + bad);
                else t.Check(o.Bones.SequenceEqual(good.Bones), "last good pose lost for " + bad);
                t.Check(o.Bones.All(b => float.IsFinite(b.Position.LengthSquared()) && MathF.Abs(b.Rotation.Length() - 1) < 1e-4f), "bad output for " + bad);
                solver.Solve(g, new(), 0.01f, good);
            }
            if (bad == huge) continue;
            SolvedPose without = new();
            t.Check(solver.Solve(g with { Hips = bad, Chest = bad, LeftFoot = bad, LeftElbow = bad, RightKnee = bad }, new(), 0.01f, o), "optional target refused");
            solver.Solve(g with { Hips = null, Chest = null, LeftFoot = null, LeftElbow = null, RightKnee = null }, new(), 0.01f, without);
            t.Check(o.Bones.SequenceEqual(without.Bones), "unusable optional target is not the same as none");
            solver.Solve(g, new(), 0.01f, good);
        }
        t.Check(solver.Solve(g, new() { ShoulderWeight = float.NaN, SoftReach = float.NaN, TwistSpread = float.NaN, SpineCurveKeep = float.NaN, ElbowAngleOffset = float.NaN, KneeAngleOffset = float.NaN }, float.NaN, o), "NaN settings");
        t.Check(o.Bones.SequenceEqual(good.Bones), "NaN settings differ from the defaults");
    }

    static void MissingRequired(Test t)
    {
        foreach (var b in (Bone[])[Hips, Head, LeftHand, RightLowerLeg])
        {
            var rest = new RestSkeleton();
            Skeletons.Get("human").Bones.CopyTo(rest.Bones, 0);
            rest.Bones[(int)b] = null;
            t.Check(!Solver(rest).Solve(default, new(), 0, new()), $"solved without {b}");
        }
    }

    static void NoAllocation(Test t)
    {
        var rest = Skeletons.Get("human");
        var solver = Solver(rest);
        var o = new SolvedPose();
        var settings = Modes.Select(m => new SolverSettings { LockMode = m }).ToArray();
        var targets = Joints.Poses.SelectMany(p => Sets.Select(s => new Body(rest, p.J).Targets(s))).ToArray();
        void All() { foreach (var g in targets) foreach (var s in settings) solver.Solve(g, s, 0.01f, o); }
        All();
        long before = GC.GetAllocatedBytesForCurrentThread();
        All();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        t.Note = $"{bytes} bytes in {targets.Length * 3} solves";
        t.Check(bytes == 0, "allocates");
    }

    static void SolveTime(Test t)
    {
        var rest = Skeletons.Get("human");
        var solver = Solver(rest);
        var o = new SolvedPose();
        foreach (var set in (Trackers[])[Trackers.Basic, Trackers.All])
        {
            var targets = Joints.Poses.Select(p => new Body(rest, p.J).Targets(set)).ToArray();
            foreach (var mode in Modes)
            {
                var s = new SolverSettings { LockMode = mode };
                double best = double.MaxValue;
                for (int round = 0; round < 40; round++)
                {
                    long start = Stopwatch.GetTimestamp();
                    for (int i = 0; i < 50; i++) foreach (var g in targets) solver.Solve(g, s, 0.01f, o);
                    best = Math.Min(best, Stopwatch.GetElapsedTime(start).TotalMicroseconds / (50 * targets.Length));
                }
                t.Note += $"{set} {mode} {best:0.0} us; ";
                t.Below((float)best, 100, $"{set} {mode} microseconds");
            }
        }
    }
}
