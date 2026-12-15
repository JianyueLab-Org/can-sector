using Avalonia.Controls;
using vatsys;

namespace SectorTheme;

/// <summary>
/// 地图菜单分级。配置包的地图只有一级目录，菜单是平的：机场有 “ZBAA” 和 “ZBAA PROC”，图层并排。
/// 这里把客户端建好的菜单项（各自保留地图和点击处理）移进子菜单：
/// “ZBAA PROC” 并入 “ZBAA”；名为 “类别 · 名称” 的图层按类别（空格分开）分级，
/// 如 “SID RNAV · BOTP2G 18R” 进 离场 → RNAV，显示为 “BOTP2G 18R”；席位边界（“ZBAA_CTR 边界”）收进“席位边界”。
/// 只有一项的类别不另开子菜单。机场菜单的顺序：本场图层，然后地面、塔台、进近，最后离场、进场。
/// </summary>
internal static class MapMenu
{
    private const string Separator = " · ", Procedures = " PROC", Outline = " 边界", Seats = "席位边界";

    // 程序图层用 ASCII 命名（vatSys 里建菜单快），类别显示中文
    private static readonly Dictionary<string, string> Chinese = new()
    {
        ["SID"] = "离场", ["STAR"] = "进场", ["IAP"] = "进近", ["CONV"] = "传统",
    };

    private static readonly string[] Kinds = ["地面", "塔台", "进近"], Flows = ["离场", "进场"];

    /// <summary>已分级的菜单（重建后菜单项会换成新的，按第一个文件夹项判断）。</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MenuItem, object> done = new();

    /// <summary>
    /// 分级 <paramref name="maps"/> 里第 <paramref name="skip"/> 项之后的地图项（主窗口的地图菜单前三项是固定项）。
    /// 同一批菜单项只处理一次。
    /// </summary>
    public static void Arrange(MenuItem maps, int skip)
    {
        var top = maps.Items.Cast<object>().Skip(skip).ToList();
        var folders = top.OfType<MenuItem>().Where(f => f.Tag == null).ToList();
        if (folders.Count == 0 || done.TryGetValue(folders[0], out _)) return;
        done.AddOrUpdate(folders[0], true);

        var byText = new Dictionary<string, MenuItem>();
        foreach (var f in folders) byText.TryAdd(Text(f), f);
        foreach (var item in top) maps.Items.Remove(item);

        var keep = new List<object>();
        var extra = new Dictionary<MenuItem, List<object>>();
        foreach (var item in top)
        {
            if (item is MenuItem { Tag: null } f && Text(f).EndsWith(Procedures, StringComparison.Ordinal))
            {
                string airport = Text(f)[..^Procedures.Length];
                if (byText.TryGetValue(airport, out var owner))
                {
                    if (!extra.TryGetValue(owner, out var list)) extra[owner] = list = [];
                    list.AddRange(Take(f));
                    continue;
                }
                f.Header = Escape(airport);
            }
            keep.Add(item);
        }
        foreach (var folder in keep.OfType<MenuItem>().Where(f => f.Tag == null))
        {
            var items = Take(folder);
            if (extra.TryGetValue(folder, out var more)) items.AddRange(more);
            foreach (var child in Group(items)) folder.Items.Add(child);
        }
        foreach (var item in keep) maps.Items.Add(item);
    }

    /// <summary>菜单标题里的下划线写成两个（快捷键前缀），取文字时还原。</summary>
    private static string Text(MenuItem item) => (item.Header as string ?? "").Replace("__", "_");

    private static string Escape(string s) => s.Replace("_", "__");

    private static List<object> Take(MenuItem menu)
    {
        var items = menu.Items.Cast<object>().ToList();
        menu.Items.Clear();
        return items;
    }

    private sealed class Node
    {
        public readonly List<object> Children = [];   // Node 或 (名称, 菜单项)
        public readonly Dictionary<string, Node> Named = [];
        public string Name = "";
        public int Count;
    }

    private static List<object> Group(List<object> items)
    {
        if (!items.OfType<MenuItem>().Any(i => Text(i).Contains(Separator, StringComparison.Ordinal) || Text(i).EndsWith(Outline, StringComparison.Ordinal)))
            return items;
        var root = new Node();
        foreach (var item in items)
        {
            if (item is not MenuItem menu) continue;   // 分级后不要分隔线
            var node = root;
            string text = Text(menu);
            if (!text.Contains(Separator, StringComparison.Ordinal) && text.EndsWith(Outline, StringComparison.Ordinal))
                text = Seats + Separator + text[..^Outline.Length];
            int at = text.IndexOf(Separator, StringComparison.Ordinal);
            if (at > 0)
            {
                foreach (var raw in text[..at].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    string part = Chinese.TryGetValue(raw, out var shown) ? shown : raw;
                    if (!node.Named.TryGetValue(part, out var next))
                    {
                        next = new Node { Name = part };
                        node.Named[part] = next;
                        node.Children.Add(next);
                    }
                    next.Count++;
                    node = next;
                }
                text = text[(at + Separator.Length)..];
            }
            node.Children.Add((text, menu));
        }
        var ordered = root.Children.Select((c, i) => (c, i)).OrderBy(x => Rank(x.c)).ThenBy(x => x.i).Select(x => x.c).ToList();
        root.Children.Clear();
        root.Children.AddRange(ordered);
        return Fill(root, "");
    }

    private static int Rank(object child)
    {
        if (child is not Node n) return 0;
        int k = Array.IndexOf(Kinds, n.Name), f = Array.IndexOf(Flows, n.Name);
        return k >= 0 ? 1 + k : f >= 0 ? 10 + f : 0;
    }

    private static List<object> Fill(Node node, string prefix)
    {
        var output = new List<object>();
        foreach (var child in node.Children)
        {
            if (child is ValueTuple<string, MenuItem> leaf)
            {
                if (prefix.Length > 0) leaf.Item2.Header = Escape(leaf.Item1);
                output.Add(leaf.Item2);
                continue;
            }
            var sub = (Node)child;
            string path = (prefix + " " + sub.Name).Trim();
            if (sub.Count == 1)
            {
                // 这一类只有一层：留在原处，写全名
                foreach (var (name, item) in Leaves(sub))
                {
                    item.Header = Escape(path + Separator + name);
                    output.Add(item);
                }
                continue;
            }
            var group = new MenuItem { Header = Escape(sub.Name) };
            foreach (var item in Fill(sub, path)) group.Items.Add(item);
            output.Add(group);
        }
        return output;
    }

    private static IEnumerable<(string, MenuItem)> Leaves(Node node)
    {
        foreach (var child in node.Children)
        {
            if (child is ValueTuple<string, MenuItem> leaf) yield return leaf;
            else foreach (var x in Leaves((Node)child)) yield return x;
        }
    }
}
