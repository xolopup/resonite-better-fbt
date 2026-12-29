using System.Numerics;
using static BetterFbt.Bone;

namespace BetterFbt;

public sealed partial class HumanoidSolver
{
    const int MaxSpine = 5;

    // Bones between hips and head, bottom to top. Segment i runs from bone i to bone i + 1 (the last one to the head).
    int _count;
    int _chestIndex;
    readonly int[] _chain = new int[MaxSpine];
    readonly Vector3[] _seg = new Vector3[MaxSpine];
    readonly float[] _segLength = new float[MaxSpine];
    readonly float[] _give = new float[MaxSpine];
    readonly float[] _mid = new float[MaxSpine];

    // Share of a bend and of a twist that the joint below bone i takes; the last entry is the head's own joint.
    readonly float[] _bendShare = new float[MaxSpine + 1];
    readonly float[] _twistShare = new float[MaxSpine + 1];

    readonly Vector3[] _s = new Vector3[MaxSpine];
    readonly bool[] _free = new bool[MaxSpine];
    float _headLength;

    void SetupSpine()
    {
        _count = 0;
        _chestIndex = -1;
        for (int b = (int)Spine; b <= (int)Neck; b++)
            if (_has[b]) _chain[_count++] = b;

        // The chest target drives the chest bone, or the nearest torso bone when the avatar has none.
        ReadOnlySpan<Bone> chestBones = [Chest, UpperChest, Spine];
        foreach (var c in chestBones)
            if (_chestIndex < 0)
                for (int i = 0; i < _count; i++)
                    if (_chain[i] == (int)c) _chestIndex = i;

        float total = 0;
        for (int i = 0; i < _count; i++)
        {
            _seg[i] = _offset[i + 1 < _count ? _chain[i + 1] : (int)Head];
            _segLength[i] = _seg[i].Length();
            total += _segLength[i];
        }
        float along = 0;
        for (int i = 0; i < _count; i++)
        {
            _mid[i] = total > 0 ? (along + _segLength[i] / 2) / total : 0.5f;
            along += _segLength[i];
            // The middle gives more than the ends, so that a sideways shift bends every joint and not only the end ones.
            _give[i] = 0.5f + 0.5f * MathF.Sin(MathF.PI * _mid[i]);
        }

        for (int i = 0; i <= _count; i++)
        {
            var bone = i < _count ? (Bone)_chain[i] : Head;
            (_bendShare[i], _twistShare[i]) = bone switch
            {
                Spine => (0.15f, 0.05f),
                Chest => (0.16f, 0.08f),
                UpperChest => (0.16f, 0.10f),
                Neck => (0.26f, 0.35f),
                _ => (0.27f, 0.42f),
            };
        }
        _headLength = (_restP[(int)Head] - _restP[(int)Hips]).Length();
    }

    /// <summary>
    /// Finds the rotations of all bones between hips and head, and the hips position.
    /// 1. Preferred shape: the rest curve, with the rotation from hips to head shared over the joints. A tracked chest
    ///    is fixed and splits the chain in two.
    /// 2. The wanted hips-head vector from the lock mode, eased and limited to what the spine can do.
    /// 3. The shape nearest to the preferred one that gives this vector (see <see cref="Pull"/>).
    /// 4. In Head and Both the hips take what is left, so the head is exact.
    /// </summary>
    void SolveSpine(in Goal hips, LockMode mode, float soft, float keep, float turn)
    {
        int h = (int)Hips, hd = (int)Head;
        _d[h] = hips.D;
        _d[hd] = _head.D;
        _p[h] = hips.P;

        var first = hips.D.Rot(_offset[_count > 0 ? _chain[0] : hd]);
        if (_count == 0)
        {
            if (mode != LockMode.Hip) _p[h] = _head.P - first;
            return;
        }

        int chest = _chest.On ? _chestIndex : -1;
        if (chest >= 0)
        {
            ShareRotation(0, chest, hips.D, _chest.D);
            _d[_chain[chest]] = _chest.D;
            ShareRotation(chest + 1, _count, _chest.D, _head.D);
        }
        else ShareRotation(0, _count, hips.D, _head.D);

        if (turn != 0)
        {
            var axis = Geo.Unit(_head.P - hips.P, hips.D.Rot(Vector3.UnitY));
            for (int i = 0; i < _count; i++)
                _d[_chain[i]] = Geo.AxisAngle(axis, turn * MathF.Sin(MathF.PI * _mid[i])) * _d[_chain[i]];
        }

        for (int i = 0; i < _count; i++) _s[i] = _d[_chain[i]].Rot(_seg[i]);

        if (mode == LockMode.Both && chest > 0 && _hips.On)
        {
            // Best effort only: a loose pull, because the hips and the head come first.
            for (int i = 0; i < _count; i++) _free[i] = i < chest;
            Pull(_chest.P - hips.P - first, 0.03);
        }

        var pinned = first;
        for (int i = 0; i < _count; i++)
        {
            _free[i] = i != chest;
            if (i == chest) pinned += _s[i];
        }
        PullToHead(pinned, mode, soft, keep, hips);

        if (mode == LockMode.Hip) return;
        var sum = first;
        for (int i = 0; i < _count; i++) sum += _s[i];
        _p[h] = _head.P - sum;
    }

    /// <summary>Gives chain bones [from, to) their share of the rotation from a to b; the joint at 'to' takes the last share.</summary>
    void ShareRotation(int from, int to, Quaternion a, Quaternion b)
    {
        float bendTotal = 0, twistTotal = 0;
        for (int i = from; i <= to; i++) { bendTotal += _bendShare[i]; twistTotal += _twistShare[i]; }
        float bend = 0, twist = 0;
        for (int i = from; i < to; i++)
        {
            bend += _bendShare[i] / bendTotal;
            twist += _twistShare[i] / twistTotal;
            _d[_chain[i]] = Geo.Between(a, b, bend, twist);
        }
    }

    void PullToHead(Vector3 pinned, LockMode mode, float soft, float keep, in Goal hips)
    {
        var natural = Vector3.Zero;
        float max = 0;
        int free = 0;
        for (int i = 0; i < _count; i++)
        {
            if (!_free[i]) continue;
            natural += _s[i];
            max += _segLength[i];
            free++;
        }
        float rest = natural.Length();
        if (free == 0 || rest < 1e-6f) return;
        natural /= rest;

        Vector3 wanted;
        float reach = rest;
        if (mode == LockMode.Head)
        {
            // Same length of spine, turned so that the hips stay on the tracked line.
            var line = SafeDirection(_head.P - hips.P, hips.D.Rot(Vector3.UnitY), 0.3f * _headLength);
            float along = Vector3.Dot(line, pinned);
            float inside = rest * rest - pinned.LengthSquared() + along * along;
            wanted = line * (along + MathF.Sqrt(Geo.SoftMax(inside, 0, 0.05f * rest * rest))) - pinned;
        }
        else
        {
            wanted = _head.P - hips.P - pinned;
            reach = mode == LockMode.Hip ? max : rest + (1 - keep) * (max - rest);
        }

        // Never fold back: the pull keeps a part along the natural direction, so its direction is always defined.
        float forward = Vector3.Dot(wanted, natural);
        wanted += natural * (Geo.SoftMax(forward, 0.4f * rest, 0.1f * rest) - forward);
        float distance = wanted.Length();
        float length = Geo.SoftChord(distance, rest, reach, 1.35f * soft * rest);
        float least = Shortest();
        length = Geo.SoftMax(length, least * rest, MathF.Min(0.05f, 1 - least) * rest);
        if (length < rest)
        {
            // Only the arch shortens the spine; the pull turns and stretches it. Pushing a chain together by its ends would
            // let it buckle to either side. What the arch cannot do is left to the hips.
            Arch(1 - length / rest, natural, hips.D);
            var arched = Vector3.Zero;
            for (int i = 0; i < _count; i++) if (_free[i]) arched += _s[i];
            length = MathF.Max(length, arched.Length());
        }
        Pull(wanted * (length / distance), 1e-4);
    }

    /// <summary>
    /// Shortest chord to allow, as a share of the natural one. It is 0.75, or more when the lower and the upper half
    /// of the free segments differ in length, because the shorter half would have to lean by more than 50 degrees.
    /// </summary>
    float Shortest()
    {
        float lower = 0, upper = 0;
        for (int i = 0; i < _count; i++)
            if (_free[i])
            {
                if (_mid[i] < 0.5f) lower += _segLength[i];
                else upper += _segLength[i];
            }
        float a = MathF.Min(lower, upper), b = MathF.Max(lower, upper);
        float lean = 0.766f * a / b;
        return MathF.Max(0.75f, (0.643f * a + b * MathF.Sqrt(1 - lean * lean)) / (a + b));
    }

    /// <summary>
    /// Shortens the spine by rounding the back, as a person does: the lower half leans back and the upper half forward.
    /// A spine that is already bent far backwards is bent further that way instead.
    /// </summary>
    void Arch(float compression, Vector3 along, Quaternion hips)
    {
        Geo.SwingTwist(hips.Inv() * _head.D, Vector3.UnitY, out var bend, out _);
        float side = Math.Clamp((bend.X + 60 * Geo.Deg) / (15 * Geo.Deg), -1, 1);
        float total = 0, square = 0, now = 0;
        for (int i = 0; i < _count; i++)
        {
            if (!_free[i]) continue;
            float lean = MathF.Cos(MathF.PI * _mid[i]);
            var back = Geo.Reject(-_d[_chain[i]].Rot(Vector3.UnitZ), along);
            total += _segLength[i];
            square += _segLength[i] * lean * lean;
            now += lean * Vector3.Dot(_s[i], back);
        }

        // A chain whose segments lean by angles x gets shorter by about mean(x * x) / 2. The curve it has already counts;
        // a curve to the other side has to be passed first, which is eased in to stay continuous.
        square += 0.02f * total;
        now = now / square * side;
        float has = MathF.Abs(now);
        float angle = 1.1f * (MathF.Sqrt(2 * compression * total / square + has * has) - has);
        if (now < 0) angle += 2 * has * Geo.Smooth(0, 0.5f * has, compression);
        angle = side * MathF.Min(angle, 1.2f);
        for (int i = 0; i < _count; i++)
        {
            if (!_free[i]) continue;
            var right = _d[_chain[i]].Rot(Vector3.UnitX);
            Turn(i, Geo.AxisAngle(right, -angle * MathF.Cos(MathF.PI * _mid[i])));
        }
    }

    void Turn(int i, Quaternion by)
    {
        _d[_chain[i]] = Quaternion.Normalize(by * _d[_chain[i]]);
        _s[i] = _d[_chain[i]].Rot(_seg[i]);
    }

    static Vector3 SafeDirection(Vector3 v, Vector3 fallback, float radius)
    {
        float fade = 1 - Geo.Smooth(0, radius, v.Length());
        return Geo.Unit(v + fallback * (radius * fade), fallback);
    }

    /// <summary>
    /// Turns the free segments so that they add up to <paramref name="target"/>. Every segment direction e becomes the
    /// direction of e + give * f, with one common force f: the shape an elastic chain takes when its end is pulled. The
    /// force minimizes a strictly convex function, so there is exactly one solution, it depends smoothly on the target,
    /// and the bend is spread over all segments. Directions are rounded off near zero length, where the function would have
    /// a corner. <paramref name="loose"/> limits the force; the error left is loose * f.
    /// </summary>
    void Pull(Vector3 target, double loose)
    {
        float total = 0;
        for (int i = 0; i < _count; i++) if (_free[i]) total += _segLength[i];
        if (total < 1e-6f) return;

        double tx = target.X / total, ty = target.Y / total, tz = target.Z / total;
        double fx = 0, fy = 0, fz = 0;
        double energy = Energy(fx, fy, fz, tx, ty, tz, total, loose);
        for (int round = 0; round < 40; round++)
        {
            double gx = loose * fx - tx, gy = loose * fy - ty, gz = loose * fz - tz;
            double xx = loose, yy = loose, zz = loose, xy = 0, xz = 0, yz = 0;
            for (int i = 0; i < _count; i++)
            {
                if (!_free[i] || _segLength[i] < 1e-6f) continue;
                double l = _segLength[i], give = _give[i];
                double x = _s[i].X / l + give * fx, y = _s[i].Y / l + give * fy, z = _s[i].Z / l + give * fz;
                double n = Math.Sqrt(x * x + y * y + z * z + Round);
                x /= n; y /= n; z /= n;
                double w = l / total * Unround, k = w * give / n;
                gx += w * x; gy += w * y; gz += w * z;
                xx += k * (1 - x * x); yy += k * (1 - y * y); zz += k * (1 - z * z);
                xy -= k * x * y; xz -= k * x * z; yz -= k * y * z;
            }
            if (gx * gx + gy * gy + gz * gz < 1e-13) break;

            // Newton step: solve the symmetric 3x3 system.
            double a = yy * zz - yz * yz, b = xz * yz - xy * zz, c = xy * yz - xz * yy;
            double det = xx * a + xy * b + xz * c;
            if (!(Math.Abs(det) > 1e-30)) break;
            double sx = -(a * gx + b * gy + c * gz) / det;
            double sy = -(b * gx + (xx * zz - xz * xz) * gy + (xy * xz - xx * yz) * gz) / det;
            double sz = -(c * gx + (xy * xz - xx * yz) * gy + (xx * yy - xy * xy) * gz) / det;
            double slope = gx * sx + gy * sy + gz * sz;

            // Where the chain is nearly straight the model is flat along it; short steps keep Newton on track.
            double size = Math.Sqrt(sx * sx + sy * sy + sz * sz), longest = 0.5 * (1 + Math.Sqrt(fx * fx + fy * fy + fz * fz));
            double step = size > longest ? longest / size : 1, next = energy;
            for (int half = 0; half < 30; half++, step *= 0.5)
            {
                next = Energy(fx + step * sx, fy + step * sy, fz + step * sz, tx, ty, tz, total, loose);
                if (next <= energy + 1e-4 * step * slope + 1e-15) break;
            }
            fx += step * sx; fy += step * sy; fz += step * sz;
            energy = next;
        }

        var force = new Vector3((float)fx, (float)fy, (float)fz);
        for (int i = 0; i < _count; i++)
        {
            if (!_free[i] || _segLength[i] < 1e-6f) continue;
            var e = _s[i] / _segLength[i];
            Turn(i, Geo.FromTo(e, Geo.Unit(e + _give[i] * force, e)));
        }
    }

    const double Round = 4e-4, Unround = 1.00019998;

    double Energy(double fx, double fy, double fz, double tx, double ty, double tz, double total, double loose)
    {
        double sum = 0.5 * loose * (fx * fx + fy * fy + fz * fz) - (fx * tx + fy * ty + fz * tz);
        for (int i = 0; i < _count; i++)
        {
            if (!_free[i] || _segLength[i] < 1e-6f) continue;
            double l = _segLength[i], give = _give[i];
            double x = _s[i].X / l + give * fx, y = _s[i].Y / l + give * fy, z = _s[i].Z / l + give * fz;
            sum += l / total * Unround / give * Math.Sqrt(x * x + y * y + z * z + Round);
        }
        return sum;
    }

    /// <summary>
    /// Hips without a tracker. The body axis runs from the feet to the head when the feet are tracked and far enough
    /// away. Otherwise it is the avatar root's up, because looking down must not tip the body over; from a tilt that a
    /// neck cannot do on its own, it follows the head (or the chest tracker).
    /// </summary>
    Goal EstimateHips()
    {
        var guide = _chest.On ? _chest.D : _head.D;
        var guideUp = guide.Rot(Vector3.UnitY);
        float tilt = MathF.Acos(Math.Clamp(guideUp.Y, -1, 1));
        float follow = _chest.On ? Geo.Smooth(10 * Geo.Deg, 100 * Geo.Deg, tilt) : Geo.Smooth(50 * Geo.Deg, 140 * Geo.Deg, tilt);
        var axis = Geo.Unit(Vector3.Cross(Vector3.UnitY, guideUp), Vector3.UnitX);
        var up = Geo.AxisAngle(axis, tilt * follow).Rot(Vector3.UnitY);

        var body = Geo.FromTo(guideUp, up) * guide;

        var feet = Vector3.Zero;
        var restFeet = Vector3.Zero;
        var feetRight = Vector3.Zero;
        int count = 0;
        if (_footL.On) { feet += _footL.P; restFeet += _restP[(int)LeftFoot]; feetRight += _footL.D.Rot(Vector3.UnitX); count++; }
        if (_footR.On) { feet += _footR.P; restFeet += _restP[(int)RightFoot]; feetRight += _footR.D.Rot(Vector3.UnitX); count++; }
        if (count > 0)
        {
            var toHead = _head.P - feet / count;
            var restToHead = _restP[(int)Head] - restFeet / count;
            float standing = Geo.Smooth(0.45f, 0.9f, toHead.Length() / restToHead.Length());
            var now = body.Rot(Vector3.Normalize(restToHead));
            var line = Geo.Unit(Vector3.Lerp(now, Geo.Unit(toHead, now), standing), now);
            body = Geo.FromTo(now, line) * body;
            up = body.Rot(Vector3.UnitY);

            var right = Geo.Reject(feetRight, up);
            float yaw = Geo.SignedAngle(body.Rot(Vector3.UnitX), right, up);
            float share = 0.5f * standing * Geo.Smooth(0, 0.5f, right.Length() / count);
            body = Geo.AxisAngle(up, Geo.Taper(yaw) * share) * body;
        }
        body = Quaternion.Normalize(body);

        var anchor = _chest.On ? _chest.P : _head.P;
        int anchorBone = _chest.On ? _chain[_chestIndex] : (int)Head;
        return new Goal { On = true, D = body, P = anchor - body.Rot(_restP[anchorBone] - _restP[(int)Hips]) };
    }

    /// <summary>Moves the hips towards tracked feet that the straight legs cannot reach.</summary>
    Vector3 PullToFeet(in Goal hips, float limit)
    {
        var move = Vector3.Zero;
        for (int round = 0; round < 4; round++)
            move += 0.5f * (LegGap(hips, _footL, LeftUpperLeg, _legL, move) + LegGap(hips, _footR, RightUpperLeg, _legR, move));
        float l = move.Length();
        if (l > 0 && float.IsFinite(limit)) move *= limit * MathF.Tanh(l / limit) / l;
        return hips.P + move;
    }

    Vector3 LegGap(in Goal hips, in Goal foot, Bone upperLeg, in Limb leg, Vector3 move)
    {
        if (!foot.On) return Vector3.Zero;
        var v = foot.P - (hips.P + move + hips.D.Rot(_offset[(int)upperLeg]));
        float l = v.Length();
        return l > leg.Max ? v * ((l - leg.Max) / l) : Vector3.Zero;
    }

    /// <summary>Without a chest tracker the torso may turn a little to bring a hand into reach.</summary>
    float TurnToHands()
    {
        var axis = Geo.Unit(_head.P - _p[(int)Hips], _d[(int)Hips].Rot(Vector3.UnitY));
        float torque = 0, lever = 0;
        AddHand(_handL, LeftUpperArm, _armL);
        AddHand(_handR, RightUpperArm, _armR);
        return lever > 1e-9f && torque != 0 ? Geo.SoftLimit(torque / lever, 0.35f, 0.35f) : 0;

        void AddHand(in Goal hand, Bone upperArm, in Limb arm)
        {
            var root = _p[(int)upperArm];
            var r = Geo.Reject(root - _p[(int)Hips], axis);
            lever += r.LengthSquared();
            var v = hand.P - root;
            float l = v.Length();
            if (l > arm.Max) torque += Vector3.Dot(Vector3.Cross(r, v * ((l - arm.Max) / l)), axis);
        }
    }
}
