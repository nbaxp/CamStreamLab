using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace CamStreamLab;

/// <summary>
/// 极简静态服务：只负责把内嵌的对比页发出去，不引 ASP.NET、不要 URL ACL。
/// </summary>
internal sealed class MiniHttpServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly Dictionary<string, (string Type, byte[] Body)> _files = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _running;

    public int Port { get; private set; }

    public MiniHttpServer(string portsJson)
    {
        _listener = new TcpListener(IPAddress.Any, 0);
        var html = Encoding.UTF8.GetString(Load("CamStreamLab.web.compare.html")).Replace("__PORTS__", portsJson);
        var page = Encoding.UTF8.GetBytes(html);
        _files["/"] = ("text/html; charset=utf-8", page);
        _files["/compare.html"] = ("text/html; charset=utf-8", page);
        _files["/hls.min.js"] = ("application/javascript; charset=utf-8", Load("CamStreamLab.web.hls.min.js"));
        _files["/mpegts.min.js"] = ("application/javascript; charset=utf-8", Load("CamStreamLab.web.mpegts.min.js"));
    }

    private static byte[] Load(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
                      ?? throw new InvalidOperationException("缺少内嵌资源 " + name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public void Start()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _running = true;
        new Thread(AcceptLoop) { IsBackground = true, Name = "CamStreamLab-http" }.Start();
    }

    private void AcceptLoop()
    {
        while (_running)
        {
            TcpClient client;
            try { client = _listener.AcceptTcpClient(); }
            catch { break; }
            _ = Task.Run(() => Serve(client));
        }
    }

    private void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 4000;
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

                var requestLine = reader.ReadLine();
                if (string.IsNullOrEmpty(requestLine)) return;

                var parts = requestLine.Split(' ');
                var path = parts.Length > 1 ? parts[1] : "/";
                var q = path.IndexOf('?');
                if (q >= 0) path = path[..q];

                while (true)
                {
                    var line = reader.ReadLine();
                    if (string.IsNullOrEmpty(line)) break;
                }

                if (!_files.TryGetValue(path, out var file))
                {
                    var body = Encoding.ASCII.GetBytes("404");
                    var head = Encoding.ASCII.GetBytes($"HTTP/1.1 404 Not Found\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                    stream.Write(head, 0, head.Length);
                    stream.Write(body, 0, body.Length);
                    stream.Flush();
                    return;
                }

                var header = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: {file.Type}\r\nContent-Length: {file.Body.Length}\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n");
                stream.Write(header, 0, header.Length);
                stream.Write(file.Body, 0, file.Body.Length);
                stream.Flush();
            }
            catch { }
        }
    }

    public void Dispose()
    {
        _running = false;
        try { _listener.Stop(); } catch { }
    }
}
