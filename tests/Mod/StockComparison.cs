using BetterFbt.Tests;

namespace BetterFbt.Mod.Tests;

/// <summary>
/// The installed game's IK and ours, given the same perfectly calibrated trackers of a body whose real pose is known.
/// Prints the numbers that HOW-IT-WORKS.md and TECHNICAL.md quote.
/// </summary>
public static class StockComparison
{
    private sealed class Score
    {
        private readonly List<float> _values = new();
        private string _worstAt = "";
        public void Add(float value, string at)
        {
            if (_values.Count == 0 || value > _values.Max())
                _worstAt = at;
            _values.Add(value);
        }
        public float Mean => _values.Average();
        public float Max => _values.Max();
        public override string ToString() => $"{Mean,6:F1} / {Max,6:F1}  ({_worstAt})";
    }

    private static readonly (string Name, Skeletons.Shape Shape)[] Shapes =
    {
        ("human", new() { Missing = new[] { Bone.UpperChest } }),
        ("short legs", new() { Leg = 0.42f, Torso = 0.80f, Arm = 0.45f, Missing = new[] { Bone.UpperChest } }),
        ("straight spine", new() { Curve = 0f, Missing = new[] { Bone.UpperChest } }),
        ("long legs", new() { Leg = 1.05f, Missing = new[] { Bone.UpperChest } }),
    };

    /// <summary>
    /// Proof that the game's solver is fed correctly: on an avatar with a perfectly straight spine it returns the rest
    /// pose. On one with a natural curve it does not, and ours does.
    /// </summary>
    public static void StandingAsCalibrated()
    {
        foreach (var curve in new[] { 0f, 0.02f })
        {
            var rest = Skeletons.Build(new() { Curve = curve, Missing = new[] { Bone.UpperChest } });
            var body = new Body(rest, new Joints());
            var stock = new StockIk(rest).Solve(body.Targets(Trackers.All), body[Bone.LeftToes], body[Bone.RightToes]);
            var mod = Ours(rest, body.Targets(Trackers.All));
            string Show(Pose[] pose) => $"hips {Turn(pose, Bone.Hips):F1} deg, chest {Off(pose, Bone.Chest):F1} cm, elbow {Off(pose, Bone.LeftLowerArm):F1} cm, arm length {ArmLength(pose) / ArmLength(body):P1}";
            float Off(Pose[] pose, Bone bone) => Vector3.Distance(pose[(int)bone].Position, body.P[(int)bone]) * 100f;
            float Turn(Pose[] pose, Bone bone) => Degrees(pose[(int)bone].Rotation, body[bone].Rotation);
            Console.WriteLine($"      spine curve {curve * 100f} cm\n        stock {Show(stock)}\n        mod   {Show(mod)}");
            foreach (var bone in new[] { Bone.Hips, Bone.Head, Bone.LeftHand, Bone.RightHand, Bone.LeftFoot, Bone.RightFoot })
                Check.That(Off(stock, bone) < 0.1f, $"Stock reaches its own target: {bone} is {Off(stock, bone)} cm away");
            foreach (var bone in new[] { Bone.Hips, Bone.Spine, Bone.Chest, Bone.Neck, Bone.LeftLowerLeg })
            {
                Check.That(Off(mod, bone) < 0.1f && Turn(mod, bone) < 0.1f, $"Mod, {bone}");
                if (curve == 0f)
                    Check.That(Off(stock, bone) < 0.1f && Turn(stock, bone) < 0.1f, $"Stock, straight spine, {bone}");
            }
        }
    }

    private static Pose[] Ours(RestSkeleton rest, in SolveTargets targets)
    {
        var solver = new HumanoidSolver();
        solver.SetSkeleton(rest);
        var output = new SolvedPose();
        Check.That(solver.Solve(targets, new SolverSettings(), 0.01f, output), "Solve");
        return output.Bones;
    }

    private static float ArmLength(Body body) => ArmLength(body.P.Select(p => new Pose(p, default)).ToArray());

    /// <summary>
    /// The rule of the stock calibrator, written again because its method needs a running game: reference points for a
    /// person whose eyes are 1.6 m up, and each tracker goes to the nearest one within half a metre.
    /// </summary>
    private static BodyPart?[] StockRule(Vector3[] trackers, Pose head, Vector3 leftHand, Vector3 rightHand)
    {
        var floor = head.Position - new Vector3(0f, 1.6f, 0f);
        Vector3 Up(float y) => floor + new Vector3(0f, y, 0f);
        var points = new[] { floor, Up(0.9f), Up(1.35f), Up(0.45f), Vector3.Lerp(head.Position, leftHand, 0.6f), Vector3.Lerp(head.Position, rightHand, 0.6f) };
        var near = Enumerable.Range(0, points.Length).Select(_ => new List<(int Tracker, float Distance)>()).ToArray();
        for (var t = 0; t < trackers.Length; t++)
        {
            var best = Enumerable.Range(0, points.Length).MinBy(i => Vector3.Distance(trackers[t], points[i]));
            if (Vector3.Distance(trackers[t], points[best]) > 0.5f)
                continue;
            // Whatever is nearest to the knees first competes for the feet.
            var list = best == 3 ? 0 : best;
            near[list].Add((t, Vector3.Distance(trackers[t], points[list])));
        }
        foreach (var list in near)
            list.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var result = new BodyPart?[trackers.Length];
        void Pair(List<(int Tracker, float)> list, BodyPart left, BodyPart right)
        {
            if (list.Count < 2)
                return;
            float X(int t) => Vector3.Transform(trackers[t], Quaternion.Conjugate(head.Rotation)).X;
            var (a, b) = (list[0].Tracker, list[1].Tracker);
            result[X(a) > X(b) ? b : a] = left;
            result[X(a) > X(b) ? a : b] = right;
        }
        Pair(near[0], BodyPart.LeftFoot, BodyPart.RightFoot);
        Pair(near[0].Skip(2).Select(f => (f.Tracker, Vector3.Distance(trackers[f.Tracker], points[3]))).OrderBy(f => f.Item2).ToList(), BodyPart.LeftKnee, BodyPart.RightKnee);
        if (near[1].Count > 0)
            result[near[1][0].Tracker] = BodyPart.Hips;
        var chest = near[2].Concat(near[1].Skip(1).Where(h => trackers[h.Tracker].Y > trackers[near[1][0].Tracker].Y)
            .Select(h => (h.Tracker, Vector3.Distance(trackers[h.Tracker], points[2])))).OrderBy(c => c.Item2).ToList();
        if (chest.Count > 0)
            result[chest[0].Item1] = BodyPart.Chest;
        if (near[4].Count > 0)
            result[near[4][0].Tracker] = BodyPart.LeftElbow;
        if (near[5].Count > 0)
            result[near[5][0].Tracker] = BodyPart.RightElbow;
        return result;
    }

    /// <summary>People of every height in a T-pose: how often is every tracker given its right body part?</summary>
    public static void TrackerDetection()
    {
        foreach (var body in new[] { 1.3f, 1.35f, 1.4f, 1.45f, 1.5f, 1.6f, 1.7f, 1.8f, 1.9f, 2.0f })
        {
            int stock = 0, mod = 0, total = 0, oneKnee = 0, oneKneeStock = 0;
            foreach (var (order, trackers, head, left, right) in ClassifierTests.People(body, armsDown: 0f, repeats: 40, new Random(10)))
            {
                var expected = order.Select(p => (BodyPart?)p).ToArray();
                var stockRight = StockRule(trackers, head, left, right).SequenceEqual(expected);
                total++;
                if (TrackerClassifier.Classify(trackers, head, left, right).SequenceEqual(expected))
                    mod++;
                // Stock never takes a single knee tracker, so that set is counted apart.
                if (order.Contains(BodyPart.LeftKnee) != order.Contains(BodyPart.RightKnee))
                    (oneKnee, oneKneeStock) = (oneKnee + 1, oneKneeStock + (stockRight ? 1 : 0));
                else if (stockRight)
                    stock++;
            }
            Console.WriteLine($"      {body:F2} m: stock rule {(float)stock / (total - oneKnee),5:P0} (one knee tracker {(float)oneKneeStock / oneKnee:P0}), mod {(float)mod / total,5:P0} of {total}");
            Check.That(mod == total, $"Mod at {body} m");
        }
    }

    private static float ArmLength(Pose[] p) => Vector3.Distance(p[(int)Bone.LeftUpperArm].Position, p[(int)Bone.LeftLowerArm].Position)
        + Vector3.Distance(p[(int)Bone.LeftLowerArm].Position, p[(int)Bone.LeftHand].Position);

    public static void KnownBodies()
    {
        foreach (var set in new[] { Trackers.Basic, Trackers.All })
        {
            var names = new[] { "head cm", "hands cm", "hips cm", "hips deg", "feet cm", "elbows cm", "knees cm", "chest deg", "spine deg" };
            var stock = names.ToDictionary(n => n, _ => new Score());
            var mod = names.ToDictionary(n => n, _ => new Score());
            foreach (var (shapeName, shape) in Shapes)
            {
                var rest = Skeletons.Build(shape);
                foreach (var (name, joints) in Bodies(new Random(30)))
                {
                    var body = new Body(rest, joints);
                    var targets = body.Targets(set);
                    Add(stock, new StockIk(rest).Solve(targets, body[Bone.LeftToes], body[Bone.RightToes]), body, $"{shapeName}, {name}");
                    Add(mod, Ours(rest, targets), body, $"{shapeName}, {name}");
                }
            }
            Console.WriteLine($"      {(set == Trackers.Basic ? "hips and feet tracked" : "all eight tracked")}, mean / worst");
            foreach (var name in names)
                Console.WriteLine($"      {name,-10} stock {stock[name],-62} mod {mod[name]}");
            foreach (var name in new[] { "hips deg", "chest deg", "spine deg", "elbows cm", "knees cm" })
                Check.That(mod[name].Mean < stock[name].Mean, $"{set}: {name} is not better than stock");
        }
    }

    /// <summary>The named poses, and random blends of two of them that no solver was adjusted to.</summary>
    private static IEnumerable<(string, Joints)> Bodies(Random r)
    {
        foreach (var pose in Joints.Poses)
            yield return pose;
        for (var n = Joints.Poses.Length; n < 100; n++)
        {
            var (a, b, t) = (Joints.Poses[r.Next(Joints.Poses.Length)], Joints.Poses[r.Next(Joints.Poses.Length)], r.NextSingle());
            yield return ($"{a.Name} to {b.Name} {t:P0}", Joints.Mix(a.J, b.J, t));
        }
    }

    private static void Add(Dictionary<string, Score> scores, Pose[] pose, Body body, string at)
    {
        void Distance(string name, params Bone[] bones)
        {
            foreach (var bone in bones)
                scores[name].Add(Vector3.Distance(pose[(int)bone].Position, body.P[(int)bone]) * 100f, at);
        }
        Distance("head cm", Bone.Head);
        Distance("hands cm", Bone.LeftHand, Bone.RightHand);
        Distance("hips cm", Bone.Hips);
        scores["hips deg"].Add(Degrees(pose[(int)Bone.Hips].Rotation, body[Bone.Hips].Rotation), at);
        Distance("feet cm", Bone.LeftFoot, Bone.RightFoot);
        Distance("elbows cm", Bone.LeftLowerArm, Bone.RightLowerArm);
        Distance("knees cm", Bone.LeftLowerLeg, Bone.RightLowerLeg);
        scores["chest deg"].Add(Degrees(pose[(int)Bone.Chest].Rotation, body[Bone.Chest].Rotation), at);
        scores["spine deg"].Add(Degrees(pose[(int)Bone.Spine].Rotation, body[Bone.Spine].Rotation), at);
    }

    private static float Degrees(Quaternion a, Quaternion b) =>
        2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))))) * 180f / MathF.PI;
}
