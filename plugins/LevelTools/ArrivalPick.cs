using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using vatsys;

namespace LevelTools;

/// <summary>
/// 选完落地跑道自动选进场程序，规则同 vatSys SetArrivalRunway 加 vatSys 版 LevelTools 的“RNAV 优先”：
///   在配置包 Airspace.xml 为该跑道绑定的 STAR 里，取最早接入航路的一条（航路按航线展开；接入点为公共段首点，
///   没有时依次看该跑道专用段首点、过渡点）；同一接入点有 RNAV 和传统程序时用 RNAV。
///   航路在接入点之后截断，写成 “… 接入点 STAR/跑道”。没有能接入的程序时保留客户端的结果。
/// 客户端自己只看程序的第一个点，且取名称最前的一条，所以在它设好跑道之后重选。
/// 只响应本席在跑道菜单里的点击：其他席位发来的计划、手动选的 STAR 都不改。目前只用于中国大陆配置包（Z 开头）。
/// </summary>
internal static class ArrivalPick
{
    private static readonly Regex RunwayName = new(@"^\d{2}[LRC]?$");
    private static readonly Regex RouteEnd = new(@"^\w+/\d{2}[A-Z]?$");
    private static readonly Regex SpeedLevel = new(@"^[NKM]\d{3,4}[FSAM]\d{3,4}$");
    private static IDisposable? clicks;
    private static Task<Dictionary<(string Airport, string Runway), List<Star>>>? stars;

    /// <summary>一条跑道可用的 STAR 及其可能的接入点，按 vatSys 查找的先后。</summary>
    internal sealed record Star(string Name, IReadOnlyList<string> Entries);

    public static void Start(string pluginDirectory)
    {
        var profile = new DirectoryInfo(pluginDirectory).Parent?.Parent;
        if (profile == null || !profile.Name.StartsWith('Z')) return;
        stars = Task.Run(() => Load(Path.Combine(profile.FullName, "Airspace.xml"), Path.Combine(Helpers.GetNavDataFolder(), "stars.txt")));
        stars.ContinueWith(t => Dispatcher.UIThread.Post(() =>
            Errors.Add(new Exception("自动选进场不可用：" + t.Exception!.GetBaseException().Message), "高度与单位")), TaskContinuationOptions.OnlyOnFaulted);
        // 类处理程序先于菜单项自己的 Click 执行，因此排到它之后再处理
        clicks = MenuItem.ClickEvent.AddClassHandler<MenuItem>(OnClick);
    }

    public static void Stop()
    {
        clicks?.Dispose();
        clicks = null;
        stars = null;
    }

    /// <summary>客户端跑道菜单：首项为呼号，其余为跑道名。</summary>
    private static void OnClick(MenuItem item, RoutedEventArgs e)
    {
        if (e.Source != item || item.Header is not string runway || !RunwayName.IsMatch(runway)) return;
        if (item.Parent is not ContextMenu menu || menu.Items.FirstOrDefault() is not MenuItem { IsEnabled: false, Header: string title }) return;
        string callsign = title.Replace("__", "_");
        if (FDP2.GetFDRs.FirstOrDefault(f => f.Callsign == callsign) is not { } fdr || !FDP2.IsDeparted(fdr)) return;
        Dispatcher.UIThread.Post(() => Apply(fdr, runway));
    }

    private static void Apply(FDP2.FDR fdr, string runway)
    {
        if (stars is not { IsCompletedSuccessfully: true } loaded || !fdr.HavePermission || fdr.ArrivalRunway?.Name != runway) return;
        if (!loaded.Result.TryGetValue((fdr.DesAirport, runway), out var list)) return;
        if (Pick(fdr.Route, list, runway) is { } route) FDP2.ModifyRoute(fdr, route);
    }

    /// <summary>选好 STAR 的新航路；没有能接入的返回 null。</summary>
    internal static string? Pick(string route, IReadOnlyList<Star> list, string runway)
    {
        var tokens = (route ?? "").ToUpperInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (tokens.Count > 0 && RouteEnd.IsMatch(tokens[^1])) tokens.RemoveAt(tokens.Count - 1);
        var points = Expand(tokens);
        var best = list.Select(s => (Star: s, At: Joins(s, points))).Where(x => x.At >= 0)
            .OrderBy(x => x.At).ThenBy(x => IsRnav(x.Star.Name) ? 0 : 1).FirstOrDefault();
        if (best.Star == null) return null;
        var (name, token, onAirway) = points[best.At];
        var kept = tokens.Take(token + 1).ToList();
        if (onAirway) kept.Add(name); // 接入点在航线中间：前一点 航线 接入点
        kept.Add(best.Star.Name + "/" + runway);
        return string.Join(" ", kept.Where(t => t != "DCT"));
    }

    private static int Joins(Star star, List<(string Name, int Token, bool OnAirway)> points)
    {
        foreach (var entry in star.Entries)
            if (points.FindLastIndex(p => p.Name == entry) is >= 0 and var at) return at;
        return -1;
    }

    /// <summary>民航命名：结尾“数字＋字母”（BOTP2G）为 PBN，“字母＋数字”（ATVAK1）为传统程序。</summary>
    internal static bool IsRnav(string name) => name.Length >= 2 && char.IsAsciiDigit(name[^2]) && char.IsAsciiLetter(name[^1]);

    /// <summary>航路点及其在航路里的位置；航线展开出前后两点之间的点（Token 为航线的位置）。</summary>
    private static List<(string Name, int Token, bool OnAirway)> Expand(List<string> tokens)
    {
        var points = new List<(string Name, int Token, bool OnAirway)>();
        for (int i = 0; i < tokens.Count; i++)
        {
            string token = tokens[i].Split('/')[0];
            if (token == "DCT" || SpeedLevel.IsMatch(token) || (i == 0 && RouteEnd.IsMatch(tokens[i]))) continue;
            if (points.Count > 0 && i + 1 < tokens.Count && Airspace2.GetAirway(token) is { } airway)
            {
                string exit = tokens[i + 1].Split('/')[0];
                int from = airway.Intersections.FindIndex(p => p.Name == points[^1].Name), to = airway.Intersections.FindIndex(p => p.Name == exit);
                if (from >= 0 && to >= 0)
                {
                    int step = Math.Sign(to - from);
                    for (int k = from + step; step != 0 && k != to; k += step) points.Add((airway.Intersections[k].Name, i, true));
                    continue;
                }
            }
            points.Add((token, i, false));
        }
        return points;
    }

    // ---------------------------------------------------------------- 数据

    /// <summary>配置包 SystemRunways 的绑定 × NavData stars.txt。只保留绑定了的机场。</summary>
    internal static Dictionary<(string, string), List<Star>> Load(string airspace, string starFile)
    {
        var bindings = XDocument.Load(airspace).Descendants("SystemRunways").Elements("Airport")
            .Select(a => (Airport: (string?)a.Attribute("Name") ?? "", Runways: a.Elements("Runway").ToList())).ToList();
        var data = ReadStars(starFile, bindings.Select(b => b.Airport).ToHashSet());
        var result = new Dictionary<(string, string), List<Star>>();
        foreach (var (airport, runways) in bindings)
        {
            if (!data.TryGetValue(airport, out var procedures)) continue;
            foreach (var runway in runways)
            {
                string name = (string?)runway.Attribute("Name") ?? "", dataRunway = (string?)runway.Attribute("DataRunway") ?? name;
                var patterns = runway.Elements("STAR").Select(s => (string?)s.Attribute("Name")).OfType<string>().Select(p => new Regex(p)).ToList();
                result[(airport, name)] = procedures.Where(p => p.Runways.Contains(dataRunway) && patterns.Any(r => r.IsMatch(p.Name)))
                    .Select(p => new Star(p.Name, p.Entries(dataRunway))).ToList();
            }
        }
        return result;
    }

    private sealed class Procedure
    {
        public string Name = "";
        public string[] Runways = [];
        public string? Common;
        public readonly Dictionary<string, string> ByRunway = new();
        public readonly List<string> Transitions = [];

        public List<string> Entries(string runway)
        {
            var list = new List<string>();
            if (Common != null) list.Add(Common);
            if (ByRunway.TryGetValue(runway, out var first)) list.Add(first);
            list.AddRange(Transitions);
            return list;
        }
    }

    /// <summary>
    /// stars.txt：[机场] 段内 “T 名称 名称 跑道,跑道”，随后各行 “程序 航路点 高度 跑道 纬度 经度”；跑道为 --- 是公共段，
    /// “过渡点.程序” 是过渡，/ 开头的是航向 / 航迹段，高度后另有带 / 的速度限制时后面各列顺延。
    /// </summary>
    private static Dictionary<string, List<Procedure>> ReadStars(string path, HashSet<string> airports)
    {
        var result = new Dictionary<string, List<Procedure>>();
        Dictionary<string, Procedure>? current = null;
        List<Procedure> list = [];
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[')
            {
                string airport = line.Trim('[', ']', ' ');
                current = airports.Contains(airport) ? new() : null;
                if (current != null) result[airport] = list = [];
                continue;
            }
            if (current == null) continue;
            var f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (f[0] == "T")
            {
                if (f.Length < 4 || current.ContainsKey(f[1])) continue;
                var p = new Procedure { Name = f[1], Runways = f[3].Split(',') };
                current[f[1]] = p;
                list.Add(p);
                continue;
            }
            int shift = f.Length > 2 && f[2].Contains('/') ? 1 : 0;
            if (f.Length < 6 + shift || f[1][0] == '/' || !double.TryParse(f[4 + shift], CultureInfo.InvariantCulture, out _)) continue;
            int dot = f[0].IndexOf('.');
            if (!current.TryGetValue(f[0][(dot + 1)..], out var star)) continue;
            if (dot >= 0)
            {
                if (!star.Transitions.Contains(f[0][..dot])) star.Transitions.Add(f[0][..dot]);
            }
            else if (f[3 + shift] == "---") star.Common ??= f[1];
            else
                foreach (var runway in f[3 + shift].Split(',')) star.ByRunway.TryAdd(runway, f[1]);
        }
        return result;
    }
}
