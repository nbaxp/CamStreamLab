using System.Diagnostics;
using System.Net.Sockets;

namespace CamStreamLab;

/// <summary>拉起随包携带的 mediamtx，只管生命周期；配置用它自带的 mediamtx.yml。</summary>
internal sealed class MediaMtxHost(int hlsPort) : IDisposable
{
    public const string StreamPath = "live/test";

    private Process? _proc;

    public bool IsRunning => _proc is { HasExited: false };
    public Process? CurrentProcess => _proc;

    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "vendor", "mediamtx", "mediamtx.exe");
    public static string WorkDir => Path.GetDirectoryName(ExePath)!;

    public void Start()
    {
        if (IsRunning) return;
        if (!File.Exists(ExePath)) throw new FileNotFoundException("缺少 mediamtx.exe：" + ExePath);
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

            _proc = Process.Start(psi) ?? throw new InvalidOperationException("mediamtx 启动失败");
            _proc.BeginOutputReadLine();
            _proc.BeginErrorReadLine();

            var deadline = Environment.TickCount64 + 8000;
            while (Environment.TickCount64 < deadline)
            {
                if (_proc.HasExited)
                    throw new InvalidOperationException("mediamtx 启动后立刻退出，检查 vendor\\mediamtx\\mediamtx.yml");
                if (CanConnect(hlsPort)) return;
                Thread.Sleep(120);
            }
            throw new TimeoutException($"mediamtx {hlsPort} 端口 8 秒内没起来");
        }
        catch
        {
            Dispose();
            throw;
        }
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
