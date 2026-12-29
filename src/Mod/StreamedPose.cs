using Elements.Core;
using FrooxEngine;
using FrooxEngine.FinalIK;
using HarmonyLib;

namespace BetterFbt.Mod;

internal interface IBoneWriter
{
    void Position(int index, float3 local);
    void Rotation(int index, floatQ local);
}

/// <summary>Writes the bones as the stock IK does. Only valid inside the VRIK's own update.</summary>
internal sealed class DirectWriter(AvatarRig rig) : IBoneWriter
{
    public void Position(int index, float3 local) => rig.BoneSlot(index)!.LocalPosition = local;
    public void Rotation(int index, floatQ local) => rig.BoneSlot(index)!.LocalRotation = local;
}

/// <summary>
/// Shows the solved pose to everyone: value streams of the wearer drive the bones instead of the stock IK.
///
/// The stock IK's own drives are never cleared, they only lose the link while ours are newer. So the avatar can be
/// saved or copied at any moment by anybody, and the result has a complete stock IK. Our objects are below the user
/// root, not in the avatar, and are not persistent: they are never saved, and go away with the user.
///
/// Somebody who joins gets the whole world at once, and there the last drive of a bone wins, in the order of the user
/// who created it. So the stock drives can win, on an avatar that another user created. After every join we therefore
/// make new drives, which are newer for everyone.
/// </summary>
internal sealed class StreamedPose : IBoneWriter
{
    private static readonly AccessTools.FieldRef<VRIK, SyncList<VRIK.BoneDrive>> StockDrives =
        AccessTools.FieldRefAccess<VRIK, SyncList<VRIK.BoneDrive>>("_drives");

    private const int StartLimit = 60, CleanupDelay = 30, JoinDelay = 30;

    private readonly AvatarRig _rig;
    private readonly VRIK _ik;
    private readonly User _user;
    private readonly World _world;
    private readonly Slot _holder;
    private readonly ValueDriver<float3>?[] _positions = new ValueDriver<float3>?[AvatarRig.BoneCount];
    private readonly ValueDriver<floatQ>?[] _rotations = new ValueDriver<floatQ>?[AvatarRig.BoneCount];
    private readonly ValueStream<float3>?[] _positionStreams = new ValueStream<float3>?[AvatarRig.BoneCount];
    private readonly ValueStream<floatQ>?[] _rotationStreams = new ValueStream<floatQ>?[AvatarRig.BoneCount];
    private readonly List<Component> _retired = new();
    private bool _released, _ready;
    private int _waited, _takeOverIn;

    /// <summary>Bones whose position the stock IK writes on every client.</summary>
    private static bool StockWritesPosition(int index) => index is 0 or 1 or (>= 6 and <= 13);

    private StreamedPose(AvatarRig rig)
    {
        _rig = rig;
        _ik = rig.Ik;
        _user = rig.Avatar.LocalUser;
        _world = rig.Avatar.World;
        _holder = rig.Space.AddSlot("Full body pose", persistent: false);
        _world.UserJoined += UserJoined;
    }

    /// <summary>Null when the avatar is not in a state in which taking over is safe.</summary>
    internal static StreamedPose? Start(AvatarRig rig)
    {
        if (!IsStockLinked(rig.Ik))
            return null;
        var pose = new StreamedPose(rig);
        try
        {
            // Everything happens in one update, so that others get the new drives complete or not at all.
            for (var i = 0; i < AvatarRig.BoneCount; i++)
            {
                if (rig.BoneSlot(i) is not { } bone)
                    continue;
                pose._rotationStreams[i] = pose.AddStream($"fbt.R{i}", bone.LocalRotation);
                pose._rotations[i] = pose.Drive(bone.Rotation_Field, pose._rotationStreams[i]!);
                if (!StockWritesPosition(i))
                    continue;
                if (i < 2)
                {
                    pose._positionStreams[i] = pose.AddStream($"fbt.P{i}", bone.LocalPosition);
                    pose._positions[i] = pose.Drive(bone.Position_Field, pose._positionStreams[i]!);
                }
                else
                {
                    var constant = pose._holder.AttachComponent<ValueField<float3>>();
                    constant.Value.Value = rig.RestLocal(i).Position;
                    pose._positions[i] = pose.Drive(bone.Position_Field, constant.Value);
                }
            }
            return pose;
        }
        catch
        {
            pose.Release();
            throw;
        }
    }

    /// <summary>
    /// Not right away: when we are the host, the new user's copy of the world is only made at the end of this update,
    /// and what we make now would still be part of it.
    /// </summary>
    private void UserJoined(User user) => _takeOverIn = JoinDelay;

    /// <summary>New drives from the same streams, so nobody sees a jump. The old ones lose their links to them.</summary>
    private void TakeOver()
    {
        (_ready, _waited) = (false, 0); // nobody may write until the new links are granted
        for (var i = 0; i < AvatarRig.BoneCount; i++)
        {
            if (_positions[i] is { } position)
                _positions[i] = Replace(position);
            if (_rotations[i] is { } rotation)
                _rotations[i] = Replace(rotation);
        }
        // The old ones must exist until the new links have arrived everywhere.
        var old = _retired.ToArray();
        _world.RunInUpdates(CleanupDelay, () => Guard.Run("Streamed pose: cleanup", () =>
        {
            foreach (var driver in old)
            {
                if (!driver.IsRemoved)
                    driver.Destroy();
                _retired.Remove(driver);
            }
        }));

        ValueDriver<T> Replace<T>(ValueDriver<T> driver)
        {
            if (driver.DriveTarget.RawTarget is not { IsRemoved: false } field || driver.ValueSource.Target is not { } source)
                return driver; // Check finds out
            var replacement = Drive(field, source);
            _retired.Add(driver);
            return replacement;
        }
    }

    internal static bool IsStockLinked(VRIK ik)
    {
        foreach (var drive in StockDrives(ik))
            if (!drive.Position.IsLinkValid || !drive.Rotation.IsLinkValid)
                return false;
        return true;
    }

    private ValueStream<T> AddStream<T>(string name, T start)
    {
        var stream = _user.AddStream<ValueStream<T>>();
        stream.Name = name;
        stream.SetUpdatePeriod(2, 0); // like the body nodes, so that hands and bones arrive together
        stream.SetInterpolation();
        stream.DefaultValue.Value = start;
        stream.Value = start;
        return stream;
    }

    private ValueDriver<T> Drive<T>(IField<T> field, IValue<T> source)
    {
        var driver = _holder.AttachComponent<ValueDriver<T>>();
        driver.ValueSource.Target = source;
        // By id and not by Target: Target refuses a driven field, and ForceLink would empty the stock drive, which
        // would then be saved empty.
        driver.DriveTarget.Value = field.ReferenceID;
        return driver;
    }

    /// <summary>False while the links are not granted yet.</summary>
    internal bool IsReady => _ready;

    /// <summary>Call once per frame. False means that a link is gone and this has to be released.</summary>
    internal bool Check()
    {
        if (_released || _holder.IsRemoved || _ik.IsRemoved)
            return false;
        if (_takeOverIn > 0 && --_takeOverIn == 0)
            TakeOver();
        var valid = true;
        for (var i = 0; i < AvatarRig.BoneCount; i++)
            valid &= _rotations[i] is not { DriveTarget.IsLinkValid: false }
                     && _positions[i] is not { DriveTarget.IsLinkValid: false };
        if (valid)
            return _ready = true;
        return !_ready && ++_waited < StartLimit;
    }

    public void Position(int index, float3 local)
    {
        if (_positions[index] is not { } driver)
        {
            _rig.BoneSlot(index)!.LocalPosition = local; // still belongs to the stock IK, in whose update we are
            return;
        }
        if (_positionStreams[index] is not { } stream)
            local = _rig.RestLocal(index).Position; // the same constant that everybody else sees
        else
            stream.Value = local;
        Write(driver, local);
    }

    public void Rotation(int index, floatQ local)
    {
        _rotationStreams[index]!.Value = local;
        Write(_rotations[index]!, local);
    }

    private static void Write<T>(ValueDriver<T> driver, T value)
    {
        // The driver itself runs later in the frame; the hands and tools need the pose now.
        var updates = driver.World.UpdateManager;
        updates.NestCurrentlyUpdating(driver);
        try { driver.DriveTarget.Target.Value = value; }
        finally { updates.PopCurrentlyUpdating(driver); }
    }

    /// <summary>
    /// Gives the bones back to the stock IK, at once and in one update (the host only accepts the new link together
    /// with the release of the old one). Can be called at any time and more than once.
    /// </summary>
    internal void Release()
    {
        if (_released)
            return;
        _released = true;
        _world.UserJoined -= UserJoined;
        foreach (var driver in _positions.Concat(_retired.OfType<ValueDriver<float3>>()))
            Guard.Run("Streamed pose: release", () => { if (driver is { IsRemoved: false }) driver.DriveTarget.Target = null!; });
        foreach (var driver in _rotations.Concat(_retired.OfType<ValueDriver<floatQ>>()))
            Guard.Run("Streamed pose: release", () => { if (driver is { IsRemoved: false }) driver.DriveTarget.Target = null!; });
        RestoreStockDrives(_ik);

        // The drivers must exist until the release has arrived everywhere.
        if (_holder.World is { IsDisposed: false } world)
            world.RunInUpdates(CleanupDelay, () => Guard.Run("Streamed pose: cleanup", () =>
            {
                if (!_holder.IsRemoved)
                    _holder.Destroy();
                foreach (var stream in _positionStreams.Cast<FrooxEngine.Stream?>().Concat(_rotationStreams))
                    if (stream is { IsRemoved: false })
                        _user.RemoveStream(stream);
            }));
    }

    /// <summary>Links every stock drive that still names its bone but has lost the link.</summary>
    internal static void RestoreStockDrives(VRIK ik)
    {
        if (ik.IsRemoved)
            return;
        foreach (var drive in StockDrives(ik))
        {
            Relink(drive.Position);
            Relink(drive.Rotation);
        }

        static void Relink<T>(FieldDrive<T> drive)
        {
            var id = drive.Value;
            if (id == RefID.Null || drive.RawTarget is not { IsRemoved: false } field || ReferenceEquals(field.DirectLink, drive))
                return;
            try { drive.Value = RefID.Null; }
            finally { drive.Value = id; }
        }
    }
}
