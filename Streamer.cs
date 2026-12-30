using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CamStreamLab;

/// <summary>
/// ffmpeg 自己采集 dshow 并编码推 RTMP。
/// 时间戳由 ffmpeg 掌握：摄像头实际帧率低于 30 时由它补重复帧，流的时间轴始终和真实时间一致，
/// 不会出现「6 秒的流要播 20 秒」那种慢动作。也不再需要 OpenCV，摄像头只被这一个进程打开。
/// </summary>
internal sealed class Streamer : IDisposable
{
    private static readonly Regex FpsRx = new(@"fps=\s*([\d.]+)", RegexOptions.Compiled);

    private Process? _proc;
    private double _fps;
    private string _lastError = "";

    public const string SimulatedCamera = "模拟：毫秒时间码测试画面";

    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "vendor", "ffmpeg.exe");

    public string LastError
    {
        get => Volatile.Read(ref _lastError);
        private set => Volatile.Write(ref _lastError, value);
    }
    public double Fps
    {
        get => Volatile.Read(ref _fps);
        private set => Interlocked.Exchange(ref _fps, value);
    }
    public string Geometry { get; private set; } = "设备默认";

    public bool HasExited
    {
        get
        {
            try { return _proc is null || _proc.HasExited; }
            catch { return true; }
        }
    }

    public void Start(string cameraName, IReadOnlyList<(int Port, int Gop, string Path)> targets, RunOptions options)
    {
        if (!File.Exists(ExePath)) throw new FileNotFoundException("缺少 ffmpeg.exe：" + ExePath);
        Fps = 0;
        LastError = "";

        // 模拟源不需要 dshow 格式回退
        if (cameraName == SimulatedCamera)
        {
            if (StartOnce(cameraName, null, 0, targets, options, out var simErr))
                return;
            throw new InvalidOperationException("ffmpeg 起不来：" + simErr);
        }

        // 先按 720p30 打开；设备不支持这个组合时退回它自己的默认格式
        if (StartOnce(cameraName, "1280x720", 30, targets, options, out var first))
            return;

        var firstErr = first;
        if (StartOnce(cameraName, null, 0, targets, options, out var second))
            return;

        throw new InvalidOperationException("ffmpeg 起不来：" + (second.Length > 0 ? second : firstErr));
    }

    private bool StartOnce(string cam, string? size, int fps, IReadOnlyList<(int Port, int Gop, string Path)> targets,
        RunOptions o, out string error)
    {
        error = string.Empty;

        var args = new List<string> { "-hide_banner", "-loglevel", "warning", "-stats" };
        var outs = string.Concat(targets.Select((_, i) => $"[v{i}]"));
        if (cam == SimulatedCamera)
        {
            args.AddRange(new[] { "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=30" });
            var draw = "drawtext=text='%{pts\\:hms}':fontsize=72:fontcolor=white:box=1:boxcolor=black@0.7:x=150:y=40";
            args.AddRange(new[] { "-filter_complex", draw + ",split=" + targets.Count + outs });
        }
        else
        {
            args.AddRange(new[] { "-f", "dshow", "-rtbufsize", "256M" });
            if (fps > 0) { args.Add("-framerate"); args.Add(fps.ToString(CultureInfo.InvariantCulture)); }
            if (size is not null) { args.Add("-video_size"); args.Add(size); }
            args.Add("-i");
            args.Add("video=" + cam);
            args.AddRange(new[] { "-filter_complex", "split=" + targets.Count + outs });
        }
        args.AddRange(o.Expand(targets));

        var psi = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        var p = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg 启动失败");

        var gotStats = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tail = new StringBuilder();

        var reader = new Thread(() =>
        {
            try
            {
                string? line;
                while ((line = p.StandardError.ReadLine()) is not null)
                {
                    if (line.Contains("frame="))
                    {
                        var m = FpsRx.Match(line);
                        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float,
                                CultureInfo.InvariantCulture, out var v) && v > 0)
                        {
                            Fps = v;
                        }
                        gotStats.TrySetResult(true);
                    }
                    else if (line.Trim().Length > 0)
                    {
                        // 只留下真正的错误；deprecated pixel format 这类无害告警不进状态栏
                        var t = line.Trim();
                        if (t.Contains("Error") || t.Contains("error") || t.Contains("Invalid")
                            || t.Contains("failed") || t.Contains("Failed") || t.Contains("Unable")
                            || t.Contains("Could not") || t.Contains("No such") || t.Contains("not found"))
                        {
                            tail.Clear();
                            tail.Append(t);
                            LastError = t;
                        }
                    }
                }
            }
            catch { }
            gotStats.TrySetResult(false);
        })
        { IsBackground = true, Name = "CamStreamLab-ffmpeg-log" };
        reader.Start();

        var gotFrame = gotStats.Task.Wait(6000) && gotStats.Task.Result;
        if (p.HasExited || !gotFrame)
        {
            error = LastError.Length > 0 ? LastError : tail.ToString();
            if (error.Length == 0) error = "6 秒内未收到视频帧";
            Kill(p);
            return false;
        }

        _proc = p;
        Geometry = cam == SimulatedCamera ? "1280x720 模拟" : (size ?? "设备默认");
        return true;
    }

    public void Dispose()
    {
        var p = _proc;
        _proc = null;
        if (p is null) return;
        Kill(p);
    }

    private static void Kill(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(2000);
            }
        }
        catch { }
        finally
        {
            try { p.Dispose(); } catch { }
        }
    }
}
