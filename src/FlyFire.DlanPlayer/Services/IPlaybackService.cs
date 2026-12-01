using FlyFire.DlanPlayer.Models;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

public interface IPlaybackService
{
    bool IsInitialized { get; }
    MediaPlayer? MediaPlayer { get; }
    void Initialize(string libraryPath, string decodeMode = "auto", int gpuAdapterIndex = -1);
    string DecodeInfo { get; }
    void Play(MediaItem item);
    void PlayFile(string path);
    void PlayPause();
    void Stop();
    long Time { get; set; }
    long Length { get; }
    int Volume { get; set; }
    float Rate { get; set; }
    bool IsPlaying { get; }
    string? CurrentAudioDeviceId { get; }
    IReadOnlyList<AudioDeviceOption> GetAudioDevices();
    void SetAudioDevice(string? deviceId);
    void ReleaseMedia();
    event Action? StateChanged;
    event Action<long, long>? TimeChanged;
}
