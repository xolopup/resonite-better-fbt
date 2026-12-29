using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BetterFbt.Geometry;

/// <summary>Name for an avatar that stays the same between sessions and differs between avatars.</summary>
public static class AvatarKey
{
    /// <summary>
    /// Hashes every part with its length in front, so that parts cannot run into each other ("ab","c" and "a","bc").
    /// </summary>
    public static string Create(IEnumerable<string?> parts)
    {
        var text = new StringBuilder();
        foreach (var part in parts)
            text.Append(part == null ? "-" : part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    public static string Number(float value) => MathF.Round(value, 4).ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>Calls back once the trigger(s) are pressed, but only after they were let go first.</summary>
public sealed class TriggerGate(bool oneIsEnough, float countdownSeconds)
{
    private bool _armed;
    private readonly float _countdown = countdownSeconds;
    private float _left = countdownSeconds;

    /// <summary>The triggers that are held now do not count: they pressed something else.</summary>
    public void Disarm() => _armed = false;

    /// <summary>For another try: the triggers must be let go first, and the countdown starts again.</summary>
    public void Restart() => (_armed, _left) = (false, _countdown);

    /// <summary>Seconds left, or null without a countdown.</summary>
    public float? Remaining => _countdown > 0f ? MathF.Max(0f, _left) : null;

    public bool Update(bool left, bool right, float deltaTime)
    {
        if (_countdown > 0f)
        {
            _left -= deltaTime;
            if (_left <= 0f)
                return true;
        }
        if (!_armed)
        {
            _armed = !left && !right;
            return false;
        }
        return oneIsEnough ? left || right : left && right;
    }
}

/// <summary>
/// 0 to 1 for how much the full-body result counts. Short tracking gaps are bridged; longer ones fade to stock.
/// </summary>
public sealed class ActivityFade(float holdSeconds = 1f, float fadeSeconds = 0.25f)
{
    private float _missing;

    public float Weight { get; private set; }

    public float Update(bool tracked, float deltaTime)
    {
        _missing = tracked ? 0f : _missing + deltaTime;
        var target = tracked || (Weight > 0f && _missing <= holdSeconds) ? 1f : 0f;
        var step = deltaTime / fadeSeconds;
        Weight = target > Weight ? MathF.Min(target, Weight + step) : MathF.Max(target, Weight - step);
        return Weight;
    }

    public void Reset() => (Weight, _missing) = (0f, 0f);
}

/// <summary>Keeps a value changed for a while, and gives the original back.</summary>
public sealed class HeldValue<T>(Func<T> get, Action<T> set, T held) where T : IEquatable<T>
{
    private T? _original;

    public bool IsHeld { get; private set; }

    /// <summary>Call every frame. When somebody else changed the value meanwhile, that becomes the original.</summary>
    public void Hold()
    {
        var now = get();
        if (IsHeld && now.Equals(held))
            return;
        _original = now;
        IsHeld = true;
        if (!now.Equals(held))
            set(held);
    }

    public void Release()
    {
        if (!IsHeld)
            return;
        IsHeld = false;
        if (get().Equals(held) && !_original!.Equals(held))
            set(_original);
    }
}

/// <summary>Remembers how to take back a series of changes.</summary>
public sealed class UndoLog
{
    private readonly Stack<Action> _steps = new();

    public void Add(Action undo) => _steps.Push(undo);

    public void Commit() => _steps.Clear();

    /// <summary>Newest first. One failing step does not stop the others.</summary>
    public void Rollback(Action<Exception> onError)
    {
        while (_steps.TryPop(out var undo))
        {
            try { undo(); }
            catch (Exception e) { onError(e); }
        }
    }
}

/// <summary>Choices for one avatar. Null follows the general setting.</summary>
public sealed class AvatarOverride
{
    public ScaleMode? Scale { get; set; }
    public LockMode? Lock { get; set; }
}

public sealed class AvatarOverrides
{
    private Dictionary<string, AvatarOverride> _byKey = new();

    public AvatarOverride? Find(string key) => _byKey.GetValueOrDefault(key);

    public void Set(string key, AvatarOverride value)
    {
        if (value.Scale == null && value.Lock == null)
            _byKey.Remove(key);
        else
            _byKey[key] = value;
    }

    public string Save() => System.Text.Json.JsonSerializer.Serialize(_byKey);

    public static AvatarOverrides Load(string text)
    {
        var result = new AvatarOverrides();
        try
        {
            result._byKey = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, AvatarOverride>>(text) ?? new();
        }
        catch (System.Text.Json.JsonException) { }
        return result;
    }

    /// <summary>The next choice for a button that steps through them: general setting, then each value.</summary>
    public static T? Next<T>(T? current) where T : struct, Enum
    {
        var values = Enum.GetValues<T>();
        if (current is not { } value)
            return values[0];
        var i = Array.IndexOf(values, value) + 1;
        return i < values.Length ? values[i] : null;
    }
}
