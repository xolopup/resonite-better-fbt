using System.Collections;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;

namespace BetterFbt.Loaders.Tests;

/// <summary>
/// Takes a finished package from build/ and lets the real mod loader load it, with the game's DLLs but without starting
/// the game. One loader per run, because each brings its own Harmony:
/// dotnet run --project tests/Loaders -- BepisLoader|ResoniteModLoader|MonkeyLoader (the loader's folder)
/// The loader's folder is BepInEx/, the folder with ResoniteModLoader.dll and 0Harmony.dll, or MonkeyLoader/.
/// </summary>
internal static class Program
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static string _work = "", _package = "";

    private static int Main(string[] args)
    {
        if (args.Length != 2 || !Directory.Exists(args[1]))
        {
            Console.WriteLine("Usage: BepisLoader|ResoniteModLoader|MonkeyLoader <the loader's folder>");
            return 1;
        }
        string Meta(string key) => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;
        var folder = Path.GetFullPath(args[1]);
        _package = Directory.GetFiles(Meta("Build"), args[0] switch { "BepisLoader" => "*.zip", "ResoniteModLoader" => "*.dll", _ => "*.nupkg" }).Single();

        // Loaders write their config and logs into the current folder.
        _work = Directory.CreateTempSubdirectory("better-fbt-loader-").FullName;
        Directory.SetCurrentDirectory(_work);
        var dlls = Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories)
            .Where(path => Path.GetFileNameWithoutExtension(path) != "BetterFBT")
            .Concat(Directory.GetFiles(Meta("GamePath"), "*.dll")).ToLookup(Path.GetFileNameWithoutExtension);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
            dlls[name.Name].FirstOrDefault() is { } path ? context.LoadFromAssemblyPath(path) : null;

        try
        {
            var (mod, save) = args[0] switch
            {
                "BepisLoader" => BepisLoader(folder),
                "ResoniteModLoader" => ResoniteModLoader(),
                _ => MonkeyLoader(folder),
            };
            CheckMod(mod, save);
            Console.WriteLine($"ok    {Path.GetFileName(_package)}");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine($"FAIL  {Path.GetFileName(_package)}\n      {e}");
            return 1;
        }
    }

    private static (Assembly Mod, Action Save) BepisLoader(string folder)
    {
        ZipFile.ExtractToDirectory(_package, _work);
        That(File.ReadAllText("manifest.json").Contains("\"name\"") && File.Exists("icon.png") && File.Exists("README.md"), "Files that Thunderstore needs");
        var dll = Path.Combine(_work, "plugins", "BetterFBT", "BetterFBT.dll");
        Find("BepInEx.Core", "BepInEx.Paths").Call("SetExecutablePath", Path.Combine(_work, "Resonite.exe"), _work, null, false, null);

        // What the loader reads before it loads the DLL.
        var typeLoader = Find("BepInEx.Core", "BepInEx.Bootstrap.TypeLoader");
        var search = (HashSet<string>)typeLoader.Get("SearchDirectories")!;
        search.UnionWith(Directory.GetDirectories(folder, "*", SearchOption.AllDirectories));
        var cecil = Find("Mono.Cecil", "Mono.Cecil.AssemblyDefinition").Call("ReadAssembly", dll, typeLoader.Get("ReaderParameters"))!;
        var type = ((IEnumerable)cecil.Get("MainModule")!.Get("Types")!).Cast<object>().Single(t => (string)t.Get("Name")! == "FbtMod");
        var loader = Find("BepInEx.Core", "BepInEx.Bootstrap.BaseChainloader`1").MakeGenericType(Find("BepInEx.NET.Common", "BepInEx.NET.Common.BasePlugin"));
        var info = loader.Call("ToPluginInfo", type, dll) ?? throw new Exception("The loader does not see a mod in the DLL");
        That((string)info.Get("Metadata")!.Get("GUID")! == "resonite-better-fbt", "The GUID, which is also the name of the config file");
        foreach (var dependency in (IEnumerable)info.Get("Dependencies")!)
            Console.WriteLine($"      needs {dependency.Get("DependencyGUID")}");

        var mod = Assembly.LoadFrom(dll);
        Activator.CreateInstance(mod.GetType("BetterFbt.Loaders.FbtMod")!)!.Call("Load");
        return (mod, () => { });
    }

    private static (Assembly Mod, Action Save) ResoniteModLoader()
    {
        Directory.CreateDirectory("rml_config");
        Directory.CreateDirectory("rml_mods");
        File.Copy(_package, Path.Combine("rml_mods", Path.GetFileName(_package)));
        var file = ((IEnumerable)Find("ResoniteModLoader", "ResoniteModLoader.AssemblyLoader").Call("LoadAssembliesFromDir", "rml_mods")!).Cast<object>().Single();
        var loader = Find("ResoniteModLoader", "ResoniteModLoader.ModLoader");
        var mod = loader.Call("InitializeMod", file) ?? throw new Exception("The loader refused the mod");
        loader.Call("RegisterMod", mod);
        mod.Call("OnEngineInit");
        return (mod.GetType().Assembly, () => mod.Get("ModConfiguration")!.Call("SaveInternal", false));
    }

    private static (Assembly Mod, Action Save) MonkeyLoader(string folder)
    {
        var type = Find("MonkeyLoader", "MonkeyLoader.MonkeyLoader");
        var loader = Activator.CreateInstance(type, Enum.Parse(Find("MonkeyLoader", "MonkeyLoader.Logging.LoggingLevel"), "Info"), "MonkeyLoader/MonkeyLoader.json")!;
        loader.Call("EnsureAllLocationsExist");
        AssemblyLoadContext.Default.Resolving += (_, name) => (Assembly?)loader.Call("ResolveAssemblyFromPoolsAndMods", name);

        // The game pack is only loaded, not run: it would change the game's start.
        var pack = loader.Call("LoadMod", Path.Combine(folder, "GamePacks", "MonkeyLoader.GamePacks.Resonite.nupkg"), true)!;
        LoadMonkeys(pack);
        var mod = loader.Call("LoadMod", _package, false)!;
        LoadMonkeys(mod);
        That((bool)mod.Get("AllDependenciesLoaded")!, "Dependencies");
        var monkey = ((IEnumerable)mod.Get("Monkeys")!).Cast<object>().Single();
        That((bool)monkey.Call("Run")!, "OnLoaded");
        That((bool)Find("MonkeyLoader.Resonite.Integration", "MonkeyLoader.Resonite.IResoniteMonkeyInternal").GetMethod("EngineInit")!.Invoke(monkey, null)!, "OnEngineInit");
        return (monkey.GetType().Assembly, () => mod.Get("Config")!.Call("Save"));

        void LoadMonkeys(object which)
        {
            var list = Array.CreateInstance(Find("MonkeyLoader", "MonkeyLoader.Meta.Mod"), 1);
            list.SetValue(which, 0);
            loader.Call("LoadMonkeys", list);
            That(!(bool)which.Get("LoadFailed")!, $"Loading {which}");
        }
    }

    private static void CheckMod(Assembly mod, Action save)
    {
        var patched = ((IEnumerable)Find("0Harmony", "HarmonyLib.Harmony").Call("GetAllPatchedMethods")!).Cast<MethodBase>()
            .Count(method => ((IEnumerable<string>)Find("0Harmony", "HarmonyLib.Harmony").Call("GetPatchInfo", method)!.Get("Owners")!).Any(owner => owner.Contains("resonite-better-fbt")));
        var expected = ((Array)mod.GetType("BetterFbt.Mod.ModPatches")!.Get("All")!).Length;
        That(patched == expected, $"{patched} of {expected} methods patched");

        var settings = mod.GetType("BetterFbt.Mod.ModSettings")!.GetFields(Any).Where(f => f.FieldType.Name.StartsWith("Setting")).ToArray();
        foreach (var field in settings)
            That(field.GetValue(null) is { } setting && setting.Get("Value") != null, $"Setting {field.Name}");
        var countdown = settings.Single(f => f.Name == "Countdown").GetValue(null)!;
        var mode = settings.Single(f => f.Name == "Lock").GetValue(null)!;
        That((float)countdown.Get("Value")! == 0f && mode.Get("Value")!.ToString() == "Head", "Default values");
        var property = countdown.GetType().GetProperty("Value", Any)!;
        property.SetValue(countdown, 17f);
        That((float)countdown.Get("Value")! == 17f, "A changed setting");
        save();
        var file = Directory.GetFiles(_work, "*", SearchOption.AllDirectories)
            .FirstOrDefault(path => Path.GetExtension(path) is ".cfg" or ".json" && File.ReadAllText(path) is var text && text.Contains("Countdown") && text.Contains("17"));
        That(file != null, "The changed setting is saved");

        var folder = (string)mod.GetType("BetterFbt.Mod.Storage")!.Get("Folder")!;
        That(Directory.Exists(folder) && folder.StartsWith(_work), $"The folder for the calibration: {folder}");
        Console.WriteLine($"      {patched} methods patched, {settings.Length} settings, saved in {Path.GetRelativePath(_work, file!)}");
    }

    private static void That(bool condition, string what)
    {
        if (!condition)
            throw new Exception(what);
    }

    private static Type Find(string assembly, string type) => (AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(a => a.GetName().Name == assembly) ?? Assembly.Load(assembly)).GetType(type, throwOnError: true)!;

    private static IEnumerable<Type> Bases(Type type) => type.BaseType is { } parent ? Bases(parent).Prepend(type) : [type];

    /// <summary>A property or field of an object, or a static one of a type.</summary>
    private static object? Get(this object target, string name)
    {
        foreach (var type in Bases(target as Type ?? target.GetType()))
        {
            if (type.GetProperty(name, Any | BindingFlags.DeclaredOnly) is { } property)
                return property.GetValue(target is Type ? null : target);
            if (type.GetField(name, Any | BindingFlags.DeclaredOnly) is { } field)
                return field.GetValue(target is Type ? null : target);
        }
        throw new MissingMemberException(target.ToString(), name);
    }

    private static object? Call(this object target, string name, params object?[] args)
    {
        var method = Bases(target as Type ?? target.GetType()).SelectMany(t => t.GetMethods(Any | BindingFlags.DeclaredOnly))
            .First(m => m.Name == name && !m.IsGenericMethodDefinition && m.GetParameters() is var p && p.Length == args.Length
                && p.Zip(args).All(x => x.Second == null || x.First.ParameterType.IsInstanceOfType(x.Second)));
        return method.Invoke(target is Type ? null : target, args);
    }
}
