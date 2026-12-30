using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CamStreamLab;

internal sealed class MainForm : Form
{
    private readonly bool _autoStart;

    private readonly ComboBox _cams = new();
    private readonly Button _btnRefresh = new();
    private readonly Button _btnToggle = new();
    private readonly Button _btnCopy = new();
    private readonly Button _btnBrowse = new();
    private readonly Button _btnReload = new();
    private readonly WebView2 _view = new();
    private readonly Label _viewHint = new();
    private readonly Label _status = new();
    private readonly Panel _bar = new() { Dock = DockStyle.Top, Height = 50 };
    private readonly Label _lblCam = new() { Text = "摄像头", AutoSize = true };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 500 };
    private readonly TableLayoutPanel _metrics = new() { Dock = DockStyle.Bottom, Height = 26, ColumnCount = 4, RowCount = 1 };
    private readonly Label[] _metricLabels = new Label[4];
    private readonly System.Windows.Forms.Timer _metricTick = new() { Interval = 1000 };
    private readonly (int Pid, DateTime At, TimeSpan Cpu)[] _prevCpu = new (int, DateTime, TimeSpan)[4];
    private static readonly string[] MetricNames = { "mediamtx", "SRS 8", "ZLMediaKit", "go2rtc" };

    private MediaMtxHost? _host;
    private SrsHost? _srs;
    private ZlmHost? _zlm;
    private Go2RtcHost? _go2rtc;
    private Streamer? _streamer;
    private MiniHttpServer? _web;
    private DateTime _startedAt;
    private ServiceConfig? _ports;
    private RunOptions? _options;
    private string _pageUrl = "";
    private string _webViewVersion = "";

    public MainForm(bool autoStart)
    {
        _autoStart = autoStart;
        BuildUi();
        Shown += (_, _) => OnShown();
        FormClosing += (_, _) =>
        {
            StopAll();
            _web?.Dispose();
            _web = null;
        };
        _tick.Tick += (_, _) => UpdateStatus();
        _tick.Start();
        _metricTick.Tick += (_, _) => UpdateMetrics();
        _metricTick.Start();
    }

    private void BuildUi()
    {
        Text = "CamStreamLab · 摄像头低延迟直播";
        ClientSize = new Size(1000, 720);
        MinimumSize = new Size(760, 440);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);

        // 一行操作栏：按钮全部按文字自适应宽度，不再手算像素
        _cams.DropDownStyle = ComboBoxStyle.DropDownList;

        StyleButton(_btnRefresh, "刷新", () => ReloadCameras());
        StyleButton(_btnToggle, "开始推流", Toggle);
        StyleButton(_btnCopy, "复制地址", CopyUrl);
        StyleButton(_btnBrowse, "浏览器打开", OpenInBrowser);
        StyleButton(_btnReload, "刷新画面", ReloadView);

        _bar.Controls.AddRange(new Control[] { _lblCam, _cams, _btnRefresh, _btnToggle, _btnCopy, _btnBrowse, _btnReload });

        // 底部只有一条状态栏（不是操作栏）
        _status.Dock = DockStyle.Bottom;
        _status.Height = 28;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Padding = new Padding(12, 0, 12, 0);
        _status.AutoEllipsis = true;
        _status.BackColor = SystemColors.Control;
        _status.Text = "就绪：默认用模拟画面 → 开始推流 → 窗口里四行两列自动出画面";

        _metrics.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
        for (var i = 0; i < _metricLabels.Length; i++)
        {
            _metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            var label = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AutoEllipsis = true,
                Padding = new Padding(6, 0, 6, 0),
                BackColor = SystemColors.Control,
                Text = MetricNames[i] + "  -",
            };
            _metricLabels[i] = label;
            _metrics.Controls.Add(label, i, 0);
        }

        _view.Dock = DockStyle.Fill;

        _viewHint.Dock = DockStyle.Fill;
        _viewHint.TextAlign = ContentAlignment.MiddleCenter;
        _viewHint.BackColor = Color.FromArgb(28, 28, 30);
        _viewHint.ForeColor = Color.Gainsboro;
        _viewHint.Visible = false;
        _viewHint.Text = "内嵌浏览器准备中…";

        Controls.Add(_view);
        Controls.Add(_viewHint);
        Controls.Add(_status);
        Controls.Add(_metrics);
        Controls.Add(_bar);

        _bar.Resize += (_, _) => LayoutBar();
        PerformLayout();
        LayoutBar();
    }

    private void StyleButton(Button b, string text, Action onClick)
    {
        b.Text = text;
        b.AutoSize = true;
        b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        b.Padding = new Padding(10, 0, 10, 0);
        b.MinimumSize = new Size(0, 30);
        b.UseVisualStyleBackColor = true;
        b.Click += (_, _) => onClick();
    }

    private void LayoutBar()
    {
        var width = _bar.ClientSize.Width;
        if (width < 300) return;   // 还没完成首次布局

        var h = _bar.ClientSize.Height;
        int x = 14;

        _lblCam.Location = new Point(x, (h - _lblCam.Height) / 2);
        x = _lblCam.Right + 10;

        _cams.SetBounds(x, (h - _cams.Height) / 2, 210, _cams.Height);
        x = _cams.Right + 10;

        foreach (var b in new[] { _btnRefresh, _btnToggle })
        {
            b.Location = new Point(x, (h - b.Height) / 2);
            x = b.Right + 8;
        }

        var right = width - 14;
        foreach (var b in new[] { _btnReload, _btnBrowse, _btnCopy })
        {
            b.Location = new Point(right - b.Width, (h - b.Height) / 2);
            right = b.Left - 8;
        }
    }

    private void OnShown()
    {
        try
        {
            _ports = ServiceConfig.Load();
            _options = RunOptions.Load();
        }
        catch (Exception ex)
        {
            _btnToggle.Enabled = false;
            _status.Text = "读取服务配置失败：" + ex.Message;
            return;
        }
        StartWebServer();
        InitView();
        if (!CheckVendor()) return;
        ReloadCameras();
        if (_autoStart) StartStream();
    }

    /// <summary>
    /// vendor 里的 ffmpeg / mediamtx 是二进制，没进版本库；换机器 clone 下来后需要手工放回去。
    /// 缺了就在这里说清楚，不要等点「开始推流」才报一句看不懂的错。
    /// </summary>
    private bool CheckVendor()
    {
        var missing = new List<string>();
        if (!File.Exists(Streamer.ExePath)) missing.Add("vendor\\ffmpeg.exe");
        if (!File.Exists(MediaMtxHost.ExePath)) missing.Add("vendor\\mediamtx\\mediamtx.exe");
        if (!File.Exists(SrsHost.ExePath)) missing.Add("vendor\\srs\\srs.exe");
        if (!File.Exists(ZlmHost.ExePath)) missing.Add("vendor\\zlm\\MediaServer.exe");
        if (!File.Exists(Go2RtcHost.ExePath)) missing.Add("vendor\\go2rtc\\go2rtc_windows_amd64.exe");
        if (missing.Count == 0) return true;

        _btnToggle.Enabled = false;
        _status.Text = "缺少 " + string.Join(" 和 ", missing)
                     + "（这些二进制没进版本库，按 vendor\\.gitkeep 的说明放到程序目录的 vendor\\ 下即可）";
        return false;
    }

    private void CopyUrl()
    {
        if (_pageUrl.Length == 0)
        {
            _status.Text = "地址还没生成：网页服务没起来";
            return;
        }
        Clipboard.SetText(_pageUrl);
        _status.Text = "已复制 " + _pageUrl;
    }

    private void OpenInBrowser()
    {
        if (_pageUrl.Length == 0) return;
        try { Process.Start(new ProcessStartInfo(_pageUrl) { UseShellExecute = true }); } catch { }
    }

    private void StartWebServer()
    {
        try
        {
            _web = new MiniHttpServer(_ports!.ToJson());
            _web.Start();
            _pageUrl = $"http://{LanIp()}:{_web.Port}/";
        }
        catch (Exception ex)
        {
            _web = null;
            _pageUrl = "";
            _status.Text = "网页服务没起来：" + ex.Message;
        }
    }

    private async void InitView()
    {
        try
        {
            var dataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CamStreamLab", "WebView2");
            Directory.CreateDirectory(dataDir);

            var opt = new CoreWebView2EnvironmentOptions(
                "--autoplay-policy=no-user-gesture-required --remote-debugging-port=9223");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir, opt);
            await _view.EnsureCoreWebView2Async(env);

            _view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _view.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webViewVersion = _view.CoreWebView2.Environment.BrowserVersionString ?? "";
            if (_pageUrl.Length > 0) _view.CoreWebView2.Navigate(_pageUrl);
        }
        catch (Exception ex)
        {
            _view.Visible = false;
            _viewHint.Visible = true;
            _viewHint.Text = "内嵌浏览器起不来：没装 WebView2 Runtime，或被系统策略禁用了。"
                           + "\r\n可到 https://developer.microsoft.com/microsoft-edge/webview2/ 装一下/更新一下 Runtime。"
                           + "\r\n\r\n详细错误：" + ex.Message
                           + "\r\n\r\n临时办法：点「浏览器打开」，用外部浏览器看。";
        }
    }

    private void ReloadView()
    {
        try { _view.CoreWebView2?.Reload(); } catch { }
    }

    private string WebViewSuffix() => _webViewVersion.Length > 0 ? "  ·  WebView2 " + _webViewVersion : "";

    private void ReloadCameras()
    {
        _cams.Items.Clear();
        _status.Text = "正在枚举摄像头…";
        Application.DoEvents();
        try
        {
            var list = CameraList.Enumerate(Streamer.ExePath, out var log);
            _cams.Items.Add(Streamer.SimulatedCamera);
            foreach (var name in list) _cams.Items.Add(name);
            _cams.SelectedIndex = 0;

            _status.Text = list.Count > 0
                ? $"默认模拟画面，另有 {list.Count} 个摄像头可选，点『开始推流』" + WebViewSuffix()
                : "没找到摄像头，已默认选模拟画面（点『开始推流』即可）。ffmpeg 输出：" + Clip(log, 160);
        }
        catch (Exception ex)
        {
            _status.Text = "枚举失败：" + ex.Message;
        }
    }

    private void Toggle()
    {
        if (_streamer is not null) StopAll("已停止");
        else StartStream();
    }

    private void StartStream()
    {
        if (_cams.SelectedItem is not string camName)
        {
            MessageBox.Show(this, "先选一个摄像头", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _btnToggle.Enabled = false;
        try
        {
            var p = _ports!;
            _srs ??= new SrsHost(p.SrsRtmp, p.SrsHttp, p.SrsApi);
            _srs.Start(LanIp());
            _zlm ??= new ZlmHost(p.ZlmRtmp, p.ZlmHttp, p.ZlmRtc);
            _zlm.Start(LanIp());
            _go2rtc ??= new Go2RtcHost(p.Go2RtcRtmp, p.Go2RtcHttp, p.Go2RtcWebRtc);
            _go2rtc.Start();
            _host ??= new MediaMtxHost(p.MediaMtxHls);
            _host.Start();

            var st = new Streamer();
            st.Start(camName, new (int Port, int Gop, string Path)[]
            {
                (p.MediaMtxRtmp, 30, MediaMtxHost.StreamPath),
                (p.SrsRtmp, 10, SrsHost.StreamPath),
                (p.ZlmRtmp, 30, ZlmHost.StreamPath),
                (p.Go2RtcRtmp, 30, Go2RtcHost.StreamPath),
            }, _options!);
            _streamer = st;
            _startedAt = DateTime.Now;

            _btnToggle.Text = "停止";
            LayoutBar();
            _status.Text = "推流中…";
            ReloadView();
        }
        catch (Exception ex)
        {
            StopAll("启动失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _btnToggle.Enabled = true;
        }
    }

    private void StopAll(string? note = null)
    {
        try { _streamer?.Dispose(); } catch { }
        _streamer = null;

        try { _host?.Dispose(); } catch { }
        _host = null;

        try { _srs?.Dispose(); } catch { }
        _srs = null;

        try { _zlm?.Dispose(); } catch { }
        _zlm = null;

        try { _go2rtc?.Dispose(); } catch { }
        _go2rtc = null;

        _btnToggle.Text = "开始推流";
        LayoutBar();
        _status.Text = note ?? "已停止";
        Array.Clear(_prevCpu);
        UpdateMetrics();
    }

    private void UpdateMetrics()
    {
        var procs = new Process?[] { _host?.CurrentProcess, _srs?.CurrentProcess, _zlm?.CurrentProcess, _go2rtc?.CurrentProcess };
        var now = DateTime.Now;
        for (var i = 0; i < procs.Length; i++)
        {
            try
            {
                var p = procs[i];
                if (p is null || p.HasExited)
                {
                    _metricLabels[i].Text = MetricNames[i] + "  -";
                    _prevCpu[i] = default;
                    continue;
                }
                var cpu = p.TotalProcessorTime;
                var mem = p.WorkingSet64 / (1024.0 * 1024.0);
                var prev = _prevCpu[i];
                var pct = prev.Pid == p.Id && now > prev.At
                    ? (cpu - prev.Cpu).TotalMilliseconds / ((now - prev.At).TotalMilliseconds * Environment.ProcessorCount) * 100
                    : (double?)null;
                _prevCpu[i] = (p.Id, now, cpu);
                var cpuText = pct.HasValue ? pct.Value.ToString("F1") + "%" : "-";
                _metricLabels[i].Text = $"{MetricNames[i]}  {cpuText} · {mem:F0} MB";
            }
            catch
            {
                _metricLabels[i].Text = MetricNames[i] + "  -";
                _prevCpu[i] = default;
            }
        }
    }

    private void UpdateStatus()
    {
        var s = _streamer;
        if (s is null) return;

        if (s.HasExited)
        {
            StopAll("ffmpeg 已退出：" + Clip(s.LastError, 120));
            return;
        }

        var span = DateTime.Now - _startedAt;
        var fps = s.Fps > 0 ? s.Fps.ToString("F1") : "-";
        _status.Text = $"推流中 {s.Geometry} · 输出 {fps} fps · 已运行 {span:mm\\:ss}"
                     + (_pageUrl.Length > 0 ? " · " + _pageUrl : "")
                     + WebViewSuffix()
                     + (s.LastError.Length > 0 ? " · " + Clip(s.LastError, 70) : "");
    }

    private static string LanIp()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect("223.5.5.5", 53);
            if (s.LocalEndPoint is IPEndPoint ep) return ep.Address.ToString();
        }
        catch { }

        try
        {
            var ip = Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
            if (ip is not null) return ip.ToString();
        }
        catch { }

        return "127.0.0.1";
    }

    private static string Clip(string s, int max)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length <= max ? s : s[..max] + "…";
    }
}
