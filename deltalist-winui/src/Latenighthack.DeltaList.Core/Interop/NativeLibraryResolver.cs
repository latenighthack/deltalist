using System.Reflection;
using System.Runtime.InteropServices;

namespace Latenighthack.DeltaList.Interop;

/// <summary>Maps the logical import name to the app's native library (override, else the AppContext switch).</summary>
internal static class NativeLibraryResolver
{
    internal const string ConfigKey = "Latenighthack.DeltaList.NativeLibrary";

    private static readonly object Gate = new();
    private static bool s_installed;
    private static string? s_override;
    private static nint s_loaded;

    internal static string? ConfiguredName => Choose(s_override, AppContext.GetData(ConfigKey) as string);

    internal static void SetOverride(string? name)
    {
        lock (Gate) s_override = string.IsNullOrWhiteSpace(name) ? null : name;
    }

    internal static string? Choose(string? explicitName, string? configured) =>
        !string.IsNullOrWhiteSpace(explicitName) ? explicitName :
        !string.IsNullOrWhiteSpace(configured) ? configured : null;

    internal static string Require(string? explicitName, string? configured) =>
        Choose(explicitName, configured) ?? throw new DllNotFoundException(
            $"The deltalist native library is not configured. Set the MSBuild property DeltaListNativeLibrary " +
            $"(surfaced as the '{ConfigKey}' runtime option) or pass nativeLibrary to DeltaListRuntime.Initialize.");

    internal static void Install(Assembly assembly)
    {
        lock (Gate)
        {
            if (s_installed) return;
            NativeLibrary.SetDllImportResolver(assembly, Resolve);
            s_installed = true;
        }
    }

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != Native.LibraryName) return 0;
        lock (Gate)
        {
            if (s_loaded != 0) return s_loaded;
            var name = Require(s_override, AppContext.GetData(ConfigKey) as string);
            if (NativeLibrary.TryLoad(name, assembly, searchPath, out var h))
                return s_loaded = h;
            if (!Path.IsPathRooted(name) &&
                NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, name), out h))
                return s_loaded = h;
            throw new DllNotFoundException($"Could not load the deltalist native library '{name}'.");
        }
    }
}
