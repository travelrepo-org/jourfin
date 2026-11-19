using System.Reflection;

namespace Jourfin.Application;

/// <summary>The application's name and version, from <c>Directory.Build.props</c>.</summary>
public static class AppInfo
{
    private static readonly string Informational =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>The product name.</summary>
    public const string Name = "Jourfin";

    /// <summary>The version, such as <c>0.1.0</c>.</summary>
    public static string Version { get; } = Informational.Split('+')[0];

    /// <summary>The short commit the build was made from, when known.</summary>
    public static string? Commit { get; } = Informational.Split('+') is [_, var sha, ..] ? sha[..Math.Min(7, sha.Length)] : null;

    /// <summary>The release's code name, such as <c>Golden Grouper</c>.</summary>
    public static string CodeName { get; } = CodeNames.For(Version);

    /// <summary>The name and version as files record it, such as <c>Jourfin 0.1.0</c>.</summary>
    public static string NameAndVersion => $"{Name} {Version}";
}
