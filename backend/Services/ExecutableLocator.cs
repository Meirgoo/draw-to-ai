namespace DrawToAi.Backend.Services;

internal static class ExecutableLocator
{
    public static string? FindExecutable(string name)
    {
        var candidates = new List<string>();

        if (OperatingSystem.IsWindows())
        {
            candidates.Add($"{name}.cmd");
            candidates.Add($"{name}.exe");
            candidates.Add(name);
        }
        else
        {
            candidates.Add(name);
        }

        // 1. Check PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var candidate in candidates)
            {
                var fullPath = Path.Combine(dir.Trim(), candidate);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }
        }

        // 2. Check common OS-specific install paths (for GUI IDEs like Rider where PATH is minimal)
        foreach (var dir in GetExtraSearchDirectories())
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                var fullPath = Path.Combine(dir, candidate);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> GetExtraSearchDirectories()
    {
        if (OperatingSystem.IsMacOS())
        {
            yield return "/opt/homebrew/bin";
            yield return "/usr/local/bin";
            yield return "/opt/local/bin";

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                yield return Path.Combine(home, ".volta", "bin");
                yield return Path.Combine(home, ".fnm", "aliases", "default", "bin");

                var nvmVersions = Path.Combine(home, ".nvm", "versions", "node");
                if (Directory.Exists(nvmVersions))
                {
                    foreach (var versionDir in Directory.GetDirectories(nvmVersions).OrderByDescending(d => d))
                    {
                        yield return Path.Combine(versionDir, "bin");
                    }
                }
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFiles))
            {
                yield return Path.Combine(programFiles, "nodejs");
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                yield return Path.Combine(localAppData, "Programs", "nodejs");
                yield return Path.Combine(localAppData, "fnm_multishells");
            }

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                yield return Path.Combine(appData, "nvm");
            }
        }
    }
}
