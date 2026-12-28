using System.Runtime.Versioning;
using NAudio.Wave;

namespace DrawToAi.Backend.Audio;

[SupportedOSPlatform("windows")]
public sealed class WindowsAudioRecorder : IAudioRecorder
{
    private readonly SemaphoreSlim _gate = new(1, 1);
#pragma warning disable CS0618 // User spec explicitly targets WaveInEvent; NAudio 3.4 renamed it to WaveIn
    private WaveInEvent? _waveIn;
#pragma warning restore CS0618
    private MemoryStream? _memoryStream;
    private WaveFileWriter? _waveWriter;
    private TaskCompletionSource<Exception?>? _stoppedTcs;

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

            var format = new WaveFormat(16000, 16, 1);
            var stream = new MemoryStream();
            var writer = new WaveFileWriter(stream, format);
            var stoppedTcs = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);

#pragma warning disable CS0618
            var waveIn = new WaveInEvent
            {
                WaveFormat = format,
                BufferMilliseconds = 50
            };
#pragma warning restore CS0618

            waveIn.DataAvailable += (_, args) =>
            {
                if (args.BytesRecorded > 0)
                {
                    writer.Write(args.Buffer, 0, args.BytesRecorded);
                }
            };

            waveIn.RecordingStopped += (_, args) =>
            {
                stoppedTcs.TrySetResult(args.Exception);
            };

            _memoryStream = stream;
            _waveWriter = writer;
            _waveIn = waveIn;
            _stoppedTcs = stoppedTcs;

            waveIn.StartRecording();
            IsRecording = true;
        }
        catch
        {
            CleanupHandles();
            throw;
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
            if (!IsRecording || _waveIn is null || _memoryStream is null || _waveWriter is null || _stoppedTcs is null)
            {
                return [];
            }

            _waveIn.StopRecording();
            var recordingException = await _stoppedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);

            await _waveWriter.FlushAsync(cancellationToken).ConfigureAwait(false);
            _waveWriter.Dispose();
            _waveWriter = null;

            if (recordingException is not null)
            {
                throw recordingException;
            }

            return _memoryStream.ToArray();
        }
        finally
        {
            IsRecording = false;
            CleanupHandles();
            _gate.Release();
        }
    }

    private void CleanupHandles()
    {
        _waveIn?.Dispose();
        _waveIn = null;

        _waveWriter?.Dispose();
        _waveWriter = null;

        _memoryStream?.Dispose();
        _memoryStream = null;

        _stoppedTcs = null;
    }

    public void AbortImmediate()
    {
        IsRecording = false;
        try
        {
            _waveIn?.StopRecording();
        }
        catch
        {
            // Ignore errors on immediate abort
        }
        CleanupHandles();
    }

    public async ValueTask DisposeAsync()
    {
        AbortImmediate();
        await Task.CompletedTask;
        _gate.Dispose();
    }
}
