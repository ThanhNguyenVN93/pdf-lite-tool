using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace PdfLiteTool;

internal sealed class TtsAudioEngine : IDisposable
{
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendString(string command, StringBuilder? buffer, int bufferSize, IntPtr hwndCallback);

    private const string EdgeTrustedToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    private const string EdgeWssUrl =
        $"wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1?TrustedClientToken={EdgeTrustedToken}";

    private readonly string _mciAlias = $"pdflitetts_{Guid.NewGuid():N}";
    private string? _currentTempAudioPath;
    private dynamic? _sapiVoice;
    private bool _isPaused;
    private bool _disposed;
    private readonly Dictionary<string, byte[]> _prefetchCache = new();
    private readonly object _prefetchLock = new();

    public bool IsPaused => _isPaused;

    private static string ResolveVoice(TtsSentence sentence, TtsOptions options)
    {
        if (sentence.LanguageCode == "en-US")
        {
            return sentence.IsDialogue ? options.EnglishDialogueVoice : options.EnglishVoice;
        }
        return sentence.IsDialogue ? options.VietnameseDialogueVoice : options.VietnameseVoice;
    }

    private static string MakeCacheKey(string spokenText, string voice, float rate, int pitch)
        => $"{voice}|{rate:0.##}|{pitch}|{spokenText}";

    public void ClearPrefetchCache()
    {
        lock (_prefetchLock) _prefetchCache.Clear();
    }

    public async Task PrefetchSentenceAsync(TtsSentence sentence, TtsOptions options, CancellationToken ct)
    {
        if (!string.Equals(options.PreferredVoiceMode, "Hybrid", StringComparison.OrdinalIgnoreCase)) return;
        if (string.IsNullOrWhiteSpace(sentence.SpokenText) || ct.IsCancellationRequested) return;

        string voice = ResolveVoice(sentence, options);
        string key = MakeCacheKey(sentence.SpokenText, voice, options.Rate, options.PitchPercent);
        lock (_prefetchLock)
        {
            if (_prefetchCache.ContainsKey(key)) return;
        }

        try
        {
            byte[] bytes = await SynthesizeEdgeTtsAsync(sentence.SpokenText, voice, options.Rate, options.PitchPercent, ct);
            if (bytes.Length > 0 && !ct.IsCancellationRequested)
            {
                lock (_prefetchLock)
                {
                    if (_prefetchCache.Count >= 6) _prefetchCache.Clear();
                    _prefetchCache[key] = bytes;
                }
            }
        }
        catch
        {
            // Bỏ qua lỗi prefetch
        }
    }

    public async Task<bool> SpeakSentenceAsync(TtsSentence sentence, TtsOptions options, CancellationToken ct)
    {
        StopCurrentAudio();
        if (string.IsNullOrWhiteSpace(sentence.SpokenText) || ct.IsCancellationRequested) return false;

        if (string.Equals(options.PreferredVoiceMode, "Hybrid", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string voice = ResolveVoice(sentence, options);
                string key = MakeCacheKey(sentence.SpokenText, voice, options.Rate, options.PitchPercent);
                byte[]? mp3Bytes = null;
                lock (_prefetchLock)
                {
                    if (_prefetchCache.Remove(key, out var cached)) mp3Bytes = cached;
                }
                mp3Bytes ??= await SynthesizeEdgeTtsAsync(sentence.SpokenText, voice, options.Rate, options.PitchPercent, ct);
                if (mp3Bytes.Length > 0 && !ct.IsCancellationRequested)
                {
                    await PlayMp3BytesAsync(mp3Bytes, ct);
                    return !ct.IsCancellationRequested;
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch
            {
                // Fallback sang SAPI Offline khi mất mạng hoặc Edge-TTS không khả dụng
            }
        }

        if (ct.IsCancellationRequested) return false;
        return await SpeakOfflineSapiAsync(sentence.SpokenText, options.Rate, ct);
    }

    public void Pause()
    {
        _isPaused = true;
        try { mciSendString($"pause {_mciAlias}", null, 0, IntPtr.Zero); } catch { }
        try { _sapiVoice?.Pause(); } catch { }
    }

    public void Resume()
    {
        _isPaused = false;
        try { mciSendString($"resume {_mciAlias}", null, 0, IntPtr.Zero); } catch { }
        try { _sapiVoice?.Resume(); } catch { }
    }

    public void StopCurrentAudio()
    {
        _isPaused = false;
        try
        {
            mciSendString($"stop {_mciAlias}", null, 0, IntPtr.Zero);
            mciSendString($"close {_mciAlias}", null, 0, IntPtr.Zero);
        }
        catch { }

        if (!string.IsNullOrEmpty(_currentTempAudioPath))
        {
            try { if (File.Exists(_currentTempAudioPath)) File.Delete(_currentTempAudioPath); } catch { }
            _currentTempAudioPath = null;
        }

        try
        {
            if (_sapiVoice != null)
            {
                _sapiVoice.Speak("", 2); // SVSFPurgeBeforeSpeak = 2
            }
        }
        catch { }
    }

    public async Task ExportSentencesToAudioAsync(
        IReadOnlyList<TtsSentence> sentences,
        TtsOptions options,
        string outputPath,
        string? srtOutputPath,
        Action<int, int>? onProgress,
        CancellationToken ct)
    {
        bool wantMp3 = outputPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
        var srtLines = new StringBuilder();
        double elapsedSec = 0;

        static string FormatSrtTime(double sec)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
            return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}";
        }

        if (wantMp3 && string.Equals(options.PreferredVoiceMode, "Hybrid", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
            for (int i = 0; i < sentences.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var s = sentences[i];
                string voice = ResolveVoice(s, options);
                byte[] chunk = await SynthesizeEdgeTtsAsync(s.SpokenText, voice, options.Rate, options.PitchPercent, ct);
                if (chunk.Length > 0)
                {
                    await fs.WriteAsync(chunk, ct);
                    // audio-24khz-48kbitrate-mono-mp3 ~ 6000 bytes/s
                    double dur = Math.Max(0.4, chunk.Length / 6000.0);
                    if (!string.IsNullOrEmpty(srtOutputPath))
                    {
                        srtLines.AppendLine((i + 1).ToString());
                        srtLines.AppendLine($"{FormatSrtTime(elapsedSec)} --> {FormatSrtTime(elapsedSec + dur)}");
                        srtLines.AppendLine(s.RawText);
                        srtLines.AppendLine();
                    }
                    elapsedSec += dur;
                }
                onProgress?.Invoke(i + 1, sentences.Count);
            }
            if (!string.IsNullOrEmpty(srtOutputPath) && srtLines.Length > 0)
            {
                await File.WriteAllTextAsync(srtOutputPath, srtLines.ToString(), Encoding.UTF8, ct);
            }
            return;
        }

        // Offline SAPI -> xuất WAV chuẩn
        string combined = string.Join(" ", sentences.Select(s => s.SpokenText));
        await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice")
                ?? throw new InvalidOperationException("Hệ thống chưa có SAPI.SpVoice.");
            var streamType = Type.GetTypeFromProgID("SAPI.SpFileStream")
                ?? throw new InvalidOperationException("Hệ thống chưa có SAPI.SpFileStream.");

            dynamic voice = Activator.CreateInstance(voiceType)!;
            dynamic fileStream = Activator.CreateInstance(streamType)!;
            try
            {
                voice.Rate = MapRateToSapi(options.Rate);
                fileStream.Open(outputPath, 3, false); // SSFMCreateForWrite = 3
                voice.AudioOutputStream = fileStream;
                voice.Speak(combined, 0);
            }
            finally
            {
                try { fileStream.Close(); } catch { }
            }
            if (!string.IsNullOrEmpty(srtOutputPath))
            {
                for (int i = 0; i < sentences.Count; i++)
                {
                    int words = Math.Max(1, sentences[i].SpokenText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
                    double dur = Math.Max(0.8, words / (3.4 * options.Rate));
                    srtLines.AppendLine((i + 1).ToString());
                    srtLines.AppendLine($"{FormatSrtTime(elapsedSec)} --> {FormatSrtTime(elapsedSec + dur)}");
                    srtLines.AppendLine(sentences[i].RawText);
                    srtLines.AppendLine();
                    elapsedSec += dur;
                }
                File.WriteAllText(srtOutputPath, srtLines.ToString(), Encoding.UTF8);
            }
            onProgress?.Invoke(sentences.Count, sentences.Count);
        }, ct);
    }

    private async Task PlayMp3BytesAsync(byte[] mp3Bytes, CancellationToken ct)
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"pdflitetts_{Guid.NewGuid():N}.mp3");
        _currentTempAudioPath = tempPath;
        await File.WriteAllBytesAsync(tempPath, mp3Bytes, ct);

        int openRes = mciSendString($"open \"{tempPath}\" type mpegvideo alias {_mciAlias}", null, 0, IntPtr.Zero);
        if (openRes != 0) throw new InvalidOperationException($"MCI open failed: {openRes}");

        mciSendString($"play {_mciAlias}", null, 0, IntPtr.Zero);

        var statusBuf = new StringBuilder(64);
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(120, ct);
            if (_isPaused) continue;

            statusBuf.Clear();
            mciSendString($"status {_mciAlias} mode", statusBuf, statusBuf.Capacity, IntPtr.Zero);
            string mode = statusBuf.ToString().Trim();
            if (mode.Equals("stopped", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(mode))
            {
                break;
            }
        }

        StopCurrentAudio();
    }

    private async Task<bool> SpeakOfflineSapiAsync(string text, float rate, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            try
            {
                if (_sapiVoice == null)
                {
                    var t = Type.GetTypeFromProgID("SAPI.SpVoice");
                    if (t == null) return false;
                    _sapiVoice = Activator.CreateInstance(t);
                }
                if (_sapiVoice == null) return false;

                _sapiVoice.Rate = MapRateToSapi(rate);
                _sapiVoice.Speak(text, 1); // SVSFlagsAsync = 1

                while (!ct.IsCancellationRequested)
                {
                    if (_sapiVoice.WaitUntilDone(120)) return true;
                }
                _sapiVoice.Speak("", 2);
                return false;
            }
            catch
            {
                return false;
            }
        }, ct);
    }

    private static int MapRateToSapi(float rate)
    {
        // 1.0x -> 0, 2.0x -> 6, 0.5x -> -4
        return Math.Clamp((int)Math.Round((rate - 1f) * 6f), -10, 10);
    }

    private static async Task<byte[]> SynthesizeEdgeTtsAsync(string text, string voiceName, float rate, int pitchPercent, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        ws.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));

        await ws.ConnectAsync(new Uri(EdgeWssUrl), timeoutCts.Token);

        string timestamp = DateTime.UtcNow.ToString("ddd MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'");
        string configMsg =
            $"X-Timestamp:{timestamp}\r\n" +
            "Content-Type:application/json; charset=utf-8\r\n" +
            "Path:speech.config\r\n\r\n" +
            "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}";

        await SendTextAsync(ws, configMsg, timeoutCts.Token);

        int ratePct = (int)Math.Round((rate - 1f) * 100f);
        string rateStr = ratePct >= 0 ? $"+{ratePct}%" : $"{ratePct}%";
        string pitchStr = pitchPercent >= 0 ? $"+{pitchPercent}Hz" : $"{pitchPercent}Hz";
        string reqId = Guid.NewGuid().ToString("N");
        string escapedText = SecurityElement.Escape(text) ?? text;
        string lang = voiceName.Length >= 5 ? voiceName[..5] : "vi-VN";

        string ssml =
            $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='{lang}'>" +
            $"<voice name='{voiceName}'><prosody pitch='{pitchStr}' rate='{rateStr}' volume='+0%'>{escapedText}</prosody></voice></speak>";

        string ssmlMsg =
            $"X-RequestId:{reqId}\r\n" +
            "Content-Type:application/ssml+xml\r\n" +
            $"X-Timestamp:{timestamp}\r\n" +
            "Path:ssml\r\n\r\n" +
            ssml;

        await SendTextAsync(ws, ssmlMsg, timeoutCts.Token);

        using var ms = new MemoryStream();
        byte[] buffer = new byte[16384];
        while (ws.State == WebSocketState.Open && !timeoutCts.IsCancellationRequested)
        {
            var res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), timeoutCts.Token);
            if (res.MessageType == WebSocketMessageType.Close) break;

            if (res.MessageType == WebSocketMessageType.Text)
            {
                string msg = Encoding.UTF8.GetString(buffer, 0, res.Count);
                if (msg.Contains("Path:turn.end", StringComparison.OrdinalIgnoreCase)) break;
            }
            else if (res.MessageType == WebSocketMessageType.Binary && res.Count > 2)
            {
                int headerLen = (buffer[0] << 8) | buffer[1];
                int audioStart = 2 + headerLen;
                if (audioStart < res.Count)
                {
                    ms.Write(buffer, audioStart, res.Count - audioStart);
                }
            }
        }

        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None);
        }
        catch { }

        return ms.ToArray();
    }

    private static Task SendTextAsync(ClientWebSocket ws, string text, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopCurrentAudio();
    }
}
