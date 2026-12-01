using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Whisper.net;

namespace XuruVoipClient.Services;

public class SpeechToTextService : IDisposable
{
    internal static string ModelDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XuruVoip", "models");

    internal const string ModelFileName = "ggml-tiny.bin";

    /// <summary>
    /// Immutable revision of https://huggingface.co/ggerganov/whisper.cpp the model is downloaded from.
    /// Pinning a commit (instead of "main") guarantees the bytes cannot change under the expected hash.
    /// </summary>
    internal const string ModelRevision = "5359861c739e955e79d9a303bcbc70fb988958b1";

    /// <summary>SHA-256 of ggml-tiny.bin at <see cref="ModelRevision"/> (Git LFS object id published by Hugging Face).</summary>
    internal const string ModelSha256 = "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21";

    /// <summary>Size in bytes of ggml-tiny.bin at <see cref="ModelRevision"/>.</summary>
    internal const long ModelSizeBytes = 77691713;

    private const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/" + ModelRevision + "/" + ModelFileName;

    /// <summary>Maximum number of pending transcription jobs; the oldest job is dropped when full.</summary>
    internal const int QueueCapacity = 8;

    /// <summary>Number of concurrent Whisper workers.</summary>
    internal const int WorkerCount = 2;

    private readonly string _modelPath = Path.Combine(ModelDir, ModelFileName);

    private WhisperFactory? _factory;
    private readonly object _factoryLock = new();
    private volatile bool _isDisposed;
    private volatile bool _modelReady;
    private bool _modelHashVerified;

    private readonly Channel<TranscriptionJob> _jobs;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _workersLock = new();
    private Task[]? _workers;
    private long _droppedJobs;

    private sealed record TranscriptionJob(string PlayerName, float[] Samples, byte ChannelType, string LanguageCode);

    // Download state properties
    public bool IsDownloading { get; private set; }
    public double DownloadProgress { get; private set; }
    public string DownloadStatusText { get; private set; } = "";

    public event Action<double, string>? DownloadProgressChanged;
    public event Action? DownloadCompleted;
    public event Action<string>? DownloadFailed;

    // Transcription output event: (playerName, text, channelType)
    public event Action<string, string, byte>? CaptionDecoded;

    public SpeechToTextService()
    {
        _jobs = Channel.CreateBounded<TranscriptionJob>(
            new BoundedChannelOptions(QueueCapacity)
            {
                SingleReader = false,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest
            },
            _ => Interlocked.Increment(ref _droppedJobs));
        _modelReady = HasExpectedSize(_modelPath, ModelSizeBytes);
    }

    /// <summary>
    /// True when the model file is present with the expected size. The value is cached because it is read
    /// from the keyboard hook; it is refreshed after a download or a failed integrity check.
    /// </summary>
    public bool IsModelReady => _modelReady;

    public async Task EnsureModelDownloadedAsync()
    {
        _modelReady = HasExpectedSize(_modelPath, ModelSizeBytes);
        if (_modelReady)
        {
            LogService.Info("Whisper model is already present at: " + _modelPath);
            return;
        }

        if (IsDownloading) return;

        IsDownloading = true;
        DownloadProgress = 0;
        DownloadStatusText = "Initializing download...";
        DownloadProgressChanged?.Invoke(0, DownloadStatusText);

        string tempPath = _modelPath + ".tmp";
        try
        {
            Directory.CreateDirectory(ModelDir);
            if (File.Exists(_modelPath))
            {
                // Partial or corrupt file left by an older version or an interrupted copy.
                LogService.Info("Removing incomplete Whisper model file: " + _modelPath);
                File.Delete(_modelPath);
            }

            LogService.Info($"Downloading Whisper STT model from: {ModelUrl}");

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            using var response = await httpClient.GetAsync(ModelUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1L;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long bytesReadTotal = 0;

            using (var contentStream = await response.Content.ReadAsStreamAsync())
            using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true))
            {
                var buffer = new byte[81920];
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead));
                    hash.AppendData(buffer, 0, bytesRead);
                    bytesReadTotal += bytesRead;

                    if (totalBytes > 0)
                    {
                        DownloadProgress = (double)bytesReadTotal / totalBytes * 100.0;
                        DownloadStatusText = $"Downloading: {DownloadProgress:F1}% ({bytesReadTotal / 1024 / 1024}MB / {totalBytes / 1024 / 1024}MB)";
                        DownloadProgressChanged?.Invoke(DownloadProgress, DownloadStatusText);
                    }
                }

                await fileStream.FlushAsync();
            }

            string actualHash = Convert.ToHexString(hash.GetHashAndReset());
            if (bytesReadTotal != ModelSizeBytes || !IsSameHash(actualHash, ModelSha256))
            {
                throw new InvalidDataException(
                    $"Downloaded Whisper model failed the integrity check (size {bytesReadTotal}, expected {ModelSizeBytes}; SHA-256 {actualHash}, expected {ModelSha256}).");
            }

            File.Move(tempPath, _modelPath, overwrite: true);
            lock (_factoryLock)
            {
                _modelHashVerified = true;
            }
            _modelReady = true;

            LogService.Info("Whisper STT model download complete and verified: " + _modelPath);
            IsDownloading = false;
            DownloadCompleted?.Invoke();
        }
        catch (Exception ex)
        {
            IsDownloading = false;
            DownloadStatusText = "Download failed";
            LogService.Error("Failed to download Whisper STT model", ex);

            TryDelete(tempPath);
            _modelReady = HasExpectedSize(_modelPath, ModelSizeBytes);

            DownloadFailed?.Invoke(ex.Message);
        }
    }

    /// <summary>Returns true when <paramref name="path"/> exists with exactly <paramref name="expectedSize"/> bytes.</summary>
    internal static bool HasExpectedSize(string path, long expectedSize)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length == expectedSize;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Computes the SHA-256 of a file as an uppercase hex string.</summary>
    internal static string ComputeFileSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Returns true when the file exists with the expected size and SHA-256 (hex, case-insensitive).</summary>
    internal static bool VerifyFile(string path, long expectedSize, string expectedSha256)
    {
        if (!HasExpectedSize(path, expectedSize)) return false;
        return IsSameHash(ComputeFileSha256(path), expectedSha256);
    }

    private static bool IsSameHash(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    private void InitializeFactory()
    {
        lock (_factoryLock)
        {
            if (_factory != null) return;
            if (_isDisposed) throw new ObjectDisposedException(nameof(SpeechToTextService));

            if (!_modelReady)
            {
                throw new FileNotFoundException("Whisper model file not found. Download it first.");
            }

            if (!_modelHashVerified)
            {
                // Checked once per process before the model is first loaded: catches a corrupt file of the right size.
                if (!VerifyFile(_modelPath, ModelSizeBytes, ModelSha256))
                {
                    _modelReady = false;
                    TryDelete(_modelPath);
                    throw new InvalidDataException("Whisper model file failed the SHA-256 integrity check and was deleted. Download it again.");
                }
                _modelHashVerified = true;
            }

            LogService.Info("Loading Whisper model into memory: " + _modelPath);
            _factory = WhisperFactory.FromPath(_modelPath);
        }
    }

    /// <summary>
    /// Queues a transcription. Jobs are processed by a fixed pool of <see cref="WorkerCount"/> workers;
    /// when <see cref="QueueCapacity"/> jobs are already pending, the oldest one is dropped.
    /// </summary>
    public void QueueTranscription(string playerName, float[] samples, byte channelType, string languageCode)
    {
        if (!_modelReady || _isDisposed) return;

        EnsureWorkersStarted();
        _jobs.Writer.TryWrite(new TranscriptionJob(playerName, samples, channelType, languageCode));
    }

    private void EnsureWorkersStarted()
    {
        if (_workers != null) return;
        lock (_workersLock)
        {
            if (_workers != null || _isDisposed) return;
            var token = _cts.Token;
            var workers = new Task[WorkerCount];
            for (int i = 0; i < workers.Length; i++)
            {
                workers[i] = Task.Run(() => WorkerLoopAsync(token));
            }
            _workers = workers;
        }
    }

    private async Task WorkerLoopAsync(CancellationToken token)
    {
        try
        {
            while (await _jobs.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                while (_jobs.Reader.TryRead(out var job))
                {
                    token.ThrowIfCancellationRequested();
                    await ProcessJobAsync(job, token).ConfigureAwait(false);

                    long dropped = Interlocked.Exchange(ref _droppedJobs, 0);
                    if (dropped > 0)
                    {
                        LogService.Info($"STT queue full: dropped {dropped} pending transcription job(s).");
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogService.Error("STT worker stopped unexpectedly", ex);
        }
    }

    private async Task ProcessJobAsync(TranscriptionJob job, CancellationToken token)
    {
        try
        {
            InitializeFactory();

            string whisperLang = GetWhisperLanguageCode(job.LanguageCode);

            WhisperFactory factory;
            lock (_factoryLock)
            {
                if (_factory == null) return;
                factory = _factory;
            }

            await using var processor = factory.CreateBuilder()
                .WithLanguage(whisperLang)
                .Build();

            var text = "";
            await foreach (var segment in processor.ProcessAsync(job.Samples, token).ConfigureAwait(false))
            {
                text += segment.Text;
            }

            text = text.Trim();
            if (!string.IsNullOrEmpty(text))
            {
                // Only metadata is logged: transcriptions may contain other players' speech.
                LogService.Info($"STT [{job.PlayerName}] ({whisperLang}): {text.Length} chars transcribed");
                CaptionDecoded?.Invoke(job.PlayerName, text, job.ChannelType);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Error($"Error transcribing audio for {job.PlayerName}", ex);
        }
    }

    private string GetWhisperLanguageCode(string appLang)
    {
        if (string.IsNullOrEmpty(appLang)) return "en";
        appLang = appLang.ToLowerInvariant();
        if (appLang.StartsWith("pt")) return "pt";
        if (appLang.StartsWith("zh")) return "zh";
        return appLang;
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        _jobs.Writer.TryComplete();
        _cts.Cancel();

        Task[]? workers;
        lock (_workersLock)
        {
            workers = _workers;
        }

        bool workersStopped = true;
        if (workers != null)
        {
            try
            {
                workersStopped = Task.WaitAll(workers, TimeSpan.FromSeconds(5));
            }
            catch (Exception ex)
            {
                LogService.Error("STT workers faulted during shutdown", ex);
            }
        }

        if (!workersStopped)
        {
            // Never dispose the native model while a worker may still be using it.
            LogService.Error("STT workers did not stop within 5 s; skipping Whisper model disposal.");
            return;
        }

        lock (_factoryLock)
        {
            _factory?.Dispose();
            _factory = null;
        }
    }
}
