using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using NAudio.Wave;
using Vosk;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 实时字幕服务：
/// - 首次运行自动下载 Vosk 中文轻量模型（多源 + SHA256 校验 + 解压）；
/// - WASAPI 环回捕获系统音频，重采样为 16kHz 单声道 PCM 送入 Vosk 流式识别；
/// - partial 结果实时刷新、final 结果定格成一句，逐句显示（不做整段预识别）。
/// </summary>
public sealed class SubtitleService : ISubtitleService, IDisposable
{
    private const string ModelVersion = "vosk-model-small-cn-0.22";
    private const string ExpectedSha256 =
        "3af8b0e7e0f835ae9d414ce5df580237a3cfb08d586c9fbbb0f7ff29ad5b14ba";
    private const long MinimumModelSize = 40L * 1024 * 1024;
    private const int TargetSampleRate = 16000;

    private static readonly (string Url, string Label)[] ModelSources =
    [
        ("https://alphacephei.com/vosk/models/vosk-model-small-cn-0.22.zip", "SubSourceVosk")
    ];

    // 模型下载复用同一个 HttpClient（单次下载 40MB+，重建客户端毫无意义且会占端口）
    private static readonly HttpClient ModelClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    private readonly object gate = new();
    private readonly ISettingsService settings;
    private readonly ILocalizationService loc;
    private Model? model;
    private VoskRecognizer? recognizer;
    private WasapiLoopbackCapture? capture;
    private string currentText = string.Empty;
    private bool disposed;

    /// <summary>
    /// 正在停止的标志（0=运行中，1=正在停）。WASAPI 采集回调跑在独立线程上，
    /// 已经进入回调的那次调用不会被退订撤销，Stop() 释放 recognizer 时会与之竞态，
    /// 这个标志让停用后的回调立刻返回。
    /// </summary>
    private volatile int stopping;

    public SubtitleService(ISettingsService settings, ILocalizationService localization)
    {
        this.settings = settings;
        loc = localization;
    }

    public string ModelDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyFire DLAN Player", "runtime", "vosk");

    public bool IsModelReady => FindModelPath() is not null;
    public bool IsListening => capture is not null;
    public string ModelStatus { get; private set; } = "Not initialized";

    public string CurrentText
    {
        get { lock (gate) return currentText; }
    }

    public event Action<string>? SubtitleChanged;

    public async Task<bool> EnsureModelAsync(
        IProgress<int>? progress = null,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        var modelPath = FindModelPath();
        if (modelPath is not null)
        {
            ModelStatus = loc.Get("SubModelReady", ModelVersion);
            return true;
        }

        status?.Report(loc.Get("SubDownloading"));
        Directory.CreateDirectory(ModelDirectory);
        Exception? lastError = null;

        foreach (var source in ModelSources)
        {
            status?.Report(loc.Get("SubDownloadingFrom", loc.Get(source.Label)));
            var tempZip = Path.Combine(
                Path.GetTempPath(), $"flyfire-vosk-{Guid.NewGuid():N}.zip");
            try
            {
                using var response = await ModelClient.GetAsync(
                    source.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? 0;
                if (total > 0 && total < MinimumModelSize)
                    throw new InvalidDataException(loc.Get("SubSizeAbnormal", total / 1024 / 1024));

                await using (var download = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var target = File.Create(tempZip))
                {
                    var buffer = new byte[81920];
                    long readTotal = 0;
                    int read;
                    while ((read = await download.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        readTotal += read;
                        if (total > 0)
                            progress?.Report((int)Math.Min(100, readTotal * 100 / total));
                    }
                }

                status?.Report(loc.Get("SubVerifying"));
                await VerifyAsync(tempZip, cancellationToken);

                status?.Report(loc.Get("SubExtracting"));
                // 同上：解压走线程池，别把 UI 线程上的进度条卡死（用户会以为程序没反应）
                await Task.Run(
                    () => ZipFile.ExtractToDirectory(tempZip, ModelDirectory, overwriteFiles: true),
                    cancellationToken);
                File.Delete(tempZip);

                modelPath = FindModelPath();
                if (modelPath is null)
                    throw new InvalidDataException(loc.Get("SubNoDir"));

                ModelStatus = loc.Get("SubModelReady", ModelVersion);
                status?.Report(loc.Get("SubReady"));
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryDelete(tempZip);
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                TryDelete(tempZip);
                status?.Report(loc.Get("SubSourceFail", loc.Get(source.Label)));
            }
        }

        ModelStatus = loc.Get("SubUnavailable", lastError?.Message ?? loc.Get("SubAllFail"));
        status?.Report(ModelStatus);
        return false;
    }

    public async Task<bool> StartAsync(
        IProgress<string>? status = null, CancellationToken cancellationToken = default)
    {
        if (IsListening)
            return true;

        var modelPath = FindModelPath();
        if (modelPath is null)
        {
            ModelStatus = loc.Get("SubNotReady");
            status?.Report(ModelStatus);
            return false;
        }

        try
        {
            model ??= new Model(modelPath);
            recognizer = new VoskRecognizer(model, TargetSampleRate);
            recognizer.SetWords(false);

            stopping = 0;
            var cap = new WasapiLoopbackCapture();
            cap.DataAvailable += OnDataAvailable;
            cap.StartRecording();
            capture = cap;

            ModelStatus = loc.Get("SubRecognizing");
            status?.Report(ModelStatus);
            UpdateText(string.Empty);
            return true;
        }
        catch (Exception ex)
        {
            // 起不来就把半成品收干净：以前 recognizer 会一直挂在字段上，
            // 既没采集也没释放，下次 StartAsync 又被 IsListening 判成"没在听"重复创建。
            var rec = recognizer;
            recognizer = null;
            try { capture?.Dispose(); } catch { /* 设备已断开时忽略 */ }
            capture = null;
            try { rec?.Dispose(); } catch { /* 释放失败不影响提示 */ }

            ModelStatus = loc.Get("SubStartFail", ex.Message);
            status?.Report(ModelStatus);
            return false;
        }
    }

    public void Stop()
    {
        // 顺序很关键：先置标志并摘掉 recognizer 引用，让仍在回调里的那一次调用立刻收手；
        // 再停录、释放采集器，最后才释放 recognizer。以前的顺序是"释放采集器 → 释放 recognizer"，
        // 回调线程可能正拿着 recognizer 调 AcceptWaveform，撞上 ObjectDisposedException，
        // 而回调没有异常保护，异常会从捕获线程直落 AppDomain.UnhandledException → 进程退出。
        stopping = 1;

        var cap = capture;
        capture = null;
        if (cap is not null)
        {
            cap.DataAvailable -= OnDataAvailable;
            try
            {
                cap.StopRecording();
            }
            catch
            {
                // 设备已断开时忽略
            }
        }

        var rec = recognizer;
        recognizer = null;

        if (cap is not null)
        {
            try
            {
                cap.Dispose();
            }
            catch
            {
                // 设备已断开时忽略
            }
        }

        rec?.Dispose();

        ModelStatus = loc.Get("SubStopped");
        UpdateText(string.Empty);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        // 整个回调必须有异常兜底：这里跑在 WASAPI 采集线程上，
        // 一旦抛出就走 AppDomain.UnhandledException，整个程序直接退出。
        try
        {
            if (stopping != 0)
                return;

            var rec = recognizer;
            if (rec is null || e.BytesRecorded <= 0)
                return;

            var pcm = ResampleTo16kMono(e.Buffer, e.BytesRecorded, capture?.WaveFormat);
            if (pcm.Length == 0)
                return;

            // Vosk 的 AcceptWaveForm 要求按帧送入；partial 结果实时刷新，最终文本逐句定格
            if (rec.AcceptWaveform(pcm, pcm.Length))
            {
                var result = rec.Result();
                var text = ExtractText(result);
                if (!string.IsNullOrWhiteSpace(text))
                    UpdateText(text);
            }
            else if (settings.SubtitleShowPartial)
            {
                var partial = ExtractText(rec.PartialResult());
                if (!string.IsNullOrWhiteSpace(partial))
                    UpdateText(partial + " …");
            }
        }
        catch (Exception ex)
        {
            // 停用过程中的 ObjectDisposedException 属预期竞态，其余情况记一行便于排查
            if (stopping == 0)
                AppLog.Write($"字幕采集回调异常（已忽略，不影响播放）：{ex.GetType().Name} {ex.Message}");
        }
    }

    /// <summary>把任意采样率/位深/声道的交织 PCM 线性重采样为 16kHz 单声道 16bit PCM。</summary>
    private static byte[] ResampleTo16kMono(byte[] buffer, int bytesRecorded, WaveFormat? format)
    {
        if (format is null || bytesRecorded <= 0)
            return [];

        var channels = Math.Max(1, format.Channels);
        var sourceRate = format.SampleRate;
        var bytesPerSample = Math.Max(1, format.BitsPerSample / 8);

        // 仅支持常见的 16bit PCM 与 32bit IEEE float
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat;
        if (format.BitsPerSample != 16 && format.BitsPerSample != 32)
            return [];

        var frameCount = bytesRecorded / (bytesPerSample * channels);
        if (frameCount <= 0)
            return [];

        var step = (double)sourceRate / TargetSampleRate;
        var sampleCount = (int)Math.Floor(frameCount / step);
        if (sampleCount <= 0)
            return [];

        var result = new byte[sampleCount * 2];
        for (int i = 0; i < sampleCount; i++)
        {
            var sourceFrame = (int)Math.Floor(i * step);
            double acc = 0;
            for (int ch = 0; ch < channels; ch++)
            {
                var offset = (sourceFrame * channels + ch) * bytesPerSample;
                if (offset + bytesPerSample > bytesRecorded)
                    break;
                acc += isFloat
                    ? BitConverter.ToSingle(buffer, offset)
                    : BitConverter.ToInt16(buffer, offset) / 32768.0;
            }
            var mono = acc / channels;
            mono = Math.Clamp(mono, -1.0, 1.0);
            var pcm16 = (short)(mono * short.MaxValue);
            // 直接写两个字节：以前每个采样点都 BitConverter.GetBytes 一个新数组，
            // 48kHz 一路采集就是每秒几万次小分配，全压在 WASAPI 回调线程上。
            result[i * 2] = (byte)(pcm16 & 0xFF);
            result[i * 2 + 1] = (byte)((pcm16 >> 8) & 0xFF);
        }
        return result;
    }

    private static string ExtractText(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return string.Empty;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("text", out var text))
                return text.GetString()?.Trim() ?? string.Empty;
        }
        catch
        {
            // 忽略非法 JSON
        }
        return string.Empty;
    }

    private void UpdateText(string text)
    {
        lock (gate)
        {
            if (currentText == text)
                return;
            currentText = text;
        }
        SubtitleChanged?.Invoke(text);
    }

    private string? FindModelPath()
    {
        var candidate = Path.Combine(ModelDirectory, ModelVersion);
        return Directory.Exists(candidate) &&
               Directory.EnumerateFiles(candidate, "*", SearchOption.AllDirectories).Any()
            ? candidate
            : null;
    }

    private static async Task VerifyAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        var actual = Convert.ToHexString(hash).ToLowerInvariant();
        if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"字幕模型校验失败：期望 {ExpectedSha256}，实际 {actual}");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 忽略
        }
    }

    public void DeleteModel()
    {
        Stop();
        model?.Dispose();
        model = null;
        try
        {
            if (Directory.Exists(ModelDirectory))
                Directory.Delete(ModelDirectory, recursive: true);
            ModelStatus = loc.Get("SubDeleted");
        }
        catch (Exception ex)
        {
            ModelStatus = loc.Get("SubDeleteFail", ex.Message);
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        Stop();
        model?.Dispose();
        model = null;
        disposed = true;
    }
}
