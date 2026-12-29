namespace BetterFbt.Mod.Tests;

/// <summary>Calibration and the solver together, the way the mod connects them.</summary>
public static class PipelineTests
{
    private static readonly (string Name, float Legs, float Arms)[] Shapes =
        { ("human", 0.55f, 0.35f), ("short legs", 0.3f, 0.25f), ("long legs, long arms", 0.68f, 0.45f) };

    /// <summary>
    /// Standing as at the calibration must show the avatar's own rest pose: no squashed spine, no bent legs, for any
    /// proportions, although the body nodes were placed on a normal human.
    /// </summary>
    public static void StandingAsCalibratedGivesTheRestPose() => ForAll((name, rest, mode, solve) =>
    {
        var pose = solve(PoseMath.Identity, 1f);
        CheckMoved(name, rest, pose, PoseMath.Identity);
    });

    /// <summary>Lying on the back, on the side and upside down, with the same body shape.</summary>
    public static void TurningTheWholeBodyKeepsTheRestPose() => ForAll((name, rest, mode, solve) =>
    {
        foreach (var (axis, degrees) in new[] { (Vector3.UnitX, -90f), (Vector3.UnitZ, 90f), (Vector3.UnitX, 180f), (Vector3.UnitY, 135f) })
        {
            var move = new Pose(new Vector3(0.4f, 0.9f, -0.3f), Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f));
            CheckMoved($"{name}, turned {degrees} around {axis}", rest, solve(move, 1f), move);
        }
    });

    private static void CheckMoved(string name, RestSkeleton rest, SolvedPose pose, Pose move)
    {
        for (var b = 0; b < (int)Bone.Count; b++)
        {
            if (rest.Bones[b] is not { } bone)
                continue;
            var expected = move.Compose(bone);
            Check.Near(expected.Position, pose.Bones[b].Position, 0.004f, $"{name}: {(Bone)b} position");
            Check.Near(expected.Rotation, pose.Bones[b].Rotation, 0.02f, $"{name}: {(Bone)b} rotation");
        }
    }

    private static void ForAll(Action<string, RestSkeleton, LockMode, Func<Pose, float, SolvedPose>> check)
    {
        var r = new Random(5);
        const float headHeight = 1.6f;
        foreach (var (name, legs, arms) in Shapes)
        foreach (var mode in Enum.GetValues<LockMode>())
        foreach (var joints in new[] { false, true })
        {
            // Already scaled to the user, as the height mode does.
            var rest = Make.Skeleton(headHeight / 0.94f, legs, arms, r);
            var headNode = rest.Bones[(int)Bone.Head]!.Value.Position;
            var placement = Calibration.Place(headNode, headHeight);
            var solver = SolverFactory.Create() ?? throw new Exception("The solver is not connected.");
            solver.SetSkeleton(rest);
            var settings = new SolverSettings { LockMode = mode };
            // The trackers are on a human body, whatever the avatar looks like.
            var nodes = BodyParts.All.ToDictionary(p => p, p => new Pose(Make.Vector(r, 0.2f) + new Vector3(0f, 0.9f, 0f), Make.Rotation(r)));

            check($"{name}, {mode}, {(joints ? "all trackers" : "hips and feet")}", rest, mode, (move, _) =>
            {
                // Out of the capture space (under the head) and into the avatar root's space.
                var toAvatar = PoseMath.Identity.RelativeTo(placement.Root);
                Pose Target(BodyPart part)
                {
                    var bone = rest.Bones[(int)part.ToBone()]!.Value;
                    var stored = Calibration.TargetOffset(part, nodes[part], bone, placement);
                    var node = move.Compose(toAvatar.Compose(nodes[part]));
                    return Calibration.BoneFromTarget(part, node.Compose(stored), bone);
                }
                Pose Direct(Bone bone) => move.Compose(rest.Bones[(int)bone]!.Value);
                var targets = new SolveTargets
                {
                    Head = Direct(Bone.Head), LeftHand = Direct(Bone.LeftHand), RightHand = Direct(Bone.RightHand),
                    Hips = Target(BodyPart.Hips), LeftFoot = Target(BodyPart.LeftFoot), RightFoot = Target(BodyPart.RightFoot),
                };
                if (joints)
                {
                    targets.Chest = Target(BodyPart.Chest);
                    (targets.LeftElbow, targets.RightElbow) = (Target(BodyPart.LeftElbow), Target(BodyPart.RightElbow));
                    (targets.LeftKnee, targets.RightKnee) = (Target(BodyPart.LeftKnee), Target(BodyPart.RightKnee));
                }
                var output = new SolvedPose();
                Check.That(solver.Solve(in targets, settings, 0.011f, output), $"{name}: solved");
                return output;
            });
        }
    }
}
