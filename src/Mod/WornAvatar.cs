using System.Runtime.CompilerServices;
using Elements.Core;
using FrooxEngine;
using FrooxEngine.CommonAvatar;
using FrooxEngine.FinalIK;
using HarmonyLib;

namespace BetterFbt.Mod;

/// <summary>Everything the mod does for the avatar the local user wears.</summary>
internal sealed class WornAvatar
{
    private static readonly ConditionalWeakTable<VRIKAvatar, WornAvatar> All = new();
    private static readonly List<WornAvatar> Equipped = new();
    private const int SlowCheckInterval = 30;

    private readonly AvatarRig _rig;
    private readonly ActivityFade _activity = new();
    private readonly DirectWriter _direct;
    private readonly SolverSettings _solverSettings = new();
    private readonly SolvedPose _solved = new();
    private readonly float3[] _stockPositions = new float3[AvatarRig.BoneCount];
    private readonly floatQ[] _stockRotations = new floatQ[AvatarRig.BoneCount];

    private HashSet<BodyPart> _calibrated = new();
    private (string Capture, float UserHeight, ScaleMode Mode, float Blend)? _applied;
    private bool _manuallyCalibrated, _stockCalibratorOpen, _equipped;
    private int _slowCheck;

    private HeldValue<float>? _chestByHands, _avatarAngle, _userAngle;
    private UserPoseController? _userPose;

    private IHumanoidSolver? _solver;
    private bool _solverCreated, _solverBroken;
    private int _solverRest = -1;
    private StreamedPose? _streamed;
    private int _streamFailures, _streamPause, _relinkWait;
    private string? _key;
    private Vector3 _hipsMoved;

    private WornAvatar(VRIKAvatar avatar)
    {
        _rig = new AvatarRig(avatar);
        _direct = new DirectWriter(_rig);
    }

    internal AvatarRig Rig => _rig;
    internal bool IsEquipped => _equipped && _rig.Avatar is { IsRemoved: false, IsEquipped: true };
    internal string Key => _key ??= _rig.CreateKey();
    internal LockMode LockMode => Storage.Overrides.Find(Key)?.Lock ?? ModSettings.Lock.Value;
    internal ScaleMode ScaleMode => Storage.Overrides.Find(Key)?.Scale ?? ModSettings.Scale.Value;
    internal bool HasChestRotation => _calibrated.Contains(BodyPart.Chest);

    internal static bool IsOwn(VRIKAvatar avatar) => avatar.IsUnderLocalUser && avatar.IsEquipped;

    internal static WornAvatar? Find(VRIKAvatar? avatar) => avatar != null && All.TryGetValue(avatar, out var worn) ? worn : null;

    /// <summary>The avatar the local user wears in this world.</summary>
    internal static WornAvatar? Current(World world) =>
        Find(world.LocalUser?.Root?.GetRegisteredComponent<VRIKAvatar>(a => a.IsEquipped));

    internal static WornAvatar GetOrCreate(VRIKAvatar avatar) => All.GetValue(avatar, a => new WornAvatar(a));

    private bool Calibrating => CalibrationSession.Active?.IsFor(this) == true;

    private bool SolverWanted => ModSettings.UseSolver.Value && !_solverBroken && Solver != null;

    private IHumanoidSolver? Solver
    {
        get
        {
            if (!_solverCreated)
            {
                _solverCreated = true;
                Guard.Run("Creating the custom solver", () => _solver = SolverFactory.Create());
            }
            return _solver;
        }
    }

    /// <summary>Every frame, right before the stock IK of the worn avatar.</summary>
    internal void Tick()
    {
        if (!_equipped)
        {
            _equipped = true;
            Equipped.Add(this);
            _slowCheck = 0;
            _activity.Reset();
            _solver?.Reset();
            StreamedPose.RestoreStockDrives(_rig.Ik); // in case something was left over
        }
        if (!_rig.Refresh())
        {
            ReleaseAll();
            return;
        }
        if (_slowCheck-- <= 0)
        {
            _slowCheck = SlowCheckInterval;
            _stockCalibratorOpen = _rig.Avatar.World.GetGloballyRegisteredComponent<FullBodyCalibrator>(
                c => c.TargetUser.Target == _rig.Avatar.LocalUser) != null;
            Guard.Run("Applying the calibration", UpdateCalibration);
        }

        var weight = _activity.Update(_rig.IsFullBodyTracked, _rig.Avatar.Time.Delta);
        Guard.Run("Settings while full body is active", () => UpdateHolds(weight > 0f && !Calibrating));
        UpdateStreaming(weight);
    }

    // ---- calibration ----

    /// <summary>Fits the avatar to the stored capture when that has not been done yet or something changed.</summary>
    private void UpdateCalibration()
    {
        if (Calibrating || Storage.Capture is not { } capture)
            return;
        var mapping = TrackerMap.Read(_rig.Avatar.InputInterface);
        if (mapping.Count == 0)
            return; // trackers are off
        if (!capture.Matches(mapping))
        {
            ForgetCalibration();
            return;
        }
        if (!ModSettings.ReuseCapture.Value || _manuallyCalibrated)
            return;
        // A new scale does not matter, the offsets scale with the avatar. A new user height does.
        if (_applied != Stamp(capture))
            ApplyCapture(capture);
    }

    private (string, float, ScaleMode, float) Stamp(UserCapture capture) =>
        (capture.Id, _rig.Avatar.InputInterface.UserHeight, ScaleMode, ModSettings.ScaleBlend.Value);

    /// <returns>True when arm span was wanted but is not known.</returns>
    internal bool ApplyCapture(UserCapture capture, UndoLog? undo = null)
    {
        var own = undo ?? new UndoLog();
        _applied = Stamp(capture); // also after a failure, so that it is not tried again every frame
        try
        {
            _calibrated = CalibrationApplier.Apply(_rig, capture, ScaleMode, own, out var armSpanMissing);
            if (undo == null)
                own.Commit();
            if (armSpanMissing)
                Guard.Info("No arm span is known, so the avatar is scaled by height. Calibrate in a T-pose to measure it.");
            return armSpanMissing;
        }
        catch when (undo == null)
        {
            own.Rollback(e => Guard.Fail("Undoing the calibration", e));
            throw;
        }
    }

    /// <summary>The stock calibrator changes hips and feet only, so our offsets for the other joints stay.</summary>
    internal void MarkManuallyCalibrated() => _manuallyCalibrated = true;

    internal void MarkCalibratedByMod()
    {
        _manuallyCalibrated = false;
        _slowCheck = 90; // the game takes over the new tracker mapping a little later
    }

    /// <summary>The offsets were put back, so what was applied before is unknown: apply the stored capture again.</summary>
    internal void CalibrationCancelled()
    {
        _applied = null;
        RecheckSoon();
    }

    private void ForgetCalibration()
    {
        if (_applied == null)
            return;
        CalibrationApplier.ResetJoints(_rig, _calibrated);
        _calibrated = new();
        _applied = null;
    }

    /// <summary>Called after a choice for this avatar changed.</summary>
    internal void RecheckSoon() => _slowCheck = 0;

    // ---- settings while full body is active ----

    private void UpdateHolds(bool active)
    {
        Hold(ref _chestByHands, ModSettings.NoChestByHands.Value, _rig.Solver.spine.RotateChestByHands);
        Hold(ref _avatarAngle, ModSettings.NoWalkAnimation.Value, _rig.Avatar.HorizontalBodyAngle);
        // The avatar has its own angle, but the walk animation of the foot nodes uses the one of the user.
        _userPose = _userPose is { IsRemoved: false } ? _userPose
            : _rig.Avatar.LocalUser.Root?.GetRegisteredComponent<UserPoseController>();
        if (_userPose != null)
            Hold(ref _userAngle, ModSettings.NoWalkAnimation.Value, _userPose.BodyHorizontalAngle);

        void Hold(ref HeldValue<float>? value, bool enabled, Sync<float> field)
        {
            if (active && enabled)
                (value ??= new HeldValue<float>(() => field.Value, v => { if (!field.IsRemoved) field.Value = v; }, 0f)).Hold();
            else
                value?.Release();
        }
    }

    private void ReleaseHolds()
    {
        Guard.Run("Restoring settings", () => _chestByHands?.Release());
        Guard.Run("Restoring settings", () => _avatarAngle?.Release());
        Guard.Run("Restoring settings", () => { if (_userPose is { IsRemoved: false }) _userAngle?.Release(); });
        (_chestByHands, _avatarAngle, _userAngle, _userPose) = (null, null, null, null);
    }

    // ---- leaving ----

    /// <summary>
    /// Leaves the avatar as it was: on dequip, and before it is saved or copied. Everything comes back by itself in
    /// later frames when the avatar is still worn.
    /// </summary>
    internal void ReleaseAll()
    {
        CalibrationSession.CancelFor(this);
        StopStreaming(pauseFrames: 60);
        ReleaseHolds();
    }

    internal void Dequipped()
    {
        ReleaseAll();
        _equipped = false;
        Equipped.Remove(this);
    }

    /// <summary>Normally the dequip call comes first. This catches an avatar that was lost in any other way.</summary>
    internal static void ReleaseLost(World world)
    {
        for (var i = Equipped.Count - 1; i >= 0; i--)
        {
            var worn = Equipped[i];
            var avatar = worn._rig.Avatar;
            if (avatar.World is null or { IsDisposed: true })
                Equipped.RemoveAt(i);
            else if (avatar.World == world && (avatar.IsRemoved || !IsOwn(avatar)))
                worn.Dequipped();
        }
    }

    // ---- hips and head lock ----

    /// <summary>
    /// Moves the hips tracker's own slot. The engine already sends that slot through a stream, so everyone sees the
    /// result, no messages are added, and nothing is left behind.
    /// </summary>
    internal void CorrectHips(AvatarPoseNode node)
    {
        _hipsMoved = Vector3.Zero;
        if (!_equipped || Calibrating || _stockCalibratorOpen || node != _rig.Avatar.PelvisNode
            || !_rig.Avatar.PelvisCalibrated.Value || _rig.Rest.Bones[(int)Bone.Hips] == null
            || LockMode == LockMode.Hip || _streamed != null || !_rig.IsTracked(BodyPart.Hips))
            return;
        var source = node.EquippingSlot;
        var positioner = source.Slot.GetComponentInParents<TrackedDevicePositioner>();
        if (positioner?.Slot is not { } device
            || device.GetComponent<TransformStreamDriver>() is not { Position.IsLinkValid: true } driver
            || driver.Position.Target != device.Position_Field || driver.PositionStream.Target?.User != device.LocalUser)
            return; // without the stream this would send a message every frame

        var space = _rig.Space;
        var hips = Target(node, _rig.Avatar.PelvisProxy);
        var head = Target(_rig.Avatar.HeadNode, _rig.Avatar.HeadProxy);
        var corrected = HipLock.Correct(LockMode, hips, head, HipLock.RestLength(_rig.Rest), HipLock.Reach(_rig.Rest));
        var delta = (corrected - hips).ToEngine();
        if (delta.SqrMagnitude < 1e-12f || delta.IsNaN)
            return;
        device.LocalPosition += space.LocalVectorToSpace(in delta, device.Parent);
        _hipsMoved = corrected - hips;

        // The pose nodes still have last frame's pose here, so the targets are computed from their sources.
        Vector3 Target(AvatarPoseNode poseNode, Slot target)
        {
            poseNode.EquippingSlot.GetUnfilteredPoseData(out var position, out var rotation, out _);
            var offset = target.PoseIn(space).RelativeTo(poseNode.Slot.PoseIn(space));
            return new Pose(position.ToNumerics(), Quaternion.Normalize(rotation.ToNumerics())).Point(offset.Position);
        }
    }

    // ---- custom solver ----

    private void UpdateStreaming(float weight)
    {
        if (_streamPause > 0)
            _streamPause--;
        var wanted = ModSettings.Show.Value == ShowToOthers.Streamed && ModPatches.StreamingAllowed && SolverWanted && !Calibrating
                     && !_stockCalibratorOpen && weight >= 1f && _streamFailures < 3;
        if (_streamed != null && (!wanted || !_streamed.Check()))
        {
            if (wanted)
            {
                _streamFailures++;
                Guard.Warn($"The streamed pose lost its bones (attempt {_streamFailures} of 3). Showing it only to you.");
            }
            StopStreaming(wanted ? 300 : 0);
        }
        if (_streamed == null && wanted && _streamPause == 0 && !Guard.Run("Streamed pose: start", () => _streamed = StreamedPose.Start(_rig)))
            _streamFailures++;
        if (_streamed == null && wanted && _streamPause == 0)
            _streamPause = 60; // not possible right now
    }

    private void StopStreaming(int pauseFrames)
    {
        if (_streamed == null)
            return;
        var streamed = _streamed;
        _streamed = null;
        _streamPause = pauseFrames;
        _relinkWait = 10;
        Guard.Run("Streamed pose: release", streamed.Release);
    }

    /// <summary>Inside the VRIK's update, before the stock solve.</summary>
    /// <returns>True when the stock solve must not run.</returns>
    internal bool SolveInsteadOfStock()
    {
        if (_streamed is not { } streamed)
        {
            // Just given back: the links are granted at the end of the update. Before that, every bone the stock IK
            // writes would be sent as a normal change.
            return _relinkWait > 0 && _relinkWait-- > 0 && !StreamedPose.IsStockLinked(_rig.Ik);
        }
        // Weights, gaits, haptics and the floor height still come from the stock code.
        _rig.Solver.OnPreUpdate.Target?.Invoke();
        if (!streamed.IsReady)
            return true; // the links are granted at the end of the update; nobody may write until then
        if (Solve())
            WriteSolved(streamed, 1f, withRoot: true);
        else
            StopStreaming(pauseFrames: 300); // the stock IK goes on in the next frame
        return true;
    }

    /// <summary>Inside the VRIK's update, after the stock solve and its last corrections.</summary>
    internal void SolveAfterStock()
    {
        if (Calibrating)
        {
            CalibrationSession.Active!.ShowRestPose(_direct);
            return;
        }
        if (_streamed != null || !SolverWanted || !(_activity.Weight > 0f) || _rig.Rest.Bones[(int)Bone.Hips] == null)
            return;
        if (Solve())
            WriteSolved(_direct, _activity.Weight, withRoot: false);
    }

    private bool Solve()
    {
        try
        {
            var solver = Solver!;
            if (_solverRest != _rig.RestVersion)
            {
                solver.SetSkeleton(_rig.Rest);
                _solverRest = _rig.RestVersion;
            }
            ModSettings.CopyTo(_solverSettings, LockMode);
            var targets = _rig.ReadTargets(_calibrated);
            // The move is for the stock IK that others see. The solver applies the lock mode itself.
            if (targets.Hips is { } hips)
                targets.Hips = hips with { Position = hips.Position - _hipsMoved };
            if (!solver.Solve(in targets, _solverSettings, _rig.Avatar.Time.Delta, _solved))
                return false;
            for (var b = 0; b < (int)Bone.Count; b++)
                if (_rig.Rest.Bones[b] != null && !_solved.Bones[b].IsFinite())
                    throw new InvalidOperationException($"The solver returned an unusable pose for {(Bone)b}.");
            return true;
        }
        catch (Exception e)
        {
            _solverBroken = true; // for this avatar, until it is loaded again
            Guard.Fail("The custom solver", e);
            return false;
        }
    }

    private void WriteSolved(IBoneWriter writer, float weight, bool withRoot)
    {
        var space = _rig.Space;
        if (weight < 1f)
            for (var i = 1; i < AvatarRig.BoneCount; i++)
                if (_rig.BoneSlot(i) is { } slot)
                    (_stockPositions[i], _stockRotations[i]) = (slot.LocalPosition, slot.LocalRotation);

        if (withRoot)
        {
            var hips = _solved.Bones[(int)Bone.Hips];
            var yaw = PoseMath.Yaw(hips.Rotation * Quaternion.Conjugate(_rig.Rest.Bones[(int)Bone.Hips]!.Value.Rotation));
            WriteRoot(writer, _rig, new Pose(new Vector3(hips.Position.X, 0f, hips.Position.Z), yaw));
        }
        // Parents come before their children in this order, so each local pose uses the new pose of its parent.
        for (var i = 1; i < AvatarRig.BoneCount; i++)
        {
            if (_rig.BoneSlot(i) is not { } slot)
                continue;
            var pose = _solved.Bones[(int)AvatarRig.BoneOfIndex[i]!.Value];
            // Hips move freely, and the head may be a little off the neck to be exactly at the headset.
            var position = i == 1 || (i == 5 && !withRoot)
                ? space.LocalPointToSpace(pose.Position.ToEngine(), slot.Parent) : _rig.RestLocal(i).Position;
            var rotation = space.LocalRotationToSpace(pose.Rotation.ToEngine(), slot.Parent);
            if (weight < 1f)
            {
                position = MathX.Lerp(in _stockPositions[i], in position, weight);
                rotation = MathX.Slerp(_stockRotations[i], rotation, weight);
            }
            writer.Position(i, position);
            writer.Rotation(i, rotation);
        }
    }

    internal static void WriteRoot(IBoneWriter writer, AvatarRig rig, in Pose pose)
    {
        var root = rig.BoneSlot(0)!;
        var rotation = rig.Solver.ForwardFlipped.Value
            ? pose.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) : pose.Rotation;
        writer.Position(0, rig.Space.LocalPointToSpace(pose.Position.ToEngine(), root.Parent));
        writer.Rotation(0, rig.Space.LocalRotationToSpace(rotation.ToEngine(), root.Parent));
    }
}
