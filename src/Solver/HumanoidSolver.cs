using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt;

/// <summary>
/// Full body solver: limbs in closed form, the spine as one small convex problem. It keeps no state between frames, so the pose depends only on the targets and does
/// not depend on the frame rate.
///
/// Bone axes never matter: inside the solver a bone's rotation is the delta from its rest rotation (identity in rest),
/// and an offset is the rest vector from the parent. Only those deltas and the hips position are solved, so bone
/// lengths cannot change.
///
/// Priority when targets conflict:
///   1. head rotation, always exact
///   2. head position (in lock mode Hip after the hips and the chest rotation, as far as the spine reaches)
///   3. hand and foot rotation, always exact; hand and foot position, as far as the limb reaches
///   4. hips and chest rotation, always exact
///   5. hips position: Head keeps its direction from the head, Both keeps it until the spine cannot reach
///   6. elbow and knee position (exact when the limb lengths allow it), chest position (Both only)
/// In Head and Both the hips also give way, within the spine's reach, to feet that the legs cannot reach.
/// </summary>
public sealed partial class HumanoidSolver : IHumanoidSolver
{
    const int N = (int)Bone.Count;

    static readonly Bone[][] ParentCandidates = BuildParents();

    readonly bool[] _has = new bool[N];
    readonly int[] _parent = new int[N];
    readonly Vector3[] _restP = new Vector3[N];
    readonly Quaternion[] _restR = new Quaternion[N];
    readonly Vector3[] _offset = new Vector3[N];

    readonly Quaternion[] _d = new Quaternion[N];
    readonly Vector3[] _p = new Vector3[N];
    readonly Pose[] _good = new Pose[N];

    Limb _armL, _armR, _legL, _legR;
    int _top;
    bool _ready;

    // Copies of the targets, with rotations turned into deltas.
    struct Goal { public bool On; public Vector3 P; public Quaternion D; }
    Goal _head, _hips, _chest, _handL, _handR, _footL, _footR, _elbowL, _elbowR, _kneeL, _kneeR;

    /// <summary>When a required bone is missing or not usable, <see cref="Solve"/> returns false.</summary>
    public void SetSkeleton(RestSkeleton rest)
    {
        _ready = false;
        for (int i = 0; i < N; i++)
        {
            var pose = rest.Bones[i] ?? default;
            _has[i] = rest.Bones[i].HasValue && Geo.Clean(ref pose);
            _restP[i] = pose.Position;
            _restR[i] = pose.Rotation;
            _d[i] = Quaternion.Identity;
        }

        ReadOnlySpan<Bone> required =
        [
            Hips, Head, LeftUpperArm, LeftLowerArm, LeftHand, RightUpperArm, RightLowerArm, RightHand,
            LeftUpperLeg, LeftLowerLeg, LeftFoot, RightUpperLeg, RightLowerLeg, RightFoot,
        ];
        foreach (var b in required)
            if (!_has[(int)b]) return;

        for (int i = 0; i < N; i++)
        {
            _parent[i] = -1;
            foreach (var c in ParentCandidates[i])
                if (_has[(int)c]) { _parent[i] = (int)c; break; }
            _offset[i] = _parent[i] < 0 || !_has[i] ? Vector3.Zero : _restP[i] - _restP[_parent[i]];
        }

        _top = _parent[(int)Neck];
        if (_top < 0) _top = _parent[(int)Head];
        SetupSpine();
        _armL = new Limb(_restP, LeftUpperArm, LeftLowerArm, LeftHand, -Vector3.UnitZ);
        _armR = new Limb(_restP, RightUpperArm, RightLowerArm, RightHand, -Vector3.UnitZ);
        _legL = new Limb(_restP, LeftUpperLeg, LeftLowerLeg, LeftFoot, Vector3.UnitZ);
        _legR = new Limb(_restP, RightUpperLeg, RightLowerLeg, RightFoot, Vector3.UnitZ);
        SetupPoles();
        _ready = _headLength > 1e-5f && _armL.Usable && _armR.Usable && _legL.Usable && _legR.Usable;
        Reset();
    }

    /// <summary>The solver is stateless apart from the pose repeated for unusable input, which becomes the rest pose.</summary>
    public void Reset()
    {
        for (int i = 0; i < N; i++) _good[i] = _has[i] ? new Pose(_restP[i], _restR[i]) : default;
    }

    public bool Solve(in SolveTargets targets, SolverSettings settings, float deltaTime, SolvedPose output)
    {
        if (!_ready) return false;
        if (Read(targets) && Run(settings) && Forward())
        {
            for (int i = 0; i < N; i++)
                if (_has[i]) _good[i] = new Pose(_p[i], Quaternion.Normalize(_d[i] * _restR[i]));
            Array.Copy(_good, output.Bones, N);
            return true;
        }
        Array.Copy(_good, output.Bones, N);
        return false;
    }

    /// <summary>Head and hands must be usable. An unusable optional target counts as not tracked.</summary>
    bool Read(in SolveTargets t)
    {
        _head = Take(t.Head, Head);
        _handL = Take(t.LeftHand, LeftHand);
        _handR = Take(t.RightHand, RightHand);
        _hips = Take(t.Hips, Hips);
        _footL = Take(t.LeftFoot, LeftFoot);
        _footR = Take(t.RightFoot, RightFoot);
        _elbowL = Take(t.LeftElbow, LeftLowerArm);
        _elbowR = Take(t.RightElbow, RightLowerArm);
        _kneeL = Take(t.LeftKnee, LeftLowerLeg);
        _kneeR = Take(t.RightKnee, RightLowerLeg);
        _chest = _chestIndex >= 0 ? Take(t.Chest, (Bone)_chain[_chestIndex]) : default;
        return _head.On && _handL.On && _handR.On;
    }

    Goal Take(Pose? target, Bone bone)
    {
        if (target is not { } pose || !Geo.Clean(ref pose)) return default;
        return new Goal { On = true, P = pose.Position, D = Quaternion.Normalize(pose.Rotation * _restR[(int)bone].Inv()) };
    }

    bool Run(SolverSettings s)
    {
        float soft = Setting(s.SoftReach, 1, 0, 3) * 0.03f;
        float keep = Setting(s.SpineCurveKeep, 1, 0, 1);
        float shoulder = Setting(s.ShoulderWeight, 1, 0, 2);
        float twist = Setting(s.TwistSpread, 1, 0, 1.5f);
        float elbowAngle = Setting(s.ElbowAngleOffset, 0, -180, 180) * Geo.Deg;
        float kneeAngle = Setting(s.KneeAngleOffset, 0, -180, 180) * Geo.Deg;

        var hips = _hips;
        var mode = s.LockMode;
        if (!hips.On)
        {
            hips = EstimateHips();
            mode = LockMode.Both;
            keep = 0; // The spine may straighten, so that a bent head does not lift the feet off the floor.
        }
        if (mode != LockMode.Hip)
            hips.P = PullToFeet(hips, _hips.On ? 0.15f * _legL.Max : float.PositiveInfinity);

        SolveSpine(hips, mode, soft, keep, 0);
        PlaceShoulder(false, shoulder);
        PlaceShoulder(true, shoulder);
        if (!_chest.On)
        {
            float turn = TurnToHands();
            if (turn != 0)
            {
                SolveSpine(hips, mode, soft, keep, turn);
                PlaceShoulder(false, shoulder);
                PlaceShoulder(true, shoulder);
            }
        }

        SolveArm(false, soft, twist, elbowAngle);
        SolveArm(true, soft, twist, elbowAngle);
        SolveLeg(false, soft, twist, kneeAngle);
        SolveLeg(true, soft, twist, kneeAngle);
        return true;
    }

    static float Setting(float value, float fallback, float min, float max) =>
        float.IsNaN(value) ? fallback : Math.Clamp(value, min, max);

    /// <summary>Positions of all bones from the solved rotations. False when anything is not finite.</summary>
    bool Forward()
    {
        for (int i = 0; i < N; i++)
        {
            if (!_has[i]) continue;
            float n = _d[i].LengthSquared();
            if (!(n > 0.5f && n < 2)) return false;
            _d[i] = Quaternion.Normalize(_d[i]);
            if (_parent[i] >= 0) _p[i] = Child(_parent[i], i);
            if (!Geo.Finite(_p[i])) return false;
        }
        return true;
    }

    Vector3 Child(int parent, int bone) => _p[parent] + _d[parent].Rot(_offset[bone]);

    static Bone[][] BuildParents()
    {
        var p = new Bone[N][];
        p[(int)Hips] = [];
        p[(int)Spine] = [Hips];
        p[(int)Chest] = [Spine, Hips];
        p[(int)UpperChest] = [Chest, Spine, Hips];
        p[(int)Neck] = [UpperChest, Chest, Spine, Hips];
        p[(int)Head] = [Neck, UpperChest, Chest, Spine, Hips];
        p[(int)LeftShoulder] = p[(int)RightShoulder] = [UpperChest, Chest, Spine, Hips];
        p[(int)LeftUpperArm] = [LeftShoulder, UpperChest, Chest, Spine, Hips];
        p[(int)RightUpperArm] = [RightShoulder, UpperChest, Chest, Spine, Hips];
        p[(int)LeftLowerArm] = [LeftUpperArm];
        p[(int)RightLowerArm] = [RightUpperArm];
        p[(int)LeftHand] = [LeftLowerArm];
        p[(int)RightHand] = [RightLowerArm];
        p[(int)LeftUpperLeg] = p[(int)RightUpperLeg] = [Hips];
        p[(int)LeftLowerLeg] = [LeftUpperLeg];
        p[(int)RightLowerLeg] = [RightUpperLeg];
        p[(int)LeftFoot] = [LeftLowerLeg];
        p[(int)RightFoot] = [RightLowerLeg];
        p[(int)LeftToes] = [LeftFoot];
        p[(int)RightToes] = [RightFoot];
        return p;
    }
}
