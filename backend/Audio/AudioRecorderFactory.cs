namespace DrawToAi.Backend.Audio;

public static class AudioRecorderFactory
{
    public static IAudioRecorder Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsAudioRecorder();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacOsAudioRecorder();
        }

        throw new PlatformNotSupportedException(
            $"Unsupported operating system for audio capture: {Environment.OSVersion}");
    }
}
