namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Resolves application-owned paths without using the current repository as storage.</summary>
public static class AppPaths
{
    /// <summary>Gets the per-user GitCore Desktop data directory.</summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    /// <summary>Gets the cache database path.</summary>
    public static string DatabasePath => Path.Combine(DataDirectory, "gitcore.db");

    /// <summary>Gets the dedicated SSH directory.</summary>
    public static string SshDirectory => Path.Combine(DataDirectory, "ssh");

    private static string ResolveDataDirectory()
    {
        var overridePath = Environment.GetEnvironmentVariable("GITCORE_DATA_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return Path.GetFullPath(overridePath);
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CoreUtils", "GitCore Desktop");
    }
}
