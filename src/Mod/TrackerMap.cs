using Elements.Core;
using FrooxEngine;
using Renderite.Shared;

namespace BetterFbt.Mod;

internal static class TrackerMap
{
    /// <summary>Every tracker that is mapped to a body part we use, with its offset.</summary>
    internal static List<TrackerMapping> Read(InputInterface input)
    {
        var result = new List<TrackerMapping>();
        foreach (var tracker in input.GetDevices<MappableTrackedObject>())
            if (tracker.UniqueID != null && tracker.CorrespondingBodyNode.ToPart() is { } part)
                result.Add(new TrackerMapping(tracker.UniqueID, part, tracker.BodyNodePositionOffset.ToNumerics(),
                    tracker.BodyNodeRotationOffset.ToNumerics()));
        return result;
    }

    /// <summary>Trackers that a calibration may map: all but those that somebody mapped to a part we do not use.</summary>
    internal static List<MappableTrackedObject> Assignable(InputInterface input) =>
        input.GetDevices<MappableTrackedObject>(t => t.UniqueID != null && (!t.IsMapped || t.CorrespondingBodyNode.ToPart() != null));

    /// <summary>False when the user switched this tracker, or all of them, off in the settings.</summary>
    internal static bool IsEnabled(MappableTrackedObject tracker) =>
        Settings.GetActiveSetting<TrackerSettings>() is not { } settings
        || (settings.UseTrackers.Value && settings.GetTracker(tracker.UniqueID)?.UseTracker.Value != false);

    /// <summary>Puts the mapping back that the tracker has now.</summary>
    internal static Action Restore(MappableTrackedObject tracker)
    {
        if (!tracker.IsMapped)
            return tracker.Unmap;
        var (node, targets, position, rotation) = (tracker.CorrespondingBodyNode, tracker.MappingTargets,
            tracker.BodyNodePositionOffset, tracker.BodyNodeRotationOffset);
        return () => tracker.Map(node, targets, position, rotation);
    }

    internal static Pose DevicePose(FrooxEngine.ITrackedDevice device) =>
        new(device.Position.ToNumerics(), Quaternion.Normalize(device.Rotation.ToNumerics()));

    internal static Pose NodePose(FrooxEngine.ITrackedDevice device) => DevicePose(device).Compose(
        new Pose(device.BodyNodePositionOffset.ToNumerics(), Quaternion.Normalize(device.BodyNodeRotationOffset.ToNumerics())));
}
