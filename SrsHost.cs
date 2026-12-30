using System.Diagnostics;
using System.Net.Sockets;

namespace CamStreamLab;

/// <summary>拉起随包携带的 SRS 8，只管生命周期；配置用 vendor\srs\srs.conf。</summary>
internal sealed class SrsHost(int rtmpPort, int httpPort, int apiPort) : IDisposable
{
    public const string StreamPath = "live/test";

    private Process? _proc;
    private string _lastError = "";

    private string LastError
    {
        get => Volatile.Read(ref _lastError);
        set => Volatile.Write(ref _lastError, value);
    }

    public bool IsRunning => _proc is { HasExited: false };
    public Process? CurrentProcess => _proc;

    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "vendor", "srs", "srs.exe");
    public static string WorkDir => Path.GetDirectoryName(ExePath)!;

    public void Start(string candidate)
    {
        if (IsRunning) return;
        if (!File.Exists(ExePath)) throw new FileNotFoundException("缺少 srs.exe：" + ExePath);
        LastError = "";
        // SRS 默认在 ./objs/srs.pid 写 pid 文件；目录缺失或上次异常退出留下的 pid 都会以 code=1034 立刻退出
        var objs = Path.Combine(WorkDir, "objs");
        Directory.CreateDirectory(objs);
        var pidFile = Path.Combine(objs, "srs.pid");
        if (File.Exists(pidFile)) File.Delete(pidFile);

        try
        {
            var psi = new ProcessStartInfo(ExePath)
            {
                WorkingDirectory = WorkDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("srs.conf");
            psi.Environment["CANDIDATE"] = candidate;

            _proc = Process.Start(psi) ?? throw new InvalidOperationException("SRS 启动失败");
            _proc.OutputDataReceived += OnData;
            _proc.ErrorDataReceived += OnData;
            _proc.BeginOutputReadLine();
            _proc.BeginErrorReadLine();

            var deadline = Environment.TickCount64 + 8000;
            while (Environment.TickCount64 < deadline)
            {
                if (_proc.HasExited)
                    throw new InvalidOperationException("SRS 启动后立刻退出：" + (LastError.Length > 0 ? LastError : "查看 vendor\\srs\\srs.conf"));
                if (CanConnect(rtmpPort) && CanConnect(httpPort) && CanConnect(apiPort)) return;
                Thread.Sleep(120);
            }
            throw new TimeoutException($"SRS {rtmpPort}/{httpPort}/{apiPort} 端口 8 秒内没起来" + (LastError.Length > 0 ? "：" + LastError : ""));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OnData(object sender, DataReceivedEventArgs e)
    {
        if (e.Data is null) return;
        var line = e.Data.Trim();
        if (line.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase))
            LastError = line;
    }

    private static bool CanConnect(int port)
    {
        try
        {
            using var c = new TcpClient();
            return c.ConnectAsync("127.0.0.1", port).Wait(200) && c.Connected;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        try
        {
            if (_proc is { HasExited: false })
            {
                _proc.Kill(entireProcessTree: true);
                _proc.WaitForExit(3000);
            }
        }
        catch { }
        finally
        {
            _proc?.Dispose();
            _proc = null;
        }
    }
}
