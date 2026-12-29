using BepInEx;
using BepInEx.Configuration;
using BepInEx.NET.Common;
using BepInExResoniteShim;
using BetterFbt.Mod;

namespace BetterFbt.Loaders;

[ResonitePlugin(PluginMetadata.GUID, PluginMetadata.NAME, PluginMetadata.VERSION, PluginMetadata.AUTHORS, PluginMetadata.REPOSITORY_URL)]
[BepInDependency(BepInExResoniteShim.PluginMetadata.GUID, BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency("ResoniteModding.BepisModSettings", BepInDependency.DependencyFlags.HardDependency)]
public sealed class FbtMod : BasePlugin, IModLoader
{
    public override void Load()
    {
        Startup.AddSettings(this);
        Startup.Start(this, HarmonyInstance);
    }

    void IModLoader.Info(string text) => Log.LogInfo(text);
    void IModLoader.Warn(string text) => Log.LogWarning(text);
    void IModLoader.Error(string text) => Log.LogError(text);
    string IModLoader.ConfigFolder => Paths.ConfigPath;

    Setting<T> IModLoader.Add<T>(SettingInfo<T> info)
    {
        var entry = Config.Bind(info.Section, info.Key, info.Default, new ConfigDescription(info.Description,
            info.Range is { } range ? new AcceptableValueRange<float>(range.Min, range.Max) : null));
        return new(() => entry.Value, value => entry.Value = value);
    }
}
