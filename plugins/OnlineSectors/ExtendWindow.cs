using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RadarClient.Views;
using RadarClient.Views.Windows;
using vatsys;

namespace OnlineSectors;

/// <summary>
/// 窗口 → 扩展扇区：勾选要兼管的扇区，或在下面自己写；最下面显示管制员信息里会写的那一行。
/// 其他在线管制员持有的扇区标出持有者，已在管辖里的标“已管制”。
/// </summary>
internal sealed class ExtendWindow : Window
{
    private static ExtendWindow? instance;

    private sealed record Row(SectorsVolumes.Sector Sector, CheckBox Box, TextBlock Note);

    private readonly List<Row> rows = [];
    private readonly TextBox filter = new() { PlaceholderText = "扇区名或呼号" };
    private readonly TextBox words = new() { PlaceholderText = "如 T33 T34，可写其他文字", MaxLength = 200, Text = Extend.Text };
    private readonly TextBlock preview = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    /// <summary>停下来再生效：每次改动都会重设管辖扇区并重画填充。</summary>
    private readonly DispatcherTimer typing = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool refreshing;

    public static void ShowWindow(Window owner)
    {
        if (instance == null)
        {
            instance = new ExtendWindow();
            instance.Closed += (_, _) => instance = null;
            instance.Show(owner);
        }
        instance.Activate();
    }

    public static void Changed() => instance?.Refresh();

    private ExtendWindow()
    {
        Title = "扩展扇区";
        SizeToContent = SizeToContent.Manual;
        Width = 440;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("vatsys");

        var list = new StackPanel();
        foreach (var s in Coverage.Sectors.OrderBy(Coverage.Layer).ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            var note = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("60,190,*") };
            var name = new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center };
            var seat = new TextBlock { Text = s.Callsign + "  " + Coverage.Frequency(s), Foreground = CrcToolWindow.Muted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(seat, 1);
            Grid.SetColumn(note, 2);
            line.Children.AddRange([name, seat, note]);
            var box = new CheckBox { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (s.SubSectors.Count > 0) ToolTip.SetTip(box, "包括 " + string.Join(" ", s.SubSectors.Select(x => x.Name)));
            box.IsCheckedChanged += (_, _) => { if (!refreshing) Extend.Set(s.Name, box.IsChecked == true); };
            rows.Add(new Row(s, box, note));
            list.Children.Add(box);
        }
        var inset = new Border { Child = new ScrollViewer { Content = list, Padding = new Thickness(6, 4) } };
        inset.Classes.Add("inset");

        var clear = new Button { Content = "清除", MinWidth = 72 };
        var close = new Button { Content = "关闭", MinWidth = 72 };
        clear.Click += (_, _) => { words.Text = ""; typing.Stop(); Extend.Clear(); };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { clear, close },
        };

        var body = new Grid
        {
            Margin = new Thickness(10), RowSpacing = 8, ColumnSpacing = 8,
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto"), ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        };
        void Put(Control c, int row, int column, int span = 1)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, column);
            Grid.SetColumnSpan(c, span);
            body.Children.Add(c);
        }
        TextBlock Label(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center };
        Put(Label("筛选"), 0, 0);
        Put(filter, 0, 1);
        Put(inset, 1, 0, 2);
        Put(Label("自己写"), 2, 0);
        Put(words, 2, 1);
        Put(Label("信息行"), 3, 0);
        Put(preview, 3, 1);
        Put(buttons, 4, 0, 2);

        var bar = new TitleBar { Title = "扩展扇区" };
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, body } };

        filter.TextChanged += (_, _) => Filter();
        words.TextChanged += (_, _) => { typing.Stop(); typing.Start(); };
        typing.Tick += (_, _) => { typing.Stop(); Extend.SetText(words.Text); };
        Extend.Changed += Refresh;
        Closed += (_, _) =>
        {
            // 刚输入就关窗口：也算数
            if (typing.IsEnabled) { typing.Stop(); Extend.SetText(words.Text); }
            Extend.Changed -= Refresh;
        };
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed) Close();
        }, RoutingStrategies.Tunnel);
        Refresh();
    }

    private void Filter()
    {
        string f = filter.Text?.Trim() ?? "";
        foreach (var r in rows)
            r.Box.IsVisible = f == "" || r.Sector.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                || (r.Sector.Callsign ?? "").Contains(f, StringComparison.OrdinalIgnoreCase);
    }

    private void Refresh()
    {
        refreshing = true;
        var me = Coverage.Me();
        var online = Coverage.Holders();
        var owners = Coverage.Owners(online);
        var held = MMI.SectorsControlled.ToHashSet();
        foreach (var r in rows)
        {
            r.Box.IsChecked = Extend.IsTicked(r.Sector.Name);
            bool other = owners.TryGetValue(r.Sector, out var owner) && owner != null && owner != me;
            r.Note.Text = other ? online[owner!].Callsign : held.Contains(r.Sector) ? "已管制" : "";
            r.Note.Foreground = other ? CrcToolWindow.Res("Brush.Warning", Brushes.Orange) : CrcToolWindow.Muted;
        }
        refreshing = false;
        string line = Extend.Line();
        preview.Text = line != "" ? line : "（未选，不写）";
        preview.Foreground = line != "" ? CrcToolWindow.Text : CrcToolWindow.Muted;
        ToolTip.SetTip(preview, line != "" ? line : null);
    }
}
