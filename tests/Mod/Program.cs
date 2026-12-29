global using BetterFbt.Geometry;
global using Vector3 = System.Numerics.Vector3;
global using Quaternion = System.Numerics.Quaternion;
using System.Reflection;
using System.Runtime.Loader;

namespace BetterFbt.Mod.Tests;

/// <summary>
/// Runs every public static method of the test classes. Some need the installed game, but never start it.
/// --without-game leaves those out. The LoaderPath variable picks another mod loader's Harmony.
/// </summary>
internal static class Program
{
    private static readonly Type[] Anywhere = { typeof(GeometryTests), typeof(ClassifierTests), typeof(TrackerPlanTests), typeof(CalibrationViewTests), typeof(HelperTests), typeof(StructureTests) };

    private static Type[] WithGame() => new[] { typeof(PipelineTests), typeof(EngineTests), typeof(StockComparison) };

    private static int Main(string[] args)
    {
        var withoutGame = args.Contains("--without-game");
        var filter = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "";
        // Both folders are only read.
        string Folder(string key) => Environment.GetEnvironmentVariable(key) ?? Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;
        var folders = new[] { Folder("LoaderPath"), Folder("GamePath") };
        if (!withoutGame)
        {
            if (!File.Exists(Path.Combine(folders[1], "FrooxEngine.dll")))
            {
                Console.WriteLine("Resonite was not found. Set the ResonitePath variable, or add --without-game.");
                return 1;
            }
            AssemblyLoadContext.Default.Resolving += (context, name) => folders
                .Select(folder => Path.Combine(folder, name.Name + ".dll")).Where(File.Exists)
                .Select(context.LoadFromAssemblyPath).FirstOrDefault();
        }

        int failed = 0, passed = 0;
        foreach (var type in withoutGame ? Anywhere : Anywhere.Concat(WithGame()))
        foreach (var test in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (!$"{type.Name}.{test.Name}".Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                test.Invoke(null, null);
                passed++;
                Console.WriteLine($"ok    {type.Name}.{test.Name}");
            }
            catch (TargetInvocationException e)
            {
                failed++;
                Console.WriteLine($"FAIL  {type.Name}.{test.Name}\n      {e.InnerException}");
            }
        }
        Console.WriteLine($"{passed} passed, {failed} failed" + (withoutGame ? "; the tests that need the game were left out" : ""));
        return failed == 0 && passed > 0 ? 0 : 1;
    }
}

internal static class Check
{
    public static void That(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    public static void Near(float expected, float actual, float tolerance, string what) =>
        That(MathF.Abs(expected - actual) <= tolerance, $"{what}: expected {expected}, got {actual}");

    public static void Near(Vector3 expected, Vector3 actual, float tolerance, string what) =>
        That(Vector3.Distance(expected, actual) <= tolerance, $"{what}: expected {expected}, got {actual}");

    /// <summary>Compares rotated axes: an angle from a quaternion's w is too coarse near zero.</summary>
    public static void Near(Quaternion expected, Quaternion actual, float tolerance, string what)
    {
        Near(Vector3.Transform(Vector3.UnitX, expected), Vector3.Transform(Vector3.UnitX, actual), tolerance, what + " (x axis)");
        Near(Vector3.Transform(Vector3.UnitY, expected), Vector3.Transform(Vector3.UnitY, actual), tolerance, what + " (y axis)");
    }

    public static void Near(Pose expected, Pose actual, float tolerance, string what)
    {
        Near(expected.Position, actual.Position, tolerance, what + " position");
        Near(expected.Rotation, actual.Rotation, tolerance, what + " rotation");
    }
}

internal static class Make
{
    public static Quaternion Rotation(Random r) => Quaternion.Normalize(new Quaternion(
        r.NextSingle() - 0.5f, r.NextSingle() - 0.5f, r.NextSingle() - 0.5f, r.NextSingle() - 0.4f));

    public static Vector3 Vector(Random r, float size) =>
        new Vector3(r.NextSingle() - 0.5f, r.NextSingle() - 0.5f, r.NextSingle() - 0.5f) * 2f * size;

    public static Quaternion Yaw(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f);

    /// <summary>T-pose. Bone rotations are arbitrary, as in real rigs.</summary>
    public static RestSkeleton Skeleton(float height, float legs, float arms, Random r)
    {
        var rest = new RestSkeleton();
        var hips = height * legs;
        void Set(Bone bone, float x, float y, float z = 0f) =>
            rest.Bones[(int)bone] = new Pose(new Vector3(x, y, z), Rotation(r));
        Set(Bone.Hips, 0f, hips, 0.01f);
        Set(Bone.Spine, 0f, hips + (height - hips) * 0.2f, 0.02f);
        Set(Bone.Chest, 0f, hips + (height - hips) * 0.4f);
        Set(Bone.Neck, 0f, hips + (height - hips) * 0.8f, -0.02f);
        Set(Bone.Head, 0f, height * 0.94f);
        foreach (var (sign, offset) in new[] { (-1f, 0), (1f, Bone.RightShoulder - Bone.LeftShoulder) })
        {
            var shoulder = hips + (height - hips) * 0.7f;
            Set(Bone.LeftShoulder + offset, sign * 0.03f * height, shoulder);
            Set(Bone.LeftUpperArm + offset, sign * 0.1f * height, shoulder);
            Set(Bone.LeftLowerArm + offset, sign * (0.1f + arms * 0.5f) * height, shoulder);
            Set(Bone.LeftHand + offset, sign * (0.1f + arms) * height, shoulder);
        }
        foreach (var (sign, offset) in new[] { (-1f, 0), (1f, Bone.RightUpperLeg - Bone.LeftUpperLeg) })
        {
            Set(Bone.LeftUpperLeg + offset, sign * 0.06f * height, hips * 0.95f);
            Set(Bone.LeftLowerLeg + offset, sign * 0.06f * height, hips * 0.5f, 0.02f);
            Set(Bone.LeftFoot + offset, sign * 0.06f * height, hips * 0.1f);
            Set(Bone.LeftToes + offset, sign * 0.06f * height, hips * 0.03f, 0.08f * height);
        }
        return rest;
    }
}
