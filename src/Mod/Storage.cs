namespace BetterFbt.Mod;

/// <summary>Files in the loader's config folder. Nothing here is synced or saved with an avatar.</summary>
internal static class Storage
{
    internal static string? Folder;

    private static UserCapture? _capture;
    private static AvatarOverrides? _overrides;
    private static bool _captureLoaded;

    internal static UserCapture? Capture
    {
        get
        {
            if (!_captureLoaded)
            {
                _captureLoaded = true;
                if (Read("resonite-better-fbt.capture.json") is { } text && (_capture = UserCapture.Load(text)) == null)
                    Guard.Warn("The saved calibration cannot be read. Calibrate again.");
            }
            return _capture;
        }
        set
        {
            _captureLoaded = true;
            _capture = value;
            if (value != null)
                Write("resonite-better-fbt.capture.json", value.Save());
        }
    }

    internal static AvatarOverrides Overrides =>
        _overrides ??= AvatarOverrides.Load(Read("resonite-better-fbt.avatars.json") ?? "{}");

    internal static void SaveOverrides() => Write("resonite-better-fbt.avatars.json", Overrides.Save());

    private static string? Read(string name)
    {
        try
        {
            return Folder != null && Path.Combine(Folder, name) is var path && File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e)
        {
            Guard.Fail($"Reading {name}", e);
            return null;
        }
    }

    private static void Write(string name, string text) => Guard.Run($"Writing {name}", () =>
    {
        if (Folder == null)
            return;
        // Written next to the old file first, so that a crash cannot leave half a file.
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    });
}
