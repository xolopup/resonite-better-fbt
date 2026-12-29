global using BetterFbt.Geometry;
using HarmonyLib;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("BetterFbt.Mod.Tests")]

namespace BetterFbt.Mod;

/// <summary>What a mod loader has to provide. Nothing else in the mod knows which loader is running.</summary>
internal interface IModLoader
{
    void Info(string text);
    void Warn(string text);
    void Error(string text);

    /// <summary>Adds a setting to the loader's own settings.</summary>
    Setting<T> Add<T>(SettingInfo<T> info);

    /// <summary>The loader's config folder.</summary>
    string ConfigFolder { get; }
}

internal static class Startup
{
    internal const string Name = "Better FBT", Id = "resonite-better-fbt";

    /// <summary>Some loaders read the settings before the mod may start, so this is a step of its own.</summary>
    internal static void AddSettings(IModLoader loader) => ModSettings.Bind(loader);

    internal static void Start(IModLoader loader, Harmony harmony)
    {
        Guard.Loader = loader;
        Storage.Folder = loader.ConfigFolder;
        ModPatches.Apply(harmony);
    }
}

/// <summary>Every entry point from the game goes through here: a failure is logged once, and stock behaviour goes on.</summary>
internal static class Guard
{
    internal static IModLoader? Loader;
    private static readonly HashSet<string> Logged = new();

    internal static void Fail(string feature, Exception e)
    {
        lock (Logged)
            if (!Logged.Add(feature))
                return;
        Loader?.Error($"{feature} failed, using the stock behaviour. This is logged once.\n{e}");
    }

    internal static void Info(string text) => Loader?.Info(text);
    internal static void Warn(string text) => Loader?.Warn(text);

    internal static bool Run(string feature, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e)
        {
            Fail(feature, e);
            return false;
        }
    }
}
