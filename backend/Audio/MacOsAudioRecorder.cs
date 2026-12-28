using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using CliWrap;
using DrawToAi.Backend.Services;

namespace DrawToAi.Backend.Audio;

[SupportedOSPlatform("macos")]
public sealed class MacOsAudioRecorder : IAudioRecorder
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MemoryStream? _wavStream;
    private StringBuilder? _stderr;
    private CancellationTokenSource? _gracefulCts;
    private CancellationTokenSource? _forceCts;
    private CommandTask<CommandResult>? _commandTask;
    private int? _activeProcessId;

    public bool IsRecording { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsRecording)
            {
                return;
            }

            var recExecutable = ExecutableLocator.FindExecutable("rec")
                ?? throw new InvalidOperationException(
                    "Unable to launch 'rec' (SoX). Install SoX on macOS via 'brew install sox'.");

            var wavStream = new MemoryStream();
            var stderr = new StringBuilder();
            var gracefulCts = new CancellationTokenSource();
            var forceCts = new CancellationTokenSource();

            var command = Cli.Wrap(recExecutable)
                .WithArguments(["-q", "-r", "16000", "-c", "1", "-b", "16", "-t", "wav", "-"])
                .WithStandardOutputPipe(PipeTarget.ToStream(wavStream))
                .WithStandardErrorPipe(PipeTarget.ToStringBuilder(stderr))
                .WithValidation(CommandResultValidation.None);

            CommandTask<CommandResult> task;
            try
            {
                task = command.ExecuteAsync(forceCts.Token, gracefulCts.Token);
            }
            catch (Win32Exception ex)
            {
                wavStream.Dispose();
                gracefulCts.Dispose();
                forceCts.Dispose();
                throw new InvalidOperationException(
                    "Unable to launch 'rec' (SoX). Install SoX on macOS via 'brew install sox'.", ex);
            }

            _wavStream = wavStream;
            _stderr = stderr;
            _gracefulCts = gracefulCts;
            _forceCts = forceCts;
            _commandTask = task;
            _activeProcessId = task.ProcessId;
            IsRecording = true;

            try
            {
                // Brief check for immediate startup failure (e.g. missing binary or audio device permission error)
                await Task.Delay(60, cancellationToken).ConfigureAwait(false);
                if (task.Task.IsFaulted)
                {
                    await task.Task.ConfigureAwait(false);
                }
                if (task.Task.IsCompleted)
                {
                    var earlyResult = await task.Task.ConfigureAwait(false);
                    var errMsg = stderr.ToString().Trim();
                    throw new InvalidOperationException(
                        $"Audio capture process 'rec' exited immediately (code {earlyResult.ExitCode}): {errMsg}");
                }
            }
            catch (Win32Exception ex)
            {
                IsRecording = false;
                KillProcessById(_activeProcessId);
                CleanupHandles();
                throw new InvalidOperationException(
                    "Unable to launch 'rec' (SoX). Install SoX on macOS via 'brew install sox'.", ex);
            }
            catch
            {
                IsRecording = false;
                try
                {
                    await forceCts.CancelAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Ignore cancellation failure
                }
                KillProcessById(_activeProcessId);
                CleanupHandles();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> StopAndGetWavBytesAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsRecording || _commandTask is null || _wavStream is null || _gracefulCts is null || _forceCts is null)
            {
                return [];
            }

            // Send SIGINT so rec flushes WAV stream cleanly before exiting
            await _gracefulCts.CancelAsync().ConfigureAwait(false);

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
                await _commandTask.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // If graceful SIGINT didn't stop within timeout, force kill and collect what was buffered
                await _forceCts.CancelAsync().ConfigureAwait(false);
                KillProcessById(_activeProcessId);
                try
                {
                    await _commandTask.Task.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected on cancellation
                }
            }

            var rawBytes = _wavStream.ToArray();
            return WavHeaderHelper.EnsureValidLengths(rawBytes);
        }
        finally
        {
            IsRecording = false;
            CleanupHandles();
            _gate.Release();
        }
    }

    public void AbortImmediate()
    {
        IsRecording = false;
        var pid = _activeProcessId;
        try
        {
            _forceCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation failure on shutdown
        }
        KillProcessById(pid);
        CleanupHandles();
    }

    private static void KillProcessById(int? pid)
    {
        if (!pid.HasValue || pid.Value <= 0)
        {
            return;
        }

        try
        {
            using var proc = Process.GetProcessById(pid.Value);
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                proc.WaitForExit(500);
            }
        }
        catch
        {
            // Process already exited
        }
    }

    private void CleanupHandles()
    {
        _activeProcessId = null;
        _commandTask = null;
        _gracefulCts?.Dispose();
        _gracefulCts = null;
        _forceCts?.Dispose();
        _forceCts = null;
        _wavStream?.Dispose();
        _wavStream = null;
        _stderr = null;
    }

    public ValueTask DisposeAsync()
    {
        AbortImmediate();
        _gate.Dispose();
        return ValueTask.CompletedTask;
    }
}
