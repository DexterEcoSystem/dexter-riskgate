using System.Reflection;

namespace DexterRiskGate.Desktop;

internal static class BuildInfo
{
    private static readonly Assembly AppAssembly = typeof(BuildInfo).Assembly;

    internal static string Version { get; } =
        AppAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+', 2)[0]
        ?? AppAssembly.GetName().Version?.ToString(3)
        ?? "unknown";

    internal static string WithVersion(string title) => $"{title} | build {Version}";
}
