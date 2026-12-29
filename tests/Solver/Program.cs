using System.Diagnostics;
using BetterFbt.Tests;

// Runs every test in parallel, then the ones that measure this process alone. Exit code 1 when any fails.
// Arguments: optional words; only tests whose name contains one of them run.
var clock = Stopwatch.StartNew();
bool Wanted(Test t) => args.Length == 0 || args.Any(a => t.Name.Contains(a, StringComparison.OrdinalIgnoreCase));
var parallel = Tests.Parallel().Where(Wanted).ToArray();
var alone = Tests.Alone().Where(Wanted).ToArray();
Parallel.ForEach(parallel, t => t.Run());
foreach (var t in alone) t.Run();
foreach (var t in parallel.Concat(alone))
{
    Console.WriteLine($"{(t.Failures.Count == 0 ? "ok  " : "FAIL")} {t.Name}{(t.Note.Length > 0 ? ": " + t.Note : "")}");
    foreach (var f in t.Failures.Take(12)) Console.WriteLine("       " + f);
    if (t.Failures.Count > 12) Console.WriteLine($"       ... {t.Failures.Count} failures");
}
int failed = parallel.Concat(alone).Count(t => t.Failures.Count > 0);
Console.WriteLine($"{parallel.Length + alone.Length} tests, {failed} failed, {clock.Elapsed.TotalSeconds:0.0} s");
return failed == 0 && parallel.Length + alone.Length > 0 ? 0 : 1;

sealed class Test(string name, Action<Test> body)
{
    public string Name => name;
    public string Note = "";
    public readonly List<string> Failures = [];

    public void Check(bool ok, string message) { if (!ok) Failures.Add(message); }

    /// <summary>Fails also when the value is NaN.</summary>
    public void Below(float value, float limit, string what) { if (!(value <= limit)) Failures.Add($"{what}: {value:0.#####} > {limit:0.#####}"); }

    public void Run()
    {
        try { body(this); }
        catch (Exception e) { Failures.Add(e.ToString()); }
    }
}

/// <summary>Largest value seen and where.</summary>
struct Worst
{
    public float Value;
    string? _where;
    public readonly string Where => _where ?? "-";
    public void Add(float v, string where) { if (!(v <= Value)) (Value, _where) = (v, where); }
    public override readonly string ToString() => $"{Value:0.####} ({Where})";
}
