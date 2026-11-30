using FlyFire.DlanPlayer.Models;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

public interface IPlaybackService
{
    bool IsInitialized { get; }
    MediaPlayer? MediaPlayer { get; }
    void Initialize(string libraryPath);
    void Play(MediaItem item);
    void PlayFile(string path);
    void PlayPause();
    void Stop();
    long Time { get; set; }
    long Length { get; }
    int Volume { get; set; }
    float Rate { get; set; }
    bool IsPlaying { get; }
    void ReleaseMedia();
    event Action? StateChanged;
    event Action<long, long>? TimeChanged;
}
