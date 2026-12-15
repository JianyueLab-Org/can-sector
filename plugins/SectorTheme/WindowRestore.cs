using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using RadarClient.Views;
using vatsys;

namespace SectorTheme;

/// <summary>
/// 恢复上次的窗口：记下从窗口菜单打开的子窗口（地面、进程单、第二 ASD、放行等）及其位置、大小，
/// 第二 ASD / 地面窗口还记下所选席位；关掉的窗口就忘掉，退出程序时保留。下次载入同一配置包后按原名称重新打开并放回原处。
/// 每个配置包一份，存在客户端数据目录 SectorTheme\windows-配置包.txt。设置 → 恢复上次窗口 可以关闭。
/// </summary>
internal sealed class WindowRestore
{
    private sealed record Entry(string Name, int X, int Y, double Width, double Height, string Position);

    private static string Folder => Path.Combine(Helpers.GetClientDataFolder(), "SectorTheme");
    private static string SwitchFile => Path.Combine(Folder, "restore-windows.txt");

    private readonly MainWindow main;
    private readonly Dictionary<Window, Entry> open = [];
    private readonly List<Entry> order = [];
    private bool quitting, restoring;
    private string? profile;

    public bool Enabled { get; private set; } = true;

    public WindowRestore(MainWindow main)
    {
        this.main = main;
        try { if (File.Exists(SwitchFile)) Enabled = File.ReadAllText(SwitchFile).Trim() != "off"; } catch (Exception) { }
        main.ChildWindowOpened += OnOpened;
        main.Closing += (_, _) => quitting = true;
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(SwitchFile, on ? "on" : "off");
        }
        catch (Exception) { }
    }

    private string? ListFile => profile == null ? null
        : Path.Combine(Folder, "windows-" + string.Concat(profile.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".txt");

    /// <summary>配置包载入、席位菜单建好之后调用：按上次的列表重新打开窗口。</summary>
    public void Restore()
    {
        profile = Profile.Name;
        if (!Enabled || ListFile is not { } file || !File.Exists(file)) return;
        List<Entry> entries;
        try
        {
            entries = File.ReadAllLines(file).Select(Parse).OfType<Entry>().ToList();
        }
        catch (Exception) { return; }
        restoring = true;
        try
        {
            foreach (var entry in entries)
            {
                main.OpenWindowByName(entry.Name);
                var window = main.ChildWindows.FirstOrDefault(w => main.ChildWindowName(w) == entry.Name);
                if (window == null) continue;
                if (entry.Position.Length > 0) SelectPosition(window, entry.Position);
                if (entry.Width > 0 && entry.Height > 0) { window.Width = entry.Width; window.Height = entry.Height; }
                window.Position = new PixelPoint(entry.X, entry.Y);
                Track(window, entry.Name);
            }
        }
        finally { restoring = false; }
        Save();
    }

    private void OnOpened(Window window)
    {
        if (restoring || main.ChildWindowName(window) is not { } name) return;
        Track(window, name);
        Save();
    }

    private void Track(Window window, string name)
    {
        if (open.ContainsKey(window)) return;
        Update(window, name);
        window.PositionChanged += (_, _) => Update(window, name);
        window.Resized += (_, _) => Update(window, name);
        window.Closed += (_, _) =>
        {
            if (quitting) return;   // 程序退出时子窗口随主窗口关闭，保留列表
            if (open.Remove(window, out var e)) order.Remove(e);
            Save();
        };
    }

    private void Update(Window window, string name)
    {
        string position = (window.GetLogicalDescendants().OfType<AsdView>().FirstOrDefault()?.DisplayPosition?.Name) ?? "";
        var entry = new Entry(name, window.Position.X, window.Position.Y, window.Width, window.Height, position);
        if (open.TryGetValue(window, out var old)) order[order.IndexOf(old)] = entry;
        else order.Add(entry);
        open[window] = entry;
    }

    /// <summary>退出时（插件释放）把最后的位置和席位写下来。</summary>
    public void Save()
    {
        if (ListFile is not { } file) return;
        foreach (var (w, e) in open.ToList()) Update(w, e.Name);
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllLines(file, order.Select(e => string.Join('\t', e.Name, e.X.ToString(CultureInfo.InvariantCulture),
                e.Y.ToString(CultureInfo.InvariantCulture), e.Width.ToString(CultureInfo.InvariantCulture),
                e.Height.ToString(CultureInfo.InvariantCulture), e.Position)));
        }
        catch (Exception) { }
    }

    public void Detach()
    {
        quitting = true;
        Save();
        main.ChildWindowOpened -= OnOpened;
    }

    private static Entry? Parse(string line)
    {
        var f = line.Split('\t');
        if (f.Length < 5 || f[0].Length == 0) return null;
        var inv = CultureInfo.InvariantCulture;
        if (!int.TryParse(f[1], inv, out var x) || !int.TryParse(f[2], inv, out var y)) return null;
        double.TryParse(f[3], NumberStyles.Float, inv, out var w);
        double.TryParse(f[4], NumberStyles.Float, inv, out var h);
        return new Entry(f[0], x, y, w, h, f.Length > 5 ? f[5] : "");
    }

    /// <summary>第二 ASD / 地面窗口：点它席位菜单里同名的一项（与手动选择相同）。</summary>
    private static void SelectPosition(Window window, string name)
    {
        if (NameScope.GetNameScope(window)?.Find<MenuItem>("RadarPositionsMenu") is not { } menu) return;
        static IEnumerable<MenuItem> All(ItemsControl root) => root.Items.OfType<MenuItem>().SelectMany(i => All(i).Prepend(i));
        if (All(menu).FirstOrDefault(i => i.Tag is LogicalPositions.Position p && p.Name == name) is { } item)
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
}
