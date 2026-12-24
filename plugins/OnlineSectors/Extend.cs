using vatsys;

namespace OnlineSectors;

/// <summary>
/// 手动扩展的扇区（窗口 → 扩展扇区）：在窗口里勾选，或在“自己写”里输入。
/// 勾选的扇区连同下属扇区加进管辖扇区（其他在线管制员持有的除外），连线时管制员信息多一行 “EXTEND T33 T34”。
/// 自己写的词是扇区名时等同勾选，不是的只写进这一行。只在本次运行有效，断线重连仍保留。
/// 配置包目录的 OnlineSectors.txt 写 extend=on 才提供（目前是 RJJJ、RCAA）。
/// </summary>
internal static class Extend
{
    private const string Prefix = "EXTEND";
    private static readonly HashSet<string> ticked = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>由这里加进管辖扇区的，取消勾选时只收回这些，不动席位本来就有的。</summary>
    private static readonly HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);
    private static string LineFile => Path.Combine(Helpers.GetClientDataFolder(), "OnlineSectors", "extend-line.txt");
    /// <summary>上次写进管制员信息的那一行。存盘，因为连接窗口可能把它连同信息一起记住，下次运行要能去掉。</summary>
    private static string written = "";
    private static bool syncing;

    public static bool Available { get; private set; }
    public static string Text { get; private set; } = "";
    public static event Action? Changed;

    /// <param name="pluginDirectory">插件目录：&lt;配置包&gt;\CanPlugins\OnlineSectors。</param>
    public static void Load(string pluginDirectory)
    {
        try
        {
            var profile = new DirectoryInfo(pluginDirectory).Parent?.Parent;
            var options = profile == null ? "" : Path.Combine(profile.FullName, "OnlineSectors.txt");
            Available = File.Exists(options) && File.ReadAllLines(options).Any(l => l.Replace(" ", "") == "extend=on");
            if (Available && File.Exists(LineFile)) written = File.ReadAllText(LineFile).Trim();
        }
        catch (Exception) { }
    }

    public static bool IsTicked(string sector) => ticked.Contains(sector);
    public static bool Active => ticked.Count > 0 || Words().Any();

    private static IEnumerable<string> Words() =>
        Text.Split([' ', ',', ';', '，', '；', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.ToUpperInvariant()).Distinct();

    /// <summary>要扩展的扇区，连同全部下属扇区：TGE 这样的合并扇区自己没有空域，动态填充要靠下属扇区。</summary>
    public static List<SectorsVolumes.Sector> Sectors()
    {
        var names = new HashSet<string>(ticked.Concat(Words()), StringComparer.OrdinalIgnoreCase);
        var result = new List<SectorsVolumes.Sector>();
        void Add(SectorsVolumes.Sector s)
        {
            if (s.IsDummy || result.Contains(s)) return;
            result.Add(s);
            foreach (var child in s.SubSectors) Add(child);
        }
        foreach (var s in Coverage.Sectors.Where(s => names.Contains(s.Name))) Add(s);
        return result.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>“EXTEND T33 T34”：先是勾选的扇区，再是自己写的词；都没有时为空。</summary>
    public static string Line()
    {
        var parts = Coverage.Sectors.Where(s => ticked.Contains(s.Name)).Select(s => s.Name).Order(StringComparer.Ordinal).ToList();
        parts.AddRange(Words().Where(w => !parts.Contains(w, StringComparer.OrdinalIgnoreCase)));
        return parts.Count == 0 ? "" : Prefix + " " + string.Join(" ", parts);
    }

    public static void Set(string sector, bool on)
    {
        if (on ? ticked.Add(sector) : ticked.Remove(sector)) Apply();
    }

    public static void SetText(string? value)
    {
        value = (value ?? "").Trim();
        if (value == Text) return;
        Text = value;
        Apply();
    }

    public static void Clear()
    {
        if (ticked.Count == 0 && Text == "") return;
        ticked.Clear();
        Text = "";
        Apply();
    }

    private static void Apply()
    {
        Update();
        Changed?.Invoke();
    }

    /// <summary>换了席位：管辖扇区已换成新席位的，重新算哪些是这里加的。</summary>
    public static void PositionChanged()
    {
        added.Clear();
        Update();
    }

    public static void Update()
    {
        if (!Available || syncing) return;
        syncing = true;
        try
        {
            SyncSectors();
            SyncInfo();
        }
        catch (Exception ex) { Errors.Add(ex, "扩展扇区"); }
        finally { syncing = false; }
    }

    /// <summary>管辖扇区 = 现有的，去掉以前由这里加、现在不要的，加上要的。未连线时也可用。</summary>
    private static void SyncSectors()
    {
        if (!Active && added.Count == 0) return;
        var held = MMI.SectorsControlled.ToList();
        var me = Coverage.Me();
        // 其他在线管制员持有的扇区不加
        var owners = Coverage.Owners(Coverage.Holders());
        var want = Sectors().Where(s => !owners.TryGetValue(s, out var o) || o == null || o == me).ToList();
        // 已按接管顺序归本席的（AutoSectors）取消勾选也不收回
        var drop = held.Where(s => added.Contains(s.Name) && !want.Contains(s) && (me == null || owners.GetValueOrDefault(s) != me)).ToList();
        var add = want.Where(s => !held.Contains(s)).ToList();
        var mine = want.Where(s => added.Contains(s.Name) || !held.Contains(s)).Select(s => s.Name).ToList();
        added.Clear();
        added.UnionWith(mine);
        if (drop.Count > 0 || add.Count > 0) MMI.SetControlledSectors(held.Except(drop).Concat(add).ToList());
    }

    /// <summary>管制员信息里换上、加上或去掉 EXTEND 行；其他行不动。</summary>
    private static void SyncInfo()
    {
        if (!Network.IsConnected) return;
        var lines = Network.ControllerInfo.ToList();
        string line = Line();
        int at = written == "" ? -1 : lines.IndexOf(written);
        if (line == "")
        {
            if (at < 0) return;
            lines.RemoveAt(at);
        }
        else if (at >= 0)
        {
            if (lines[at] == line) return;
            lines[at] = line;
        }
        else if (!lines.Contains(line)) lines.Add(line);
        Network.ControllerInfo = lines.ToArray();
        written = line;
        Directory.CreateDirectory(Path.GetDirectoryName(LineFile)!);
        File.WriteAllText(LineFile, line);
    }
}
