using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt.Tests;

/// <summary>
/// Moves targets in small steps and compares the change of the output with the change of the input. The ratio is the
/// largest bone turn (radians) or bone move (in body heights), divided by the largest target turn or move in the same
/// units. A flip shows up as a ratio in the thousands, because its size does not shrink with the step. The limits near
/// 100 are for a limb or the spine getting straight, where 1 mm of reach is worth degrees of bend.
/// While a hand or foot target is within <see cref="Inside"/> limb lengths of the shoulder or hip, that limb is left out:
/// the direction of the limb is lost there. "hand into the shoulder" looks at that zone alone.
/// </summary>
static class Sweeps
{
    const float Turn = 2 * MathF.PI;
    const float Inside = 0.15f;

    public static IEnumerable<Test> For(string name)
    {
        var rest = Skeletons.Get(name);
        float spine = Distance(rest, Hips, Head), arm = Distance(rest, LeftUpperArm, LeftLowerArm) + Distance(rest, LeftLowerArm, LeftHand);
        Pose At(Bone b) => rest.Bones[(int)b]!.Value;

        Test Make(string what, float limit, IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> paths, params Trackers[] sets) =>
            new($"sweep {what} / {name}", t => Run(t, rest, limit, paths.ToArray(), sets, what != "hand into the shoulder"));

        // From pose to pose, through every pair, so all kinds of in-between shapes are crossed.
        yield return Make("between poses", 25, Pairs(), Trackers.Basic, Trackers.All, Trackers.WithChest);

        yield return Make("whole body turned over", 12, Whole(), Trackers.Basic, Trackers.All);

        // The head goes through the spine's reach: pushed down to the hips and pulled away.
        yield return Make("head up and down", 90, HeadPaths(), Trackers.Basic, Trackers.WithChest);

        yield return Make("head turning", 12, HeadTurns(170), Trackers.Basic, Trackers.WithChest);

        // The whole body hangs from the head here, so arms near full reach move more.
        yield return Make("head turning without trackers", 60, HeadTurns(120), Trackers.None, Trackers.Feet);

        yield return Make("hand circles", 60, HandCircles(), Trackers.Basic);

        yield return Make("arm stretching", 60, Stretch(0.15f, 1.2f), Trackers.Basic, Trackers.Basic | Trackers.Elbows);

        // Closer than an eighth of the arm is inside the body. The direction of the arm is lost there, so it turns fast.
        yield return Make("hand into the shoulder", 400, Stretch(0, 0.15f), Trackers.Basic, Trackers.Basic | Trackers.Elbows);

        yield return Make("foot paths", 40, FeetPaths(), Trackers.Basic, Trackers.Basic | Trackers.Knees);

        yield return Make("wrist and ankle turning", 12, EndTurns(), Trackers.Basic);

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> Pairs()
        {
            foreach (var (_, a) in Joints.Poses)
                foreach (var (_, b) in Joints.Poses)
                    if (!ReferenceEquals(a, b) && Array.FindIndex(Joints.Poses, p => ReferenceEquals(p.J, a)) < Array.FindIndex(Joints.Poses, p => ReferenceEquals(p.J, b)))
                        yield return s => (Joints.Mix(a, b, s), null);
        }

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> Whole()
        {
            foreach (var pose in (string[])["rest", "sit", "deep crouch", "bow", "cross-legged"])
                foreach (var axis in (Vector3[])[Vector3.UnitX, Vector3.UnitZ, Vector3.Normalize(new(1, 1, 1))])
                    yield return s => (Joints.Mix(Joints.Get(pose), Joints.Get(pose), 0).Whole(Quaternion.CreateFromAxisAngle(axis, s * Turn)), null);
        }

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> HeadPaths()
        {
            foreach (var pose in (string[])["rest", "sit", "lying on right side", "chest leaning"])
                foreach (var to in (Vector3[])[new(0, 1, 0), new(0.4f, 0.9f, 0), new(0, 0.9f, 0.5f), new(-0.3f, 0.8f, -0.4f)])
                    yield return s => (Joints.Get(pose), g =>
                    {
                        var dir = Vector3.Transform(Vector3.Normalize(to), Joints.Get(pose).Local[0]);
                        return g with { Head = g.Head with { Position = g.Hips!.Value.Position + dir * spine * (0.35f + s) } };
                    });
        }

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> HeadTurns(float yaw)
        {
            yield return s => (new Joints(), g => TurnHead(g, 0, yaw * (2 * s - 1), 0));
            yield return s => (new Joints(), g => TurnHead(g, -100 + 200 * s, 0, 0));
            yield return s => (new Joints(), g => TurnHead(g, 0, 0, -100 + 200 * s));
            yield return s => (new Joints(), g => TurnHead(g, 60, -100 + 200 * s, 0));
            yield return s => (Joints.Get("lying on back"), g => TurnHead(g, -90, 0, -80 + 160 * s));
        }

        SolveTargets TurnHead(SolveTargets g, float x, float y, float z) =>
            g with { Head = g.Head with { Rotation = Joints.Q(x, y, z) * At(Bone.Head).Rotation } };

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> HandCircles()
        {
            // Arcs around the shoulder, from up and behind over the head, the front and below to behind the back. The gap is
            // straight back at shoulder height, where the elbow side is not defined and no arm gets.
            foreach (float radius in (float[])[0.45f, 0.75f, 0.95f])
                for (int n = 0; n < 8; n++)
                {
                    float tilt = (-70 + 140 * n / 7f) * MathF.PI / 180;
                    foreach (var turn in (float[])[0, 90])
                        yield return s => (new Joints(), g =>
                        {
                            float a = (-50 + 295 * s) * MathF.PI / 180;
                            var v = new Vector3(MathF.Sin(tilt), MathF.Cos(a) * MathF.Cos(tilt), MathF.Sin(a) * MathF.Cos(tilt));
                            var rotation = Joints.Q(turn, 0, 0);
                            return g with
                            {
                                RightHand = new(At(RightUpperArm).Position + v * radius * arm, rotation * At(RightHand).Rotation),
                                LeftHand = new(At(LeftUpperArm).Position + v with { X = -v.X } * radius * arm, rotation * At(LeftHand).Rotation),
                            };
                        });
                }
        }

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> Stretch(float from, float range)
        {
            foreach (var pose in (string[])["rest", "sit", "arms overhead", "arms behind", "bow"])
                yield return s => (Joints.Get(pose), g =>
                {
                    var body = new Body(rest, Joints.Get(pose));
                    SolveTargets o = g;
                    var l = body.P[(int)LeftUpperArm];
                    var r = body.P[(int)RightUpperArm];
                    float scale = (from + range * s) * arm;
                    o.LeftHand = g.LeftHand with { Position = l + Vector3.Normalize(g.LeftHand.Position - l) * scale };
                    o.RightHand = g.RightHand with { Position = r + Vector3.Normalize(g.RightHand.Position - r) * scale };
                    return o;
                });
        }

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> FeetPaths()
        {
            float leg = Distance(rest, LeftUpperLeg, LeftLowerLeg) + Distance(rest, LeftLowerLeg, LeftFoot);
            foreach (float radius in (float[])[0.4f, 0.8f, 0.97f])
                foreach (float side in (float[])[-0.3f, 0, 0.3f, 0.6f])
                    yield return s => (new Joints(), g =>
                    {
                        // From far behind, through standing, to straight up in front.
                        float a = (-80 + 230 * s) * MathF.PI / 180;
                        var v = Vector3.Normalize(new Vector3(side, -MathF.Cos(a), MathF.Sin(a)));
                        return g with { RightFoot = new(At(RightUpperLeg).Position + v * radius * leg, Joints.Q(-a * 57.3f, 0, 0) * At(RightFoot).Rotation) };
                    });
            // Straight stretch out of reach.
            yield return s => (new Joints(), g => g with { RightFoot = At(RightFoot) with { Position = At(RightUpperLeg).Position - new Vector3(0, (0.1f + 1.2f * s) * leg, 0) } });
        }

        IEnumerable<Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>> EndTurns()
        {
            foreach (var pose in (string[])["sit", "rest", "arms overhead"])
                foreach (var axis in (Vector3[])[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ])
                    yield return s => (Joints.Get(pose), g =>
                    {
                        var q = Quaternion.CreateFromAxisAngle(axis, s * Turn);
                        return g with
                        {
                            RightHand = g.RightHand with { Rotation = q * g.RightHand.Rotation }, LeftHand = g.LeftHand with { Rotation = q * g.LeftHand.Rotation },
                            RightFoot = g.RightFoot!.Value with { Rotation = q * g.RightFoot.Value.Rotation },
                        };
                    });
        }
    }

    static float Distance(RestSkeleton r, Bone a, Bone b) => (r.Bones[(int)a]!.Value.Position - r.Bones[(int)b]!.Value.Position).Length();

    static void Run(Test t, RestSkeleton rest, float limit, Func<float, (Joints, Func<SolveTargets, SolveTargets>?)>[] paths, Trackers[] sets, bool skipInside)
    {
        const int steps = 1500;
        float size = Distance(rest, Head, LeftFoot);
        var solver = Tests.Solver(rest);
        Worst ratio = default, jump = default;
        SolvedPose now = new(), last = new();
        for (int n = 0; n < paths.Length; n++)
            foreach (var set in sets)
                foreach (var mode in (LockMode[])[LockMode.Hip, LockMode.Head, LockMode.Both])
                {
                    var settings = new SolverSettings { LockMode = mode };
                    SolveTargets before = default;
                    for (int i = 0; i <= steps; i++)
                    {
                        var (joints, change) = paths[n](i / (float)steps);
                        var g = new Body(rest, joints).Targets(set | Trackers.Hips);
                        if (change != null) g = change(g);
                        if (!set.HasFlag(Trackers.Hips)) g.Hips = null;
                        if (!solver.Solve(g, settings, 0.01f, now)) { t.Check(false, $"path {n} step {i} returned false"); return; }
                        if (i > 0)
                        {
                            float moved = Moved(g, before, size);
                            for (int b = 0; b < (int)Count; b++)
                            {
                                if (rest.Bones[b] is null || skipInside && IsInside(rest, now, g, (Bone)b)) continue;
                                float turn = Tests.Angle(now.Bones[b].Rotation, last.Bones[b].Rotation);
                                float output = MathF.Max(turn, (now.Bones[b].Position - last.Bones[b].Position).Length() / size);
                                // 0.0004 is float noise.
                                float r = MathF.Max(0, output - 0.0004f) / MathF.Max(moved, 1e-5f);
                                if (!(r <= ratio.Value)) ratio.Add(r, $"path {n} {set} {mode} at {i / (float)steps:0.000} {(Bone)b}");
                                if (!(turn <= jump.Value)) jump.Add(turn, $"path {n} {set} {mode} at {i / (float)steps:0.000} {(Bone)b}");
                            }
                        }
                        before = g;
                        (now, last) = (last, now);
                    }
                }
        t.Note = $"worst ratio {ratio}, largest step {jump.Value * 57.3f:0.0} degrees";
        t.Below(ratio.Value, limit, "ratio " + ratio.Where);
    }

    static bool IsInside(RestSkeleton rest, SolvedPose pose, in SolveTargets g, Bone b)
    {
        (Bone root, Pose? end) = b switch
        {
            LeftUpperArm or LeftLowerArm or LeftHand => (LeftUpperArm, g.LeftHand),
            RightUpperArm or RightLowerArm or RightHand => (RightUpperArm, g.RightHand),
            LeftUpperLeg or LeftLowerLeg or LeftFoot or LeftToes => (LeftUpperLeg, g.LeftFoot),
            RightUpperLeg or RightLowerLeg or RightFoot or RightToes => (RightUpperLeg, g.RightFoot),
            _ => (Hips, null),
        };
        return end is { } e && (e.Position - pose.Bones[(int)root].Position).Length() < Inside * (Distance(rest, root, root + 1) + Distance(rest, root + 1, root + 2));
    }

    static float Moved(in SolveTargets a, in SolveTargets b, float size)
    {
        float m = 0;
        void Add(Pose? x, Pose? y)
        {
            if (x is { } p && y is { } q) m = MathF.Max(m, MathF.Max((p.Position - q.Position).Length() / size, Tests.Angle(p.Rotation, q.Rotation)));
        }
        Add(a.Head, b.Head); Add(a.Hips, b.Hips); Add(a.Chest, b.Chest); Add(a.LeftHand, b.LeftHand); Add(a.RightHand, b.RightHand);
        Add(a.LeftFoot, b.LeftFoot); Add(a.RightFoot, b.RightFoot); Add(a.LeftElbow, b.LeftElbow); Add(a.RightElbow, b.RightElbow);
        Add(a.LeftKnee, b.LeftKnee); Add(a.RightKnee, b.RightKnee);
        return m;
    }
}
