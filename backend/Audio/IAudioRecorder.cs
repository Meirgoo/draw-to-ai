namespace DrawToAi.Backend.Audio;

public interface IAudioRecorder : IAsyncDisposable
{
    bool IsRecording { get; }

    Task StartAsync(CancellationToken cancellationToken = default);

    Task<byte[]> StopAndGetWavBytesAsync(CancellationToken cancellationToken = default);

    void AbortImmediate();
}
