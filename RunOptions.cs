using System.Globalization;
using System.Text.Json;

namespace CamStreamLab;

/// <summary>
/// 编码参数数组，来自运行目录的 appsettings.json；推流目标由 ServiceConfig 与推流目标决定。
/// </summary>
internal sealed record RunOptions(IReadOnlyList<string> Args)
{
    public static RunOptions Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var args = doc.RootElement.GetProperty("ffmpegOutput").EnumerateArray()
            .Select(x => x.ValueKind == JsonValueKind.String
                ? x.GetString()!
                : throw new InvalidOperationException("ffmpegOutput 必须是字符串数组"))
            .ToArray();
        return new RunOptions(args);
    }

    public IEnumerable<string> Expand(IReadOnlyList<(int Port, int Gop, string Path)> targets)
    {
        for (var i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            yield return "-map";
            yield return $"[v{i}]";
            foreach (var arg in Args)
            {
                var r = arg.Replace("{gop}", t.Gop.ToString(CultureInfo.InvariantCulture));
                if (r.Contains('{') || r.Contains('}'))
                    throw new InvalidOperationException("ffmpegOutput 存在未替换的占位符：" + arg);
                yield return r;
            }
            yield return "-f";
            yield return "flv";
            yield return $"rtmp://127.0.0.1:{t.Port}/{t.Path}";
        }
    }
}
