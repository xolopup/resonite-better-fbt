namespace BetterFbt.Mod;

/// <summary>Section and key are also the names in the config files, so changing one resets that setting for everyone.</summary>
internal sealed record SettingInfo<T>(string Section, string Key, T Default, string Description, (float Min, float Max)? Range = null);

/// <summary>One setting. The loader keeps the value.</summary>
internal sealed class Setting<T>(Func<T> get, Action<T> set)
{
    internal T Value
    {
        get => get();
        set => set(value);
    }
}
