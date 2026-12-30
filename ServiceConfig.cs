using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CamStreamLab;

/// <summary>
/// 端口唯一来源：直接读 vendor 下各服务的配置文件，页面和推流地址都由这里派生。
/// </summary>
internal sealed record ServiceConfig(
    int MediaMtxRtmp, int MediaMtxHls, int MediaMtxWebRtc,
    int SrsRtmp, int SrsHttp, int SrsApi,
    int ZlmRtmp, int ZlmHttp, int ZlmRtc,
    int Go2RtcRtmp, int Go2RtcHttp, int Go2RtcWebRtc)
{
    public static ServiceConfig Load()
    {
        var mtx = Read("mediamtx", "mediamtx.yml");
        var srs = Read("srs", "srs.conf");
        var zlm = Read("zlm", "config.ini");
        var g2 = Read("go2rtc", "go2rtc.yaml");

        return new ServiceConfig(
            MtxAddress(mtx, "rtmpAddress", "mediamtx.yml", "RTMP"),
            MtxAddress(mtx, "hlsAddress", "mediamtx.yml", "HLS"),
            MtxAddress(mtx, "webrtcAddress", "mediamtx.yml", "WebRTC"),
            SrsSection(srs, "rtmp", "SRS RTMP"),
            SrsSection(srs, "http_server", "SRS HTTP-FLV"),
            SrsSection(srs, "http_api", "SRS API/WHEP"),
            ZlmSection(zlm, "rtmp", "ZLMediaKit RTMP"),
            ZlmSection(zlm, "http", "ZLMediaKit HTTP"),
            ZlmSection(zlm, "rtc", "ZLMediaKit RTC"),
            G2Section(g2, "rtmp", "go2rtc RTMP"),
            G2Section(g2, "api", "go2rtc HTTP API"),
            G2Section(g2, "webrtc", "go2rtc WebRTC"));
    }

    public string ToJson() => JsonSerializer.Serialize(new
    {
        mediamtxWebRtc = MediaMtxWebRtc,
        mediamtxHls = MediaMtxHls,
        srsWebRtc = SrsApi,
        srsFlv = SrsHttp,
        zlmWebRtc = ZlmHttp,
        zlmFlv = ZlmHttp,
        go2rtcWebRtc = Go2RtcHttp,
        go2rtcFlv = Go2RtcHttp,
    });

    private static string[] Read(string dir, string file) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "vendor", dir, file));

    private static int MtxAddress(string[] lines, string key, string file, string label)
    {
        foreach (var line in lines)
        {
            var s = line.Trim();
            if (s.StartsWith('#') || !s.StartsWith(key + ":", StringComparison.Ordinal)) continue;
            return ParsePort(s[(key.Length + 1)..].Trim(), file, label);
        }
        throw new InvalidOperationException($"{file} 缺少 {key}（{label} 端口）");
    }

    private static int SrsSection(string[] lines, string section, string label)
    {
        var start = Array.FindIndex(lines, l => l.Trim() == section + " {");
        if (start < 0) throw new InvalidOperationException($"srs.conf 缺少 {section} 段（{label} 端口）");
        for (var i = start + 1; i < lines.Length && lines[i].Trim() != "}"; i++)
        {
            var m = Regex.Match(lines[i], @"^\s*listen\s+(\d+)\s*;");
            if (m.Success) return ParsePort(m.Groups[1].Value, "srs.conf", label);
        }
        throw new InvalidOperationException($"srs.conf 的 {section} 段缺少 listen（{label} 端口）");
    }

    private static int ZlmSection(string[] lines, string section, string label)
    {
        var start = Array.FindIndex(lines, l => l.Trim() == "[" + section + "]");
        if (start < 0) throw new InvalidOperationException($"config.ini 缺少 [{section}] 段（{label} 端口）");
        for (var i = start + 1; i < lines.Length && !lines[i].Trim().StartsWith('['); i++)
        {
            var s = lines[i].Trim();
            if (s.StartsWith("port=", StringComparison.Ordinal))
                return ParsePort(s[5..], "config.ini", label);
        }
        throw new InvalidOperationException($"config.ini 的 [{section}] 段缺少 port（{label} 端口）");
    }

    private static int G2Section(string[] lines, string section, string label)
    {
        var start = Array.FindIndex(lines, l => l.Trim() == section + ":");
        if (start < 0) throw new InvalidOperationException($"go2rtc.yaml 缺少 {section} 段（{label} 端口）");
        for (var i = start + 1; i < lines.Length && lines[i].Length > 0 && !char.IsLetter(lines[i][0]); i++)
        {
            var s = lines[i].Trim();
            if (s.StartsWith("listen:", StringComparison.Ordinal))
                return ParsePort(s[7..].Trim(), "go2rtc.yaml", label);
        }
        throw new InvalidOperationException($"go2rtc.yaml 的 {section} 段缺少 listen（{label} 端口）");
    }

    private static int ParsePort(string value, string file, string label)
    {
        var port = value.Trim().TrimStart(':').Trim();
        if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 65535)
            throw new InvalidOperationException($"{file} 的 {label} 端口无效：{value}");
        return n;
    }
}
