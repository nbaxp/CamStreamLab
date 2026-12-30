using System.Diagnostics;
using System.Text.RegularExpressions;

namespace CamStreamLab;

/// <summary>用 ffmpeg -list_devices 枚举 DirectShow 视频设备（顺序与 OpenCV 的 DSHOW 索引一致）。</summary>
internal static class CameraList
{
    public static List<string> Enumerate(string ffmpegPath, out string rawLog)
    {
        var names = new List<string>();
        rawLog = string.Empty;

        var psi = new ProcessStartInfo(ffmpegPath)
        {
            Arguments = "-hide_banner -list_devices true -f dshow -i dummy",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        using var p = Process.Start(psi);
        if (p is null) return names;

        rawLog = p.StandardError.ReadToEnd();
        p.WaitForExit(8000);

        if (string.IsNullOrWhiteSpace(rawLog))
            rawLog = p.StandardOutput.ReadToEnd();

        foreach (Match m in Regex.Matches(rawLog, "\"([^\"]+)\"\\s+\\(video\\)"))
        {
            var name = m.Groups[1].Value.Trim();
            if (name.Length > 0 && !names.Contains(name)) names.Add(name);
        }
        return names;
    }
}
