using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace NovaDM.Media;

/// <summary>Direct FFmpeg jobs: copy an HLS/DASH/direct stream into a file, or merge separate video and audio files.</summary>
public sealed class FfmpegService
{
    private static readonly Regex DurationRegex =
        new(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)", RegexOptions.Compiled);

    public async Task<string> GetVersionAsync(CancellationToken ct = default)
    {
        var result = await ProcessRunner.RunCaptureAsync(ToolLocator.FfmpegPath, new[] { "-version" }, ct);
        string first = result.StdOut.Split('\n').FirstOrDefault()?.Trim() ?? "";
        return first;
    }

    /// <summary>Downloads an .m3u8 / .mpd / direct media URL by stream copy (no re-encoding).</summary>
    public async Task<MediaDownloadResult> DownloadStreamAsync(
        string url,
        string outputPath,
        MediaNetworkOptions? network = null,
        IProgress<MediaProgress>? progress = null,
        CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"
        };

        if (!string.IsNullOrWhiteSpace(network?.UserAgent))
        {
            args.Add("-user_agent");
            args.Add(network.UserAgent);
        }

        var headers = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(network?.Referer)) headers.Append("Referer: ").Append(network.Referer).Append("\r\n");
        if (!string.IsNullOrWhiteSpace(network?.Cookie)) headers.Append("Cookie: ").Append(network.Cookie).Append("\r\n");
        if (headers.Length > 0)
        {
            args.Add("-headers");
            args.Add(headers.ToString());
        }

        args.Add("-i");
        args.Add(url);
        args.AddRange(new[] { "-c", "copy" });

        return await RunToFileAsync(args, outputPath, progress, ct);
    }

    /// <summary>Muxes one video file and one audio file into a single file without re-encoding.</summary>
    public async Task<MediaDownloadResult> MergeAsync(
        string videoPath,
        string audioPath,
        string outputPath,
        IProgress<MediaProgress>? progress = null,
        CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-i", videoPath, "-i", audioPath,
            "-map", "0:v:0", "-map", "1:a:0",
            "-c", "copy"
        };
        return await RunToFileAsync(args, outputPath, progress, ct);
    }

    // ------------------------------------------------------------------ core runner
    private async Task<MediaDownloadResult> RunToFileAsync(
        List<string> inputAndCodecArgs,
        string outputPath,
        IProgress<MediaProgress>? progress,
        CancellationToken ct)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        Directory.CreateDirectory(directory);

        string extension = Path.GetExtension(outputPath);
        string tempPath = Path.Combine(directory, Path.GetFileNameWithoutExtension(outputPath) + ".novadm" + extension);

        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-nostats", "-loglevel", "info", "-progress", "pipe:1" };
        args.AddRange(inputAndCodecArgs);
        if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".m4a", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(new[] { "-movflags", "+faststart" });
        }
        args.Add(tempPath);

        // Parser state
        var gate = new object();
        double durationSeconds = 0;
        double outSeconds = 0;
        long totalSize = 0;
        double speedFactor = 0;
        long lastSize = 0;
        long lastTick = Environment.TickCount64;
        double bytesPerSecond = 0;
        var tail = new Queue<string>();

        void OnStdOut(string line)
        {
            lock (gate)
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) return;
                string key = line[..eq];
                string value = line[(eq + 1)..].Trim();

                switch (key)
                {
                    case "out_time_us":
                    case "out_time_ms": // both are in microseconds
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var micro))
                            outSeconds = Math.Max(0, micro / 1_000_000d);
                        break;
                    case "total_size":
                        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
                            totalSize = size;
                        break;
                    case "speed":
                        speedFactor = double.TryParse(value.TrimEnd('x'), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var sp) ? sp : 0;
                        break;
                    case "progress":
                        long now = Environment.TickCount64;
                        double dt = (now - lastTick) / 1000d;
                        if (dt > 0.2)
                        {
                            double instant = Math.Max(0, (totalSize - lastSize) / dt);
                            bytesPerSecond = bytesPerSecond <= 0 ? instant : bytesPerSecond * 0.6 + instant * 0.4;
                            lastSize = totalSize;
                            lastTick = now;
                        }

                        double percent = durationSeconds > 0 ? Math.Min(99, outSeconds * 100 / durationSeconds) : 0;
                        TimeSpan? eta = durationSeconds > 0 && speedFactor > 0.01
                            ? TimeSpan.FromSeconds(Math.Max(0, (durationSeconds - outSeconds) / speedFactor))
                            : null;
                        progress?.Report(new MediaProgress(
                            MediaStage.Downloading, percent, totalSize, -1, (long)bytesPerSecond, eta,
                            durationSeconds > 0 ? null : $"{TimeSpan.FromSeconds(outSeconds):hh\\:mm\\:ss} processed"));
                        break;
                }
            }
        }

        void OnStdErr(string line)
        {
            lock (gate)
            {
                if (durationSeconds <= 0)
                {
                    var m = DurationRegex.Match(line);
                    if (m.Success)
                    {
                        durationSeconds =
                            int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 +
                            int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60 +
                            double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    }
                }
                tail.Enqueue(line);
                while (tail.Count > 8) tail.Dequeue();
            }
        }

        progress?.Report(new MediaProgress(MediaStage.Starting, 0, 0, -1, 0, null, "Starting FFmpeg"));

        int exitCode;
        try
        {
            exitCode = await ProcessRunner.RunAsync(ToolLocator.FfmpegPath, args, OnStdOut, OnStdErr, ct);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }

        if (exitCode != 0)
        {
            TryDelete(tempPath);
            string detail;
            lock (gate) detail = string.Join(Environment.NewLine, tail);
            throw new MediaToolException($"FFmpeg failed (exit code {exitCode}).{Environment.NewLine}{detail}".Trim());
        }

        File.Move(tempPath, outputPath, overwrite: true);
        long finalSize = new FileInfo(outputPath).Length;
        progress?.Report(new MediaProgress(MediaStage.Completed, 100, finalSize, finalSize, 0, TimeSpan.Zero));
        return new MediaDownloadResult(outputPath, finalSize);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}