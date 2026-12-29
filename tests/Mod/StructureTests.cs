namespace BetterFbt.Mod.Tests;

/// <summary>The rules that keep the code in separate parts. TECHNICAL.md describes them.</summary>
public static class StructureTests
{
    private static string[] References(Type type) => type.Assembly.GetReferencedAssemblies().Select(a => a.Name!)
        .Where(name => !name.StartsWith("System") && name != "netstandard").Order().ToArray();

    /// <summary>The maths knows nothing of the game or the mod loader, and solver and calibration do not know each other.</summary>
    public static void TheMathsDoesNotKnowTheGame()
    {
        Check.That(References(typeof(IHumanoidSolver)).Length == 0, "Contract: " + string.Join(", ", References(typeof(IHumanoidSolver))));
        foreach (var type in new[] { typeof(HumanoidSolver), typeof(TrackerClassifier) })
            Check.That(References(type) is ["BetterFbt.Contract"], $"{type.Name}: " + string.Join(", ", References(type)));
        Check.That(References(typeof(ModPatches)).Contains("FrooxEngine"), "Only the mod itself uses the game");
    }

    /// <summary>Only src/Loaders knows the mod loaders. Harmony is not one of them: all three bring it.</summary>
    public static void TheModDoesNotKnowTheLoader() =>
        Check.That(!References(typeof(ModPatches)).Any(name => name.Contains("BepInEx") || name.Contains("ModLoader") || name.Contains("MonkeyLoader")),
            string.Join(", ", References(typeof(ModPatches))));
}
