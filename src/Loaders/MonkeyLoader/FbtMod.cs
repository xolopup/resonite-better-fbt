using MonkeyLoader.Configuration;
using MonkeyLoader.Resonite;
using BetterFbt.Mod;

namespace BetterFbt.Loaders;

public sealed class FbtMod : ResoniteMonkey<FbtMod>, IModLoader
{
    private readonly Dictionary<string, Section> _sections = [];

    public override string Name => Startup.Name;

    protected override bool OnLoaded()
    {
        Startup.AddSettings(this);
        // The keys must all be there before a section is loaded.
        foreach (var section in _sections.Values)
            Config.LoadSection(section);
        return true;
    }

    protected override bool OnEngineInit()
    {
        Startup.Start(this, Harmony);
        return true;
    }

    void IModLoader.Info(string text) => Logger.Info(() => text);
    void IModLoader.Warn(string text) => Logger.Warn(() => text);
    void IModLoader.Error(string text) => Logger.Error(() => text);
    string IModLoader.ConfigFolder => Path.GetFullPath(Mod.Loader.Locations.Configs);

    Setting<T> IModLoader.Add<T>(SettingInfo<T> info)
    {
        var key = new DefiningConfigKey<T>(info.Key, info.Description, () => info.Default);
        if (info.Range is { } range && key is DefiningConfigKey<float> number)
            number.Components.Add(new ConfigKeyRange<float>(range.Min, range.Max));
        if (!_sections.TryGetValue(info.Section, out var section))
            _sections.Add(info.Section, section = new Section(info.Section));
        section.Settings.Add(key);
        return new(() => key.GetValue()!, value => key.SetValue(value));
    }

    private sealed class Section(string id) : ConfigSection
    {
        internal readonly List<IDefiningConfigKey> Settings = [];

        public override string Id => id;
        public override Version Version { get; } = new(1, 0, 0);
        protected override IEnumerable<IDefiningConfigKey> GetConfigKeys() => Settings;
    }
}
