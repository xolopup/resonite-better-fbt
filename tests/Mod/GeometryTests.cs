namespace BetterFbt.Mod.Tests;

public static class GeometryTests
{
    /// <summary>
    /// The whole chain as the mod uses it: world tracker pose, tracker offset, body node, target offset. At the capture
    /// pose the target must be the avatar's rest bone, wherever the user root is and whatever it is scaled to.
    /// </summary>
    public static void CalibrationPutsEveryTargetOnItsRestBone()
    {
        var r = new Random(1);
        var cases = 0;
        foreach (var userHeight in new[] { 1.4f, 1.7f, 2.0f })
        foreach (var (avatarHeight, legs, arms) in new[] { (1.0f, 0.55f, 0.35f), (0.3f, 0.3f, 0.2f), (3f, 0.7f, 0.5f) })
        foreach (var rootScale in new[] { 0.1f, 1f, 7f })
        foreach (var yaw in new[] { 0f, 90f, -160f })
        {
            var c = new Scenario(r, userHeight, avatarHeight, legs, arms, rootScale, yaw);
            foreach (var part in BodyParts.All)
            {
                var expected = c.ExpectedWorld(part);
                var actual = c.TargetWorld(part, c.TrackerWorld[part]);
                Check.Near(expected.Position, actual.Position, 1e-4f * rootScale, $"{part} position");
                Check.Near(expected.Rotation, actual.Rotation, 1e-4f, $"{part} rotation");
                cases++;
            }
        }
        Check.That(cases == 81 * 8, "All combinations ran");
    }

    public static void MovingATrackerMovesItsTargetRigidly()
    {
        var r = new Random(2);
        for (var n = 0; n < 200; n++)
        {
            var c = new Scenario(r, 1.7f, 1.2f, 0.5f, 0.35f, 1f, n * 13f);
            var part = BodyParts.All[n % 8];
            var move = new Pose(Make.Vector(r, 1f), Make.Rotation(r));
            var before = c.TargetWorld(part, c.TrackerWorld[part]);
            var after = c.TargetWorld(part, move.Compose(c.TrackerWorld[part]));
            Check.Near(move.Compose(before), after, 2e-4f, $"{part}");
        }
    }

    /// <summary>A capture made with one avatar fits another one just as exactly.</summary>
    public static void CaptureIsIndependentOfTheAvatar()
    {
        var r = new Random(3);
        var c = new Scenario(r, 1.8f, 1.2f, 0.5f, 0.35f, 1f, 40f);
        var other = Make.Skeleton(1.8f / 0.94f, 0.7f, 0.2f, r);
        var placement = Calibration.Place(other.Bones[(int)Bone.Head]!.Value.Position, 1.8f);
        foreach (var part in BodyParts.All)
        {
            var rest = other.Bones[(int)part.ToBone()]!.Value;
            var target = c.Nodes[part].Compose(Calibration.TargetOffset(part, c.Nodes[part], rest, placement));
            Check.Near(placement.Root.Compose(rest), Calibration.BoneFromTarget(part, target, rest), 1e-4f, part.ToString());
        }
    }

    public static void HeadOfThePlacedAvatarIsUnderTheHeadset()
    {
        var node = new Vector3(0.02f, 1.6f, 0.09f);
        var placement = Calibration.Place(node, 1.7f);
        var placed = placement.Root.Point(node);
        Check.Near(new Vector3(0f, 1.6f, 0f), placed, 1e-6f, "Head node");
        Check.Near(0.1f, placement.HeadLift, 1e-6f, "Lift");
        var rest = new Pose(new Vector3(0f, 1f, 0f), Quaternion.Identity);
        Check.Near(1.1f, Calibration.BoneAtCapture(BodyPart.Hips, rest, placement).Position.Y, 1e-6f, "Hips go up with the head");
        Check.Near(1.0f, Calibration.BoneAtCapture(BodyPart.LeftFoot, rest, placement).Position.Y, 1e-6f, "Feet stay on the floor");
    }

    public static void FootTargetFromToes()
    {
        var r = new Random(4);
        var toes = new Pose(Make.Vector(r, 1f), Make.Rotation(r));
        var foot = new Pose(Make.Vector(r, 1f), Make.Rotation(r));
        Check.Near(foot, Calibration.FootFromToes(toes, toes, foot), 1e-5f, "At rest");
        var move = new Pose(Make.Vector(r, 1f), Make.Rotation(r));
        Check.Near(move.Compose(foot), Calibration.FootFromToes(move.Compose(toes), toes, foot), 1e-5f, "Moved");
    }

    public static void YawIgnoresPitchAndHandlesLookingUpAndDown()
    {
        for (var yaw = -170f; yaw <= 170f; yaw += 20f)
        for (var pitch = -89f; pitch <= 89f; pitch += 7f)
        {
            var head = Make.Yaw(yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch * MathF.PI / 180f);
            Check.Near(Make.Yaw(yaw), PoseMath.Yaw(head), 2e-3f, $"Yaw {yaw}, pitch {pitch}");
        }
    }

    public static void FrameComposesScale()
    {
        var parent = new Frame(new Vector3(1f, 0f, 0f), Make.Yaw(90f), new Vector3(2f));
        var child = parent.Compose(new Frame(new Vector3(0f, 0f, 1f), Quaternion.Identity, new Vector3(3f)));
        Check.Near(new Vector3(3f, 0f, 0f), child.Position, 1e-5f, "Position"); // Z turned by 90 degrees is X
        Check.Near(6f, child.Scale.Y, 1e-5f, "Scale");
    }

    public static void ScaleModes()
    {
        float Get(ScaleMode mode, float? span, out bool fellBack) =>
            Calibration.HeightCompensation(mode, 0.25f, 1.6f, 2.0f, span, 1.5f, out fellBack);
        Check.Near(0.8f, Get(ScaleMode.Height, 1.8f, out _), 1e-5f, "Height");
        Check.Near(1.2f, Get(ScaleMode.ArmSpan, 1.8f, out var fell), 1e-5f, "Arm span");
        Check.That(!fell, "Arm span known");
        Check.Near(0.9f, Get(ScaleMode.Blend, 1.8f, out _), 1e-5f, "Blend");
        Check.Near(0.8f, Get(ScaleMode.ArmSpan, null, out fell), 1e-5f, "Falls back to height");
        Check.That(fell, "And says so");
    }

    public static void ArmSpanOnlyInATPose()
    {
        const float h = 1.6f;
        var left = new Vector3(-0.68f, 1.35f, 0.02f);
        var right = new Vector3(0.70f, 1.33f, 0f);
        Check.Near(1.38f, ArmSpan.Measure(left, right, h) ?? 0f, 0.01f, "T-pose");
        Check.That(ArmSpan.Measure(left with { Y = 0.8f }, right with { Y = 0.8f }, h) == null, "Arms down");
        Check.That(ArmSpan.Measure(left with { X = -0.3f }, right, h) == null, "One arm bent");
        Check.That(ArmSpan.Measure(left with { Z = 0.5f }, right with { Z = 0.5f }, h) == null, "Arms forward");
        Check.That(ArmSpan.Measure(right, left, h) == null, "Hands swapped");
        var rest = Make.Skeleton(2f, 0.5f, 0.35f, new Random(5));
        Check.Near(2f * 2f * 0.45f, ArmSpan.OfAvatar(rest), 1e-4f, "Avatar");
    }

    public static void HeadLockKeepsTheSpineLength()
    {
        var r = new Random(6);
        for (var n = 0; n < 500; n++)
        {
            Vector3 head = Make.Vector(r, 2f), hips = head + Vector3.Normalize(Make.Vector(r, 1f)) * (0.05f + r.NextSingle());
            const float rest = 0.55f, reach = 0.6f;
            Check.Near(hips, HipLock.Correct(LockMode.Hip, hips, head, rest, reach), 0f, "Hip");

            var locked = HipLock.Correct(LockMode.Head, hips, head, rest, reach);
            Check.Near(rest, Vector3.Distance(locked, head), 1e-4f, "Head: distance");
            Check.Near(Vector3.Normalize(hips - head), Vector3.Normalize(locked - head), 1e-4f, "Head: direction");
            Check.Near(locked, HipLock.Correct(LockMode.Head, locked, head, rest, reach), 1e-5f, "Head: twice is once");

            var both = HipLock.Correct(LockMode.Both, hips, head, rest, reach);
            if (Vector3.Distance(hips, head) <= reach)
                Check.Near(hips, both, 0f, "Both: within reach");
            else
                Check.Near(reach, Vector3.Distance(both, head), 1e-4f, "Both: out of reach");
        }
        Check.Near(Vector3.One, HipLock.Correct(LockMode.Head, Vector3.One, Vector3.One, 0.5f, 0.6f), 0f, "Same place");
    }

    public static void SpineSharesReachTheTargetExactly()
    {
        var r = new Random(7);
        foreach (var weight in new[] { 0f, 0.3f, 1f })
        for (var count = 1; count <= 5; count++)
        {
            var shares = new float[count];
            SpineBend.Shares(shares, weight);
            Check.Near(1f, shares.Sum(), 1e-5f, "Sum");
            if (weight == 0f && count > 1)
                Check.Near(0f, shares[0], 0f, "Tracked hips stay");
            var total = Make.Rotation(r);
            var last = Quaternion.Identity; // what the last bone gets from all the bones before it and itself
            foreach (var share in shares)
                last = SpineBend.Step(total, share) * last;
            Check.Near(total, last, 1e-4f, $"{count} bones");
        }
    }

    public static void ShoulderBringsTheElbowWithinReach()
    {
        var shoulder = Vector3.Zero;
        var arm = new Vector3(0.15f, 0f, 0f);
        const float length = 0.3f;
        var elbow = new Vector3(0.2f, 0.32f, 0f); // hand up: 0.324 m from the arm joint
        var before = Vector3.Distance(arm, elbow);
        var turn = ElbowShoulder.Rotation(shoulder, arm, elbow, length, 1f);
        var after = Vector3.Distance(Vector3.Transform(arm, turn), elbow);
        Check.That(MathF.Abs(after - length) < MathF.Abs(before - length) * 0.15f, $"Distance went from {before} to {after}");
        Check.Near(Quaternion.Identity, ElbowShoulder.Rotation(shoulder, arm, elbow, length, 0f), 0f, "Weight 0");

        var r = new Random(8);
        var limit = ElbowShoulder.MaxAngleDegrees + 0.1f;
        for (var n = 0; n < 2000; n++)
        {
            var target = Make.Vector(r, 0.6f);
            var a = ElbowShoulder.Rotation(shoulder, arm, target, length, 1f);
            var b = ElbowShoulder.Rotation(shoulder, arm, target + Make.Vector(r, 1e-4f), length, 1f);
            Check.That(PoseMath.AngleDegrees(Quaternion.Identity, a) <= limit, "Limit");
            // Close to the joint itself any direction is a big change.
            if (target.Length() > 0.05f)
                Check.Near(a, b, 0.02f, $"No jump at {target}");
        }
        foreach (var bad in new[] { Vector3.Zero, arm, -arm, new Vector3(float.NaN) })
            Check.Near(Quaternion.Identity, ElbowShoulder.Rotation(shoulder, arm, bad, length, 1f), 1e-6f, $"Unusable {bad}");
    }

    public static void BendNormalPutsTheElbowOnTheSideOfItsTarget()
    {
        var normal = ElbowShoulder.BendNormal(Vector3.Zero, new Vector3(0.1f, -0.2f, 0f), new Vector3(0.5f, 0f, 0f))!.Value;
        // The engine bends towards cross(hand direction, normal).
        Check.That(Vector3.Cross(Vector3.UnitX, normal).Y < 0f, "Elbow below the line");
        Check.That(ElbowShoulder.BendNormal(Vector3.Zero, Vector3.UnitX, Vector3.UnitX * 2f) == null, "Straight line");
    }

    /// <summary>One user in one world with one avatar, calibrated as the mod does it.</summary>
    private sealed class Scenario
    {
        private readonly float _scale;
        private readonly Pose _userRoot, _capture;
        private readonly RestSkeleton _rest;
        private readonly RestPlacement _placement;
        private readonly Dictionary<BodyPart, Pose> _trackerOffsets = new(), _targetOffsets = new();
        public readonly Dictionary<BodyPart, Pose> TrackerWorld = new(), Nodes = new();

        public Scenario(Random r, float userHeight, float avatarHeight, float legs, float arms, float rootScale, float yaw)
        {
            _scale = rootScale;
            _userRoot = new Pose(Make.Vector(r, 5f), Make.Rotation(r)); // users can stand on walls
            var head = new Pose(new Vector3(0.7f, userHeight, -0.4f),
                Make.Yaw(yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f));
            _capture = Calibration.CaptureRoot(head);

            _rest = Make.Skeleton(avatarHeight, legs, arms, r);
            // The avatar as the engine scales it: its head node as high as the user's head.
            var headNode = _rest.Bones[(int)Bone.Head]!.Value.Position + new Vector3(0f, 0.05f, 0.08f) * avatarHeight;
            var factor = userHeight / headNode.Y;
            for (var i = 0; i < _rest.Bones.Length; i++)
                if (_rest.Bones[i] is { } b)
                    _rest.Bones[i] = b with { Position = b.Position * factor };
            _placement = Calibration.Place(headNode * factor, userHeight);
            Check.Near(0f, _placement.HeadLift, 1e-5f, "Scaled by height, the heads are level");

            foreach (var part in BodyParts.All)
            {
                // Trackers are strapped on somewhere near, in any orientation.
                var bone = _placement.Root.Compose(_rest.Bones[(int)part.ToBone()]!.Value);
                var tracker = new Pose(_capture.Point(bone.Position + Make.Vector(r, 0.1f)), Make.Rotation(r));
                TrackerWorld[part] = ToWorld(tracker);
                var node = Calibration.NodeAtCapture(part, tracker.RelativeTo(_capture).Position, userHeight);
                Nodes[part] = node;
                _trackerOffsets[part] = Calibration.TrackerOffset(tracker, _capture, node);
                _targetOffsets[part] = Calibration.TargetOffset(part, node, _rest.Bones[(int)part.ToBone()]!.Value, _placement);
            }
        }

        private Pose ToWorld(Pose p) => new(_userRoot.Point(p.Position * _scale), _userRoot.Rotation * p.Rotation);

        private Pose FromWorld(Pose p) =>
            p.RelativeTo(_userRoot) is var local ? local with { Position = local.Position / _scale } : default;

        public Pose TargetWorld(BodyPart part, Pose trackerWorld)
        {
            var target = FromWorld(trackerWorld).Compose(_trackerOffsets[part]).Compose(_targetOffsets[part]);
            return ToWorld(Calibration.BoneFromTarget(part, target, _rest.Bones[(int)part.ToBone()]!.Value));
        }

        /// <summary>Written out on its own, not with the code under test.</summary>
        public Pose ExpectedWorld(BodyPart part)
        {
            var bone = _rest.Bones[(int)part.ToBone()]!.Value;
            var standing = _capture.Position + Vector3.Transform(bone.Position + _placement.Root.Position, _capture.Rotation);
            return ToWorld(new Pose(standing, _capture.Rotation * bone.Rotation));
        }
    }
}
