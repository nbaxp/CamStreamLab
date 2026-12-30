using System.Diagnostics;
using System.Net.Sockets;

namespace CamStreamLab;

/// <summary>拉起随包携带的 go2rtc，只管生命周期；配置用 vendor\go2rtc\go2rtc.yaml。</summary>
internal sealed class Go2RtcHost(int rtmpPort, int httpPort, int webRtcPort) : IDisposable
{
    public const string StreamPath = "test";

    private Process? _proc;
    private string _lastError = "";

    private string LastError
    {
        get => Volatile.Read(ref _lastError);
        set => Volatile.Write(ref _lastError, value);
    }

    public bool IsRunning => _proc is { HasExited: false };
    public Process? CurrentProcess => _proc;

    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "vendor", "go2rtc", "go2rtc_windows_amd64.exe");
    public static string WorkDir => Path.GetDirectoryName(ExePath)!;

    public void Start()
    {
        if (IsRunning) return;
        if (!File.Exists(ExePath)) throw new FileNotFoundException("缺少 go2rtc_windows_amd64.exe：" + ExePath);

        try
        {
            var psi = new ProcessStartInfo(ExePath, "go2rtc.yaml")
            {
                WorkingDirectory = WorkDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            _proc = Process.Start(psi) ?? throw new InvalidOperationException("go2rtc 启动失败");
            _proc.OutputDataReceived += OnData;
            _proc.ErrorDataReceived += OnData;
            _proc.BeginOutputReadLine();
            _proc.BeginErrorReadLine();

            var deadline = Environment.TickCount64 + 8000;
            while (Environment.TickCount64 < deadline)
            {
                if (_proc.HasExited)
                    throw new InvalidOperationException("go2rtc 启动后立刻退出：" + (LastError.Length > 0 ? LastError : "查看 vendor\\go2rtc\\go2rtc.yaml"));
                if (CanConnect(rtmpPort) && CanConnect(httpPort) && CanConnect(webRtcPort)) return;
                Thread.Sleep(120);
            }
            throw new TimeoutException($"go2rtc {rtmpPort}/{httpPort}/{webRtcPort} 端口 8 秒内没起来" + (LastError.Length > 0 ? "：" + LastError : ""));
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
        if (line.Contains(" ERR ") || line.Contains("[ERROR]", StringComparison.OrdinalIgnoreCase))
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
