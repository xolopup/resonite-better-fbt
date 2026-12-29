using FrooxEngine.FinalIK;

namespace BetterFbt.Mod;

/// <summary>Which stock fixes apply to the avatar that is being solved on this thread.</summary>
internal static class SolveContext
{
    [ThreadStatic] internal static bool Active;
    [ThreadStatic] internal static VRIKAvatar? Avatar;
    [ThreadStatic] internal static int SpineBends;

    internal static void Begin(VRIKAvatar? avatar, bool own)
    {
        Avatar = avatar;
        SpineBends = 0;
        Active = avatar != null && (own || ModSettings.Scope.Value == FixScope.Everyone);
    }

    internal static void End()
    {
        Active = false;
        Avatar = null;
    }
}
