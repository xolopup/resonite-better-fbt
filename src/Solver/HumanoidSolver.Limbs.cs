using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt;

public sealed partial class HumanoidSolver
{
    /// <summary>Rest data of an arm or a leg.</summary>
    readonly struct Limb
    {
        public readonly int Upper, Lower, End;
        public readonly float UpperLength, LowerLength, Max, Rest;
        public readonly Vector3 UpperDir, LowerDir, Axis;

        /// <summary>Side the middle joint points to, across the axis.</summary>
        public readonly Vector3 Pole;
        public readonly Quaternion UpperBasisInv, LowerBasisInv;

        // A nearly straight rest limb often bends slightly the wrong way. The pole is then the natural side, and this is
        // the small offset from it to the real rest joint, along the pole and along the hinge.
        public readonly float FixPole, FixHinge, RestHeight;

        public Limb(Vector3[] rest, Bone upper, Bone lower, Bone end, Vector3 naturalPole)
        {
            (Upper, Lower, End) = ((int)upper, (int)lower, (int)end);
            Vector3 a = rest[Upper], b = rest[Lower], c = rest[End];
            UpperLength = (b - a).Length();
            LowerLength = (c - b).Length();
            Max = UpperLength + LowerLength;
            Rest = (c - a).Length();
            UpperDir = Geo.Unit(b - a, Vector3.UnitX);
            LowerDir = Geo.Unit(c - b, Vector3.UnitX);
            Axis = Geo.Unit(c - a, UpperDir);

            var natural = Geo.Reject(naturalPole, Axis);
            natural = natural.Length() > 0.1f ? Vector3.Normalize(natural) : Geo.AnyPerpendicular(Axis);
            var joint = Geo.Reject(b - a, Axis);
            RestHeight = joint.Length();
            float bend = MathF.Acos(Math.Clamp(Vector3.Dot(UpperDir, LowerDir), -1, 1));
            if (bend > 6 * Geo.Deg && Vector3.Dot(joint, natural) > 0.3f * RestHeight)
            {
                Pole = joint / RestHeight;
                FixPole = FixHinge = 0;
            }
            else
            {
                Pole = natural;
                FixPole = Vector3.Dot(joint, natural) - RestHeight;
                FixHinge = Vector3.Dot(joint, Vector3.Cross(Axis, natural));
            }
            var hinge = Vector3.Cross(Axis, Pole);
            UpperBasisInv = Geo.Basis(UpperDir, hinge).Inv();
            LowerBasisInv = Geo.Basis(LowerDir, hinge).Inv();
        }

        public bool Usable => UpperLength > 1e-5f && LowerLength > 1e-5f && Rest > 1e-5f;
    }

    // Elbow side as a function of the hand direction, both in the right-handed chest frame (x out, y up, z forward).
    // A quadratic field fitted to hand-written samples of natural arm poses. Every such field on a sphere has points
    // without a direction; here they are straight back, and inside behind the back, both at shoulder height, where no hand gets.
    static Vector3 ElbowField(Vector3 a)
    {
        float p = a.X * a.X - a.Z * a.Z, q = a.Y * a.Y - a.Z * a.Z, xy = a.X * a.Y, yz = a.Y * a.Z, xz = a.X * a.Z;
        return new Vector3(
            0.582f - 0.498f * a.X + 0.283f * a.Y - 0.061f * a.Z - 0.036f * p + 0.064f * q + 0.124f * xy + 0.037f * yz + 0.176f * xz,
            -0.436f - 0.210f * a.X + 0.002f * a.Y - 0.384f * a.Z - 0.092f * p + 0.162f * q - 0.427f * xy + 0.058f * yz + 0.102f * xz,
            -0.325f - 0.681f * a.X + 0.610f * a.Y + 0.496f * a.Z + 0.340f * p + 0.036f * q + 0.047f * xy - 0.118f * yz + 0.278f * xz);
    }

    static Vector3 Mirror(Vector3 v, bool right) => right ? v : v with { X = -v.X };

    const float HandPull = 0.5f;

    // Angles from the estimated to the real joint side in the rest pose.
    float _elbowFixL, _elbowFixR, _kneeHipFixL, _kneeHipFixR, _kneeFootFixL, _kneeFootFixR;

    void SetupPoles()
    {
        _elbowFixL = Fix(_armL, ElbowPole(_armL, _armL.Axis, Quaternion.Identity, Quaternion.Identity, false));
        _elbowFixR = Fix(_armR, ElbowPole(_armR, _armR.Axis, Quaternion.Identity, Quaternion.Identity, true));
        _kneeHipFixL = Fix(_legL, KneeFromHips(_legL.Axis, Quaternion.Identity));
        _kneeHipFixR = Fix(_legR, KneeFromHips(_legR.Axis, Quaternion.Identity));
        _kneeFootFixL = Fix(_legL, KneeFromFoot(_legL.Axis, Quaternion.Identity));
        _kneeFootFixR = Fix(_legR, KneeFromFoot(_legR.Axis, Quaternion.Identity));

        static float Fix(in Limb limb, Vector3 pole) => Geo.SignedAngle(Geo.Reject(pole, limb.Axis), limb.Pole, limb.Axis);
    }

    static Vector3 ElbowPole(in Limb arm, Vector3 axis, Quaternion body, Quaternion hand, bool right)
    {
        var field = Mirror(ElbowField(Mirror(body.Inv().Rot(axis), right)), right);
        var side = Geo.Reject(body.Rot(field), axis);
        // Scaled by the side's own length, so that the two can never cancel.
        return side + HandPull * MathF.Min(1, side.Length()) * Geo.Reject(hand.Rot(arm.Pole), axis);
    }

    static Vector3 KneeFromHips(Vector3 axis, Quaternion hips) =>
        Geo.Reject(Vector3.Cross(axis, hips.Rot(Vector3.UnitX)) + 0.7f * hips.Rot(Vector3.UnitZ), axis);

    // Mostly from the foot's right axis, which stays usable when the foot points along the leg.
    static Vector3 KneeFromFoot(Vector3 axis, Quaternion foot) =>
        Geo.Reject(Vector3.Cross(axis, foot.Rot(Vector3.UnitX)) + 0.25f * foot.Rot(Vector3.UnitZ), axis);

    /// <summary>
    /// Sets the shoulder rotation and the position of the upper arm. The shoulder rises and turns with the direction of
    /// the arm, then moves on to close a gap: hand out of reach, or tracked elbow too near or too far.
    /// </summary>
    void PlaceShoulder(bool right, float weight)
    {
        int bone = (int)(right ? RightShoulder : LeftShoulder);
        ref readonly var arm = ref right ? ref _armR : ref _armL;
        ref readonly var hand = ref right ? ref _handR : ref _handL;
        ref readonly var elbow = ref right ? ref _elbowR : ref _elbowL;
        UpdateTop();
        if (!_has[bone])
        {
            _p[arm.Upper] = Child(_top, arm.Upper);
            return;
        }

        var body = _d[_top];
        _d[bone] = body;
        _p[bone] = Child(_top, bone);
        var r = _offset[arm.Upper];
        float lever = r.LengthSquared();
        _p[arm.Upper] = Child(bone, arm.Upper);
        if (weight <= 0 || lever < 1e-4f * arm.Max * arm.Max) return;

        // Chest frame, mirrored so that +x is out for both arms.
        var toHand = Mirror(body.Inv().Rot(hand.P - _p[arm.Upper]), right) / arm.Max;
        toHand /= MathF.Max(1, toHand.Length());
        var from = Mirror(arm.Axis, right) * toHand.Length();
        var swing = toHand - from;
        if (elbow.On)
        {
            var toElbow = Mirror(body.Inv().Rot(elbow.P - _p[arm.Upper]), right) / arm.UpperLength;
            toElbow /= MathF.Max(1, toElbow.Length());
            swing = Vector3.Lerp(swing, toElbow - Mirror(arm.UpperDir, right) * toElbow.Length(), 0.7f);
        }
        float raise = swing.Y * (swing.Y > 0 ? 26 : 9) * Geo.Deg * weight;
        float forward = swing.Z * (swing.Z > 0 ? 20 : 12) * Geo.Deg * weight;

        var arrow = Mirror(r, right);
        for (int round = 0; ; round++)
        {
            float up = Geo.SoftLimit(raise, 18 * Geo.Deg, 42 * Geo.Deg), front = Geo.SoftLimit(forward, 28 * Geo.Deg, 38 * Geo.Deg);
            // In the mirrored frame: raising turns x to y (about +z), moving forward turns x to z (about -y).
            var turn = Geo.Exp(new Vector3(0, -front, up));
            var tip = turn.Rot(arrow);
            if (round == 3)
            {
                // Mirroring a rotation across x keeps the x part of its axis and negates the other two.
                if (!right) turn = new Quaternion(turn.X, -turn.Y, -turn.Z, turn.W);
                _d[bone] = Quaternion.Normalize(body * turn);
                _p[arm.Upper] = Child(bone, arm.Upper);
                return;
            }

            var root = _p[bone] + body.Rot(Mirror(tip, right));
            var gap = Gap(hand.P - root, arm.Max, false);
            if (elbow.On) gap = 0.3f * gap + Gap(elbow.P - root, arm.UpperLength, true);
            var push = Vector3.Cross(tip, Mirror(body.Inv().Rot(gap), right)) / lever * weight;
            raise += push.Z;
            forward -= push.Y;
        }

        static Vector3 Gap(Vector3 v, float length, bool both)
        {
            float l = v.Length();
            if (l < 0.2f * length) v *= l / (0.2f * length);
            return l > length || both ? v * ((l - length) / MathF.Max(l, 1e-6f)) : Vector3.Zero;
        }
    }

    void UpdateTop()
    {
        int at = (int)Hips;
        for (int i = 0; i < _count && at != _top; i++)
        {
            _p[_chain[i]] = Child(at, _chain[i]);
            at = _chain[i];
        }
    }

    void SolveArm(bool right, float soft, float twistSpread, float angle)
    {
        ref readonly var arm = ref right ? ref _armR : ref _armL;
        ref readonly var hand = ref right ? ref _handR : ref _handL;
        ref readonly var elbow = ref right ? ref _elbowR : ref _elbowL;
        var body = _d[_top];
        var root = _p[arm.Upper];
        var axis = LimbAxis(arm, root, hand.P, body.Rot(new Vector3(0, -0.6f, 0.8f)));

        var pole = ElbowPole(arm, axis, body, hand.D, right);
        float nearRest = 1 - Geo.Smooth(0, 0.9f, (body.Inv().Rot(axis) - arm.Axis).Length());
        pole = Geo.AxisAngle(axis, (right ? _elbowFixR : _elbowFixL) * nearRest).Rot(pole);
        if (elbow.On) pole = TrackedPole(arm, axis, root, elbow, pole);
        else if (angle != 0) pole = Geo.AxisAngle(axis, right ? angle : -angle).Rot(pole);

        _d[arm.End] = hand.D;
        SolveLimb(arm, root, axis, hand.P, pole, soft, elbow, twistSpread, 0.5f, 0.15f);
    }

    void SolveLeg(bool right, float soft, float twistSpread, float angle)
    {
        ref readonly var leg = ref right ? ref _legR : ref _legL;
        ref readonly var knee = ref right ? ref _kneeR : ref _kneeL;
        var foot = right ? _footR : _footL;
        var body = _d[(int)Hips];
        var root = Child((int)Hips, leg.Upper);
        _p[leg.Upper] = root;
        if (!foot.On) foot = EstimateFoot(leg, knee);
        var axis = LimbAxis(leg, root, foot.P, body.Rot(new Vector3(0, -0.7f, 0.7f)));

        // The knee follows the foot, seen from the side the hips give. The follow angle tapers off, so a foot that points
        // backwards does not turn the knee backwards.
        var fromHips = Geo.AxisAngle(axis, right ? _kneeHipFixR : _kneeHipFixL).Rot(KneeFromHips(axis, body));
        var fromFoot = Geo.AxisAngle(axis, right ? _kneeFootFixR : _kneeFootFixL).Rot(KneeFromFoot(axis, foot.D));
        float follow = SoftTaper(Geo.SignedAngle(fromHips, fromFoot, axis)) * 0.8f * Geo.Smooth(0, 0.5f, fromFoot.Length());
        var pole = Geo.AxisAngle(axis, follow).Rot(fromHips);
        if (knee.On) pole = TrackedPole(leg, axis, root, knee, pole);
        else if (angle != 0) pole = Geo.AxisAngle(axis, right ? -angle : angle).Rot(pole);

        _d[leg.End] = foot.D;
        int toes = (int)(right ? RightToes : LeftToes);
        _d[toes] = foot.D;
        SolveLimb(leg, root, axis, foot.P, pole, soft, knee, twistSpread, 0.3f, 0.1f);
    }

    static float SoftTaper(float angle)
    {
        const float knee = 90 * Geo.Deg;
        float a = MathF.Abs(angle);
        return a <= knee ? angle : MathF.CopySign(MathF.PI - a, angle);
    }

    /// <summary>
    /// A leg without a foot tracker: below a tracked knee, or standing under the hips on the floor of the avatar root.
    /// When the hips are far from upright the leg keeps its rest pose relative to them.
    /// </summary>
    Goal EstimateFoot(in Limb leg, in Goal knee)
    {
        if (knee.On) return new Goal { On = true, D = knee.D, P = knee.P + knee.D.Rot(_offset[leg.End]) };

        var hips = _d[(int)Hips];
        var up = hips.Rot(Vector3.UnitY);
        float upright = Geo.Smooth(0.2f, 0.8f, up.Y);
        var stand = upright > 0 ? Geo.AxisAngle(Geo.Unit(Vector3.Cross(up, Vector3.UnitY), Vector3.UnitX),
            MathF.Acos(Math.Clamp(up.Y, -1, 1)) * upright) * hips : hips;
        var p = _p[(int)Hips] + stand.Rot(_restP[leg.End] - _restP[(int)Hips]);
        float below = _restP[leg.End].Y - p.Y;
        if (below > 0) p.Y += below * upright;
        return new Goal { On = true, D = Quaternion.Normalize(stand), P = p };
    }

    /// <summary>Unit direction from the limb's root to its target, still defined when both are at the same place.</summary>
    static Vector3 LimbAxis(in Limb limb, Vector3 root, Vector3 target, Vector3 fallback) =>
        SafeDirection(target - root, fallback, 0.12f * limb.Max);

    /// <summary>
    /// Side of a tracked joint: the estimate, turned by the tracker's rotation, turned by its position. Close to the
    /// limb's axis the position says nothing and fades out. Every turn is tapered, so nothing flips when a joint crosses
    /// the axis, and a knee tracker on the wrong side cannot invert the knee.
    /// </summary>
    static Vector3 TrackedPole(in Limb limb, Vector3 axis, Vector3 root, in Goal joint, Vector3 estimate)
    {
        estimate = Geo.Unit(estimate, Geo.AnyPerpendicular(axis));
        var turned = Geo.Reject(joint.D.Rot(limb.Pole), axis);
        float angle = Geo.Taper(Geo.SignedAngle(estimate, turned, axis)) * Geo.Smooth(0, 0.5f, turned.Length());
        estimate = Geo.AxisAngle(axis, angle).Rot(estimate);
        var across = Geo.Reject(joint.P - root, axis) / limb.UpperLength;
        angle = Geo.Taper(Geo.SignedAngle(estimate, across, axis)) * Geo.Smooth(0.03f, 0.2f, across.Length());
        return Geo.AxisAngle(axis, angle).Rot(estimate);
    }

    /// <summary>Two-bone limb in the plane of axis and pole. Sets the upper and lower rotation.</summary>
    void SolveLimb(in Limb limb, Vector3 root, Vector3 axis, Vector3 target, Vector3 pole, float soft,
        in Goal joint, float twistSpread, float lowerShare, float upperShare)
    {
        float a = limb.UpperLength, b = limb.LowerLength;
        float chord = Geo.SoftChord((target - root).Length(), limb.Rest, limb.Max, soft * limb.Max);
        float min = MathF.Max(MathF.Abs(a - b) + 0.01f * limb.Max, 0.08f * limb.Max);
        chord = Geo.SoftMax(chord, min, 0.03f * limb.Max);
        chord = MathF.Min(chord, limb.Max);

        pole = Geo.Unit(Geo.Reject(pole, axis), Geo.AnyPerpendicular(axis));
        var hinge = Vector3.Cross(axis, pole);
        float along = (a * a - b * b + chord * chord) / (2 * chord);
        float height = MathF.Sqrt(MathF.Max(0, a * a - along * along));
        var middle = axis * along + pole * height;
        if (limb.RestHeight > 1e-6f)
        {
            float ratio = height / limb.RestHeight;
            float fix = MathF.Min(1, ratio) * (1 - Geo.Smooth(1, 4, ratio));
            middle += fix * (limb.FixPole * pole + limb.FixHinge * hinge);
        }
        var upperDir = Geo.Unit(middle, axis);
        var lowerDir = Geo.Unit(axis * chord - upperDir * a, axis);
        var upper = Geo.Basis(upperDir, hinge) * limb.UpperBasisInv;
        var lower = Geo.Basis(lowerDir, hinge) * limb.LowerBasisInv;

        // Twist of the end bone against a pure hinge, shared along the limb. It turns bones about their own length only.
        Geo.SwingTwist(lower.Inv() * _d[limb.End], limb.LowerDir, out _, out float twist);
        twist *= twistSpread;
        float lowerTwist = twist * lowerShare;
        if (joint.On)
        {
            Geo.SwingTwist(lower.Inv() * joint.D, limb.LowerDir, out _, out float tracked);
            lowerTwist = 0.5f * (lowerTwist + tracked);
        }
        _d[limb.Upper] = Quaternion.Normalize(upper * Geo.AxisAngle(limb.UpperDir, twist * upperShare));
        _d[limb.Lower] = Quaternion.Normalize(lower * Geo.AxisAngle(limb.LowerDir, lowerTwist));
    }
}
