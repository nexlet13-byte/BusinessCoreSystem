using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace BusinessCore.BrowserTests;

/// <summary>
/// 画面の JavaScript（wwwroot/js）がテストで実行された範囲を、V8 のカバレッジ（Chromium の DevTools）で集める。
/// ページを開くたびに計測を始め、閉じる前に回収して、ファイルごとに「どの文字が実行されたか」を足し込む。
/// 行（C0）は「実行された文字がある行」、分岐（C1）は V8 の「ブロック」単位で数える。
/// </summary>
public sealed class JsCoverage
{
    private readonly object _gate = new();
    private readonly Dictionary<string, FileCoverage> _files = [];

    /// <summary>
    /// ページの JavaScript の計測を始める。Playwright の公開 API（.NET 版）にはカバレッジがないため、
    /// 内部のチャンネル（Node 版の page.coverage と同じ仕組み）を呼ぶ。
    /// 画面を移動しても計測値が残るよう、ブラウザは RenderDocument を無効にして起動する（BrowserAppFixture）。
    /// </summary>
    public static async Task<IAsyncDisposable> StartAsync(IPage page, JsCoverage owner, string baseUrl)
    {
        var channel = GetChannel(page);
        var startParams = Activator.CreateInstance(ProtocolType("PageStartJSCoverageParams"))!;
        SetProperty(startParams, "ResetOnNavigation", false);
        SetProperty(startParams, "ReportAnonymousScripts", false);
        await (Task)channel.GetType().GetMethod("StartJSCoverageAsync")!.Invoke(channel, [startParams, Activator.CreateInstance(ProtocolType("TimeoutOptions"))])!;
        return new Handle(owner, channel, baseUrl);
    }

    private static Type ProtocolType(string name) => typeof(IPage).Assembly.GetType("Microsoft.Playwright.Protocol." + name)!;

    private static object GetChannel(IPage page)
    {
        var ownerType = typeof(IPage).Assembly.GetType("Microsoft.Playwright.Impl.ChannelOwner")!;
        return ownerType.GetField("_channel", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
    }

    private static void SetProperty(object target, string name, object value) => target.GetType().GetProperty(name)!.SetValue(target, value);

    private static object? Get(object target, string name) => target.GetType().GetProperty(name)!.GetValue(target);

    private async Task StopAsync(object channel, string baseUrl)
    {
        var stopParams = Activator.CreateInstance(ProtocolType("PageStopJSCoverageParams"))!;
        var task = (Task)channel.GetType().GetMethod("StopJSCoverageAsync")!.Invoke(channel, [stopParams, Activator.CreateInstance(ProtocolType("TimeoutOptions"))])!;
        await task;
        var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
        foreach (var entry in (IEnumerable)Get(result, "Entries")!)
        {
            var url = (string?)Get(entry, "Url") ?? string.Empty;
            if (!url.StartsWith(baseUrl, StringComparison.Ordinal) || !url.Contains("/js/", StringComparison.Ordinal) || url.Contains("/lib/", StringComparison.Ordinal))
            {
                continue;
            }

            var name = new Uri(url).AbsolutePath;
            // ブラウザが閉じる途中などで、スクリプトの中身を取れないことがある。その場合は数えない（片付けで落ちないように）。
            if (Get(entry, "Source") is not string source)
            {
                continue;
            }

            var counts = new int[source.Length];
            Array.Fill(counts, -1);
            var ranges = new List<(int Start, int End, int Count, bool FunctionRoot)>();
            foreach (var function in (IEnumerable)Get(entry, "Functions")!)
            {
                var first = true;
                foreach (var range in (IEnumerable)Get(function, "Ranges")!)
                {
                    ranges.Add(((int)Get(range, "StartOffset")!, (int)Get(range, "EndOffset")!, (int)Get(range, "Count")!, first));
                    first = false;
                }
            }

            ranges.Sort((x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : y.End.CompareTo(x.End));

            lock (_gate)
            {
                if (!_files.TryGetValue(name, out var file))
                {
                    file = new FileCoverage(source.Length);
                    _files[name] = file;
                }

                foreach (var (start, end, count, functionRoot) in ranges)
                {
                    for (var i = start; i < Math.Min(end, source.Length); i++)
                    {
                        counts[i] = count;
                    }

                    var key = (start, end);
                    file.Blocks[key] = Math.Max(file.Blocks.GetValueOrDefault(key), count);
                    if (functionRoot)
                    {
                        file.FunctionRoots.Add(key);
                    }
                }

                for (var i = 0; i < source.Length; i++)
                {
                    if (counts[i] >= 0)
                    {
                        file.Chars[i] = (sbyte)Math.Max(file.Chars[i], counts[i] > 0 ? 1 : 0);
                    }
                }
            }
        }
    }

    /// <summary>集計結果を lcov 形式で書き出す（reportgenerator で .NET の結果と一緒にまとめられる）。</summary>
    public string ToLcov(string jsDirectory)
    {
        var sb = new StringBuilder();
        lock (_gate)
        {
            foreach (var path in Directory.GetFiles(jsDirectory, "*.js").OrderBy(p => p, StringComparer.Ordinal))
            {
                var name = "/js/" + Path.GetFileName(path);
                var source = File.ReadAllText(path);
                _files.TryGetValue(name, out var file);
                sb.Append("TN:\nSF:").Append(path).Append('\n');

                var lineStarts = new List<int> { 0 };
                for (var i = 0; i < source.Length; i++)
                {
                    if (source[i] == '\n')
                    {
                        lineStarts.Add(i + 1);
                    }
                }

                int LineOf(int offset)
                {
                    var index = lineStarts.BinarySearch(offset);
                    return (index >= 0 ? index : ~index - 1) + 1;
                }

                var lines = source.Split('\n');
                var covered = 0;
                var total = 0;
                for (var li = 0; li < lines.Length; li++)
                {
                    var line = lines[li].TrimEnd('\r');
                    var code = System.Text.RegularExpressions.Regex.Replace(line, "//.*$", string.Empty).Trim();
                    if (code.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(code, @"^[\}\)\]\{;,\s]+$"))
                    {
                        continue;
                    }

                    var ok = false;
                    var failed = false;
                    if (file is not null)
                    {
                        for (var i = 0; i < line.Length; i++)
                        {
                            if (char.IsWhiteSpace(line[i]))
                            {
                                continue;
                            }

                            var cv = file.Chars[lineStarts[li] + i];
                            if (cv == 0)
                            {
                                failed = true;
                            }
                            else if (cv == 1)
                            {
                                ok = true;
                            }
                        }
                    }

                    total++;
                    var hit = ok && !failed;
                    covered += hit ? 1 : 0;
                    sb.Append("DA:").Append(li + 1).Append(',').Append(hit ? 1 : 0).Append('\n');
                }

                sb.Append("LF:").Append(total).Append("\nLH:").Append(covered).Append('\n');

                var branches = 0;
                var branchesHit = 0;
                if (file is not null)
                {
                    foreach (var ((start, end), count) in file.Blocks.OrderBy(b => b.Key.Start))
                    {
                        if (file.FunctionRoots.Contains((start, end)))
                        {
                            continue;
                        }

                        branches++;
                        branchesHit += count > 0 ? 1 : 0;
                        sb.Append("BRDA:").Append(LineOf(start)).Append(",0,").Append(branches).Append(',').Append(count > 0 ? 1 : 0).Append('\n');
                    }
                }

                sb.Append("BRF:").Append(branches).Append("\nBRH:").Append(branchesHit).Append("\nend_of_record\n");
            }
        }

        return sb.ToString();
    }

    private sealed class FileCoverage(int length)
    {
        public sbyte[] Chars { get; } = Enumerable.Repeat((sbyte)-1, length).ToArray();

        public Dictionary<(int Start, int End), int> Blocks { get; } = [];

        public HashSet<(int Start, int End)> FunctionRoots { get; } = [];
    }

    private sealed class Handle(JsCoverage owner, object channel, string baseUrl) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await owner.StopAsync(channel, baseUrl);
    }
}
