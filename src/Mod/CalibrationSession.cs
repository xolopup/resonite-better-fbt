using Elements.Core;
using FrooxEngine;
using Renderite.Shared;
using TrackerState = BetterFbt.Geometry.TrackerState;

namespace BetterFbt.Mod;

/// <summary>
/// "Stand inside your avatar": shows the worn avatar in its rest pose around the user until the triggers are pulled.
/// Nothing but the avatar's scale changes before that, and everything is taken back when it does not finish.
/// </summary>
internal sealed class CalibrationSession
{
    private const float Timeout = 180f, ScaleStep = 0.01f, PlanInterval = 0.15f, ProblemSeconds = 4f;

    private readonly World _world;
    private readonly WornAvatar _worn;
    private readonly CalibrationPanel _panel;
    private readonly TrackerMarkers _markers;
    private readonly UndoLog _undo = new();
    private readonly TriggerGate _gate = new(ModSettings.OneTrigger.Value, ModSettings.Countdown.Value);
    private readonly float _oldCompensation;
    private List<MappableTrackedObject> _trackers = new();
    private string? _problem, _problemAtTrigger;
    private float _time, _scaleTime, _planTime, _problemTime;

    internal static CalibrationSession? Active { get; private set; }

    private CalibrationSession(World world, WornAvatar worn, CalibrationPanel panel)
    {
        (_world, _worn, _panel) = (world, worn, panel);
        _markers = new TrackerMarkers(worn.Rig.Space);
        _oldCompensation = worn.Rig.Avatar.HeightCompensation.Value;
        _undo.Add(() =>
        {
            if (!worn.Rig.Avatar.IsRemoved)
                worn.Rig.Avatar.HeightCompensation.Value = _oldCompensation;
        });
    }

    internal bool IsFor(WornAvatar worn) => _worn == worn;

    /// <summary>Starts a calibration, or cancels the running one.</summary>
    internal static void Toggle(World world)
    {
        if (Active != null)
            Active.Cancel();
        else if (RemoveStockCalibrators(world))
            // Closing it takes the avatar off and puts it on again, which would end our calibration.
            world.RunInUpdates(10, () => Guard.Run("Starting the calibration", () => Start(world)));
        else
            Start(world);
    }

    private static bool RemoveStockCalibrators(World world)
    {
        var open = world.GetGloballyRegisteredComponents<FullBodyCalibrator>(c => c.TargetUser.Target == world.LocalUser);
        foreach (var calibrator in open)
            calibrator.Slot.Destroy();
        return open.Count > 0;
    }

    private static void Start(World world)
    {
        if (Active != null)
            return;
        try
        {
            var panel = CalibrationPanel.Open(world);
            if (!world.InputInterface.VR_Active)
                panel.ShowMessage("Only works in VR.");
            else if (WornAvatar.Current(world) is not { } worn || !worn.IsEquipped || !worn.Rig.Refresh())
                panel.ShowMessage("This avatar has no VRIK.");
            else
            {
                worn.ReleaseAll();
                panel.Show("");
                Active = new CalibrationSession(world, worn, panel);
            }
        }
        catch
        {
            CalibrationPanel.CloseOpen();
            throw;
        }
    }

    /// <summary>Every frame, from the local user's root.</summary>
    internal static void UpdateActive(World world)
    {
        // Before the world check: a session in a world that was left would never end otherwise.
        if (Active is { } session && session._world.IsDisposed)
            Active = null;
        else if (Active is { } running && running._world == world && !Guard.Run("Calibration", running.Update))
            running.Cancel("Failed. Nothing changed.");
        if (!Guard.Run("Calibration panel", () => CalibrationPanel.UpdateOpen(world)))
        {
            // Without the panel there is no way to cancel.
            if (Active?._world == world)
                Active.Cancel();
            CalibrationPanel.CloseOpen();
        }
    }

    /// <summary>The triggers that are held now pressed a button of the panel.</summary>
    internal void IgnoreHeldTriggers() => _gate.Disarm();

    private void Update()
    {
        if (_panel.IsClosed || _world.Focus == World.WorldFocus.Background || !_worn.IsEquipped || !_worn.Rig.Refresh())
        {
            Cancel();
            return;
        }
        var input = _world.InputInterface;
        var delta = _world.Time.Delta;
        input.SupressMaintainHeightInNextUpdate();
        if ((_time += delta) > Timeout)
        {
            Cancel("Timed out.");
            return;
        }
        var head = HeadPose(input);
        UpdateMarkers(input, head, delta);
        var fire = false;
        if (head.Position.Y >= TrackerClassifier.MinHeadHeight)
        {
            UpdateScale(input, head.Position.Y, delta);
            var (left, right) = (Held(input, Chirality.Left), Held(input, Chirality.Right));
            // The button itself may hear of the press only later in this frame.
            if ((left || right) && _panel.IsPointedAt)
                _gate.Disarm();
            fire = _gate.Update(left, right, delta);
        }
        if (fire)
            Finish(input, head);
        if (Active == this)
        {
            var problem = _problem ?? (_time < _problemTime ? _problemAtTrigger : null);
            var status = CalibrationText.Status(head.Position.Y, problem, ModSettings.OneTrigger.Value, _gate.Remaining);
            _panel.Show(status, status == problem ? RadiantUI_Constants.Hero.RED : null);
        }
    }

    private void UpdateMarkers(InputInterface input, in Pose head, float delta)
    {
        if ((_planTime -= delta) <= 0f)
        {
            _planTime = PlanInterval;
            _trackers = TrackerMap.Assignable(input);
            var states = States(_trackers);
            var plan = Plan(input, states, head);
            _problem = plan.Problem;
            var eyes = head.Position;
            _markers.SetLabels(states.Select((s, i) => MarkerLabel.Create(s, plan.Parts[i], eyes)).ToList());
        }
        for (var i = 0; i < _trackers.Count; i++)
            _markers.Move(i, _trackers[i].Position, head);
    }

    // Not IsDeviceActive: it is only true for a tracker that is mapped already.
    private static List<TrackerState> States(List<MappableTrackedObject> trackers) =>
        trackers.Select(t => new TrackerState(TrackerMap.DevicePose(t), t.IsTracking, TrackerMap.IsEnabled(t))).ToList();

    private static TrackerPlan Plan(InputInterface input, List<TrackerState> states, in Pose head) =>
        TrackerPlan.Create(states, head, HandPosition(input, BodyNode.LeftHand), HandPosition(input, BodyNode.RightHand));

    private static Vector3 HandPosition(InputInterface input, BodyNode hand) =>
        TrackerMap.NodePose(input.GetBodyNode(hand)).Position;

    private static bool Held(InputInterface input, Chirality side) =>
        input.GetControllerNode(side)?.ActionPrimary.Held == true;

    private static Pose HeadPose(InputInterface input) => TrackerMap.DevicePose(input.GetBodyNode(BodyNode.Head));

    /// <summary>Makes the avatar as high as the user. In steps, because this value is sent to everyone.</summary>
    private void UpdateScale(InputInterface input, float headHeight, float delta)
    {
        _scaleTime += delta;
        var avatar = _worn.Rig.Avatar;
        if (_scaleTime < 0.5f || !(input.UserHeight > 0.8f))
            return;
        var wanted = Calibration.HeightCompensation(ScaleMode.Height, 0f, headHeight, input.UserHeight, null, 0f, out _);
        if (MathF.Abs(wanted - avatar.HeightCompensation.Value) < ScaleStep)
            return;
        _scaleTime = 0f;
        avatar.HeightCompensation.Value = wanted;
    }

    /// <summary>Inside the VRIK's update: the avatar's own rest pose, on the floor under the headset.</summary>
    internal void ShowRestPose(IBoneWriter writer)
    {
        var rig = _worn.Rig;
        var head = HeadPose(rig.Avatar.InputInterface);
        var placement = Calibration.Place(
            CalibrationApplier.HeadNode(rig, rig.Rest.Bones[(int)Bone.Head]!.Value, 1f), head.Position.Y);
        WornAvatar.WriteRoot(writer, rig, Calibration.CaptureRoot(head).Compose(placement.Root));
        for (var i = 1; i < AvatarRig.BoneCount; i++)
        {
            if (rig.BoneSlot(i) == null)
                continue;
            var (position, rotation) = rig.RestLocal(i);
            writer.Position(i, position);
            writer.Rotation(i, rotation);
        }
    }

    private void Finish(InputInterface input, Pose head)
    {
        var root = Calibration.CaptureRoot(head);
        var capture = new UserCapture
        {
            HeadHeight = head.Position.Y,
            Head = head.RelativeTo(root),
            ArmSpan = ArmSpan.Measure(Local(HandPosition(input, BodyNode.LeftHand)), Local(HandPosition(input, BodyNode.RightHand)), head.Position.Y),
        };

        var trackers = TrackerMap.Assignable(input);
        var plan = Plan(input, States(trackers), head);
        Guard.Info("Trackers: " + string.Join(", ", trackers.Select((t, i) =>
            $"{t.UniqueID} {(t.IsTracking ? "" : "not tracking ")}{(TrackerMap.IsEnabled(t) ? "" : "switched off ")}at {Local(t.Position.ToNumerics()):F2} -> {plan.Parts[i]?.ToString() ?? "none"}")));
        if (plan.Problem is { } problem)
        {
            (_problemAtTrigger, _problemTime) = (problem, _time + ProblemSeconds);
            _gate.Restart();
            return;
        }
        for (var i = 0; i < trackers.Count; i++)
        {
            if (plan.Parts[i] is not { } part)
                continue;
            var pose = TrackerMap.DevicePose(trackers[i]);
            var node = Calibration.NodeAtCapture(part, Local(pose.Position), head.Position.Y);
            var offset = Calibration.TrackerOffset(pose, root, node);
            capture.Nodes[part] = node;
            capture.Mapping.Add(new TrackerMapping(trackers[i].UniqueID, part, offset.Position, offset.Rotation));
        }

        var armSpanMissing = _worn.ApplyCapture(capture, _undo);
        foreach (var tracker in trackers)
        {
            var mapping = capture.Mapping.Find(m => m.TrackerId == tracker.UniqueID);
            if (mapping == null && !tracker.IsMapped)
                continue;
            _undo.Add(TrackerMap.Restore(tracker));
            if (mapping == null)
                tracker.Unmap();
            else
                tracker.Map(mapping.Part.ToNode(), MappingTarget.VR, mapping.Position.ToEngine(), mapping.Rotation.ToEngine());
        }
        Storage.Capture = capture;
        _worn.MarkCalibratedByMod();
        _undo.Commit();
        End(CalibrationText.Done(capture.Nodes.Count, armSpanMissing), RadiantUI_Constants.Hero.GREEN);
        Guard.Info($"Calibrated {capture.Nodes.Count} trackers, head height {capture.HeadHeight:F2} m.");

        Vector3 Local(Vector3 p) => new Pose(p, Quaternion.Identity).RelativeTo(root).Position;
    }

    /// <param name="message">Shown for a few seconds. Without one, the panel closes at once.</param>
    private void Cancel(string? message = null)
    {
        _undo.Rollback(e => Guard.Fail("Undoing the calibration", e));
        _worn.CalibrationCancelled();
        End(message);
    }

    private void End(string? message, colorX? color = null)
    {
        Active = null;
        Guard.Run("Removing the tracker markers", _markers.Remove);
        if (message == null || !Guard.Run("Showing the result", () => _panel.ShowMessage(message, color)))
            CalibrationPanel.CloseOpen();
    }

    /// <summary>The avatar is being taken off, saved or copied: take everything back before that.</summary>
    internal static void CancelFor(WornAvatar worn)
    {
        if (Active?.IsFor(worn) == true)
            Active.Cancel();
    }
}
