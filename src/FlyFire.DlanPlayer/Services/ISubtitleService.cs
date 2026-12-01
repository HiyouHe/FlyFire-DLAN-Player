namespace FlyFire.DlanPlayer.Services;

/// <summary>实时字幕：Vosk 流式识别 + WASAPI 环回音频捕获。</summary>
public interface ISubtitleService : IDisposable
{
    bool IsModelReady { get; }
    bool IsListening { get; }
    string ModelStatus { get; }
    string ModelDirectory { get; }

    /// <summary>删除已下载的模型，便于重新下载。</summary>
    void DeleteModel();

    /// <summary>当前字幕文本（实时 partial / 已确认 final）。</summary>
    string CurrentText { get; }

    event Action<string>? SubtitleChanged;

    /// <summary>确保模型就绪（首次自动下载 + SHA256 校验 + 解压）。</summary>
    Task<bool> EnsureModelAsync(
        IProgress<int>? progress = null,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default);

    /// <summary>开始捕获系统音频并识别（逐句实时更新 CurrentText）。</summary>
    Task<bool> StartAsync(IProgress<string>? status = null, CancellationToken cancellationToken = default);

    /// <summary>停止识别与音频捕获。</summary>
    void Stop();
}
