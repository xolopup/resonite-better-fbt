namespace BetterFbt.Mod;

/// <summary>The only place that knows which full-body solver is used.</summary>
public static class SolverFactory
{
    /// <summary>Null means there is no custom solver; the stock one is used, with this mod's fixes.</summary>
    public static IHumanoidSolver? Create() => new HumanoidSolver();
}
