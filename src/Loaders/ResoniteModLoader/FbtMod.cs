using HarmonyLib;
using BetterFbt.Mod;
using ResoniteModLoader;

namespace BetterFbt.Loaders;

public sealed class FbtMod : ResoniteMod, IModLoader
{
    private ModConfigurationDefinitionBuilder? _builder;

    public override string Name => Startup.Name;
    public override string Author => "resonite-better-fbt";
    public override string Version => typeof(FbtMod).Assembly.GetName().Version!.ToString(3);

    /// <summary>Called before <see cref="OnEngineInit"/>. The saved values are filled in right after.</summary>
    public override void DefineConfiguration(ModConfigurationDefinitionBuilder builder)
    {
        _builder = builder;
        Startup.AddSettings(this);
        _builder = null;
    }

    public override void OnEngineInit() => Startup.Start(this, new Harmony(Startup.Id));

    void IModLoader.Info(string text) => Msg(text);
    void IModLoader.Warn(string text) => Warn(text);
    void IModLoader.Error(string text) => Error(text);
    string IModLoader.ConfigFolder => Path.Combine(Directory.GetCurrentDirectory(), "rml_config");

    /// <summary>This loader has no sections and no sliders, so the description names the range.</summary>
    Setting<T> IModLoader.Add<T>(SettingInfo<T> info)
    {
        var key = info.Range is { } range
            ? new ModConfigurationKey<T>(info.Key, $"{info.Description} ({range.Min} to {range.Max})", () => info.Default,
                valueValidator: value => value is float number && number >= range.Min && number <= range.Max)
            : new ModConfigurationKey<T>(info.Key, info.Description, () => info.Default);
        _builder!.Key(key);
        return new(() => key.Value!, value => key.Value = value);
    }
}
