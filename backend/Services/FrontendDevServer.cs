using System.Diagnostics;
using System.Net.Sockets;

namespace DrawToAi.Backend.Services;

internal sealed class FrontendDevServer : IDisposable
{
    public const string DevServerUrl = "http://localhost:5173";
    private Process? _process;
    private bool _disposed;

    public async Task EnsureStartedAsync(CancellationToken cancellationToken = default)
    {
        if (await IsPortReachableAsync("127.0.0.1", 5173, cancellationToken).ConfigureAwait(false))
        {
            Console.WriteLine($"[FrontendDevServer] Reusing existing Vite server at {DevServerUrl}");
            return;
        }

        var frontendDir = LocateFrontendDirectory()
            ?? throw new DirectoryNotFoundException(
                "Could not locate 'frontend/package.json'. Ensure the repository layout has '/frontend' next to '/backend'.");

        var npmPath = ExecutableLocator.FindExecutable("npm")
            ?? throw new FileNotFoundException(
                "Could not find 'npm' in PATH or standard Node.js locations. Install Node.js 20+ to run in Debug mode.");

        var npmBinDir = Path.GetDirectoryName(npmPath);

        if (!Directory.Exists(Path.Combine(frontendDir, "node_modules")))
        {
            Console.WriteLine("[FrontendDevServer] 'node_modules' not found. Running 'npm install'...");
            await RunNpmInstallAsync(npmPath, npmBinDir, frontendDir, cancellationToken).ConfigureAwait(false);
        }

        Console.WriteLine($"[FrontendDevServer] Starting Vite dev server in '{frontendDir}'...");
        var psi = CreateNpmStartInfo(npmPath, npmBinDir, frontendDir, "run dev");
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        process.OutputDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                Console.WriteLine($"[Vite] {args.Data}");
            }
        };
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrWhiteSpace(args.Data))
            {
                Console.Error.WriteLine($"[Vite] {args.Data}");
            }
        };

        if (!process.Start())
        {
            throw new InvalidOperationException("Failed to start Vite dev server process.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;

        await WaitUntilReadyAsync(process, TimeSpan.FromSeconds(25), cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"[FrontendDevServer] Vite dev server ready at {DevServerUrl}");
    }

    private static async Task RunNpmInstallAsync(
        string npmPath,
        string? npmBinDir,
        string workingDir,
        CancellationToken cancellationToken)
    {
        var psi = CreateNpmStartInfo(npmPath, npmBinDir, workingDir, "install");
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start 'npm install'.");

        proc.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Console.WriteLine($"[npm install] {e.Data}"); };
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Console.Error.WriteLine($"[npm install] {e.Data}"); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"'npm install' exited with code {proc.ExitCode}.");
        }
    }

    private static ProcessStartInfo CreateNpmStartInfo(
        string npmPath,
        string? npmBinDir,
        string workingDir,
        string npmArguments)
    {
        ProcessStartInfo psi;
        if (OperatingSystem.IsWindows())
        {
            psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/d /s /c \"\"{npmPath}\" {npmArguments}\"",
            };
        }
        else
        {
            psi = new ProcessStartInfo
            {
                FileName = npmPath,
                Arguments = npmArguments,
            };
        }

        psi.WorkingDirectory = workingDir;
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.CreateNoWindow = true;

        if (!string.IsNullOrEmpty(npmBinDir))
        {
            var currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            psi.Environment["PATH"] = $"{npmBinDir}{Path.PathSeparator}{currentPath}";
        }

        return psi;
    }

    private static async Task WaitUntilReadyAsync(
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (process.HasExited)
            {
                throw new InvalidOperationException(
                    $"Vite dev server exited prematurely with code {process.ExitCode}.");
            }

            try
            {
                using var response = await http.GetAsync(DevServerUrl, cancellationToken).ConfigureAwait(false);
                if ((int)response.StatusCode < 500)
                {
                    return;
                }
            }
            catch
            {
                // Server not ready yet
            }

            await Task.Delay(150, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"Timed out waiting for Vite dev server at {DevServerUrl}.");
    }

    private static async Task<bool> IsPortReachableAsync(string host, int port, CancellationToken cancellationToken)
    {
        try
        {
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(350));
            await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? LocateFrontendDirectory()
    {
        foreach (var seed in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(seed);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, "frontend");
                if (File.Exists(Path.Combine(candidate, "package.json")))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                Console.WriteLine("[FrontendDevServer] Stopping Vite dev server...");
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(2000);
            }
        }
        catch
        {
            // Ignore cleanup errors during shutdown
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }
    }
}
