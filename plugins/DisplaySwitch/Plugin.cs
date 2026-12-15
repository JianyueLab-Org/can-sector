using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;

namespace DisplaySwitch;

/// <summary>
/// 主窗口在雷达和地面显示之间切换：菜单栏多一项“显示”，选“雷达”或某个地面席位；F8 在雷达和上次的地面席位之间来回切
/// （还没选过时用登录机场的地面席位）。地面显示盖在雷达上面，顶部一条小菜单栏（地图、返回雷达）；
/// 雷达在下面照常运行，切回来时范围、中心和图层不变。上次的地面席位存在客户端数据目录 DisplaySwitch\last-ground.txt。
/// </summary>
public sealed class Plugin : ICanPlugin
{
    private static string LastFile => Path.Combine(Helpers.GetClientDataFolder(), "DisplaySwitch", "last-ground.txt");

    private MainWindow? main;
    private Menu? mainMenu;
    private MenuItem? displayMenu;
    private Panel? host;
    private DockPanel? overlay;
    private AsdView? ground;
    private MenuItem? groundMaps;
    private TextBlock? groundTitle;
    private INotifyPropertyChanged? vm;
    private LogicalPositions.Position? current, last;

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        main = mainWindow;
        mainMenu = mainWindow.FindControl<Menu>("MainMenu");
        host = mainWindow.FindControl<AsdView>("Asd")?.Parent as Panel;
        if (mainMenu == null || host == null) return;
        displayMenu = new MenuItem { Header = "显示" };
        int maps = mainMenu.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Name: "MapsMenu" });
        mainMenu.Items.Insert(maps < 0 ? mainMenu.Items.Count : maps + 1, displayMenu);
        mainWindow.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        vm = mainWindow.DataContext as INotifyPropertyChanged;
        if (vm != null) vm.PropertyChanged += OnVmChanged;
        Network.Connected += OnConnected;
        MMI.HostRedrawRequested += OnRedraw;
        Traffic.Changed += OnTrafficChanged;
        if (Profile.Loaded) Dispatcher.UIThread.Post(Build);
    }

    public void Dispose()
    {
        main?.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        if (vm != null) vm.PropertyChanged -= OnVmChanged;
        Network.Connected -= OnConnected;
        MMI.HostRedrawRequested -= OnRedraw;
        Traffic.Changed -= OnTrafficChanged;
        if (overlay != null) host?.Children.Remove(overlay);
        mainMenu?.Items.Remove(displayMenu);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "ProfileLoaded" && Profile.Loaded) Dispatcher.UIThread.Post(Build);
    }

    private static IEnumerable<LogicalPositions.Position> GroundPositions() =>
        LogicalPositions.Positions.Where(p => p.Type == LogicalPositions.PositionTypes.ASMGCS);

    private static string Text(string s) => s.Replace("_", "__");

    /// <summary>配置包载入后建“显示”菜单和地面显示。</summary>
    private void Build()
    {
        if (displayMenu == null || host == null || overlay != null) return;
        var radar = new MenuItem { Header = "雷达", InputGesture = new KeyGesture(Key.F8), ToggleType = MenuItemToggleType.Radio, IsChecked = true };
        radar.Click += (_, _) => Show(null);
        displayMenu.Items.Add(radar);
        displayMenu.Items.Add(new Separator());
        var list = GroundPositions().ToList();
        MenuItem Item(LogicalPositions.Position p)
        {
            var item = new MenuItem { Header = Text(p.Name), ToggleType = MenuItemToggleType.Radio, Tag = p };
            item.Click += (_, _) => Show(p);
            return item;
        }
        foreach (var group in list.Select(p => p.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().Order())
        {
            var g = new MenuItem { Header = Text(group) };
            foreach (var p in list.Where(p => p.Group == group).OrderBy(p => p.Name)) g.Items.Add(Item(p));
            displayMenu.Items.Add(g);
        }
        foreach (var p in list.Where(p => string.IsNullOrEmpty(p.Group)).OrderBy(p => p.Name)) displayMenu.Items.Add(Item(p));
        displayMenu.SubmenuOpened += (_, _) => SyncChecks();

        var view = new AsdView { IsGround = true };
        ground = view;
        var mapsMenu = new MenuItem { Header = "地图" };
        groundMaps = mapsMenu;
        mapsMenu.SubmenuOpened += (_, _) =>
        {
            foreach (var item in All(mapsMenu)) if (item.Tag is DisplayMaps.Map map) item.IsChecked = view.IsMapVisible(map);
        };
        var back = new MenuItem { Header = "返回雷达" };
        back.Click += (_, _) => Show(null);
        groundTitle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), Classes = { "status" } };
        var right = new Menu { Items = { back } };
        DockPanel.SetDock(right, Dock.Right);
        var bar = new DockPanel
        {
            Children = { right, new StackPanel { Orientation = Orientation.Horizontal, Children = { groundTitle, new Menu { Items = { mapsMenu } } } } }
        };
        var barBorder = new Border { Child = bar, Classes = { "menubar" } };
        DockPanel.SetDock(barBorder, Dock.Top);
        overlay = new DockPanel { IsVisible = false, Children = { barBorder, view } };
        host.Children.Add(overlay);
        view.OnProfileLoaded();

        try
        {
            if (File.Exists(LastFile) && File.ReadAllText(LastFile).Trim() is { Length: > 0 } name)
                last = list.FirstOrDefault(p => p.Name == name);
        }
        catch (Exception) { }
    }

    private static IEnumerable<MenuItem> All(ItemsControl root) => root.Items.OfType<MenuItem>().SelectMany(i => All(i).Prepend(i));

    private void SyncChecks()
    {
        if (displayMenu == null) return;
        foreach (var item in All(displayMenu))
            if (item.ToggleType == MenuItemToggleType.Radio)
                item.IsChecked = item.Tag is LogicalPositions.Position p ? p == current : current == null;
    }

    /// <summary>显示雷达（null）或某个地面席位。</summary>
    private void Show(LogicalPositions.Position? position)
    {
        if (overlay == null || ground == null) return;
        if (position != null && position != ground.DisplayPosition)
        {
            ground.LoadPosition(position);
            FillMaps();
        }
        current = position;
        overlay.IsVisible = position != null;
        if (groundTitle != null) groundTitle.Text = position == null ? "" : "地面：" + position.Name;
        if (position != null)
        {
            last = position;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LastFile)!);
                File.WriteAllText(LastFile, position.Name);
            }
            catch (Exception) { }
            ground.Focus();
        }
        SyncChecks();
    }

    /// <summary>地面显示的地图菜单：只列 Ground 类地图，按文件夹，本场排在最前。</summary>
    private void FillMaps()
    {
        if (groundMaps == null || ground == null) return;
        var view = ground;
        groundMaps.Items.Clear();
        var all = DisplayMaps.Maps.Where(m => m.Category == DisplayMaps.MapCategories.Ground).ToList();
        string? airport = view.DisplayPosition?.ASMGCSAirport?.ICAOName;
        foreach (var folder in all.Select(m => m.Folder).Distinct()
                     .OrderBy(f => f == airport ? 0 : 1).ThenBy(f => f, StringComparer.Ordinal))
        {
            var target = groundMaps.Items;
            if (!string.IsNullOrEmpty(folder))
            {
                var folderItem = new MenuItem { Header = Text(folder) };
                groundMaps.Items.Add(folderItem);
                target = folderItem.Items;
            }
            foreach (var map in all.Where(m => m.Folder == folder).OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                var item = new MenuItem { Header = Text(map.Name), ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true, Tag = map };
                item.Click += (_, _) => { view.SetMapVisible(map, !view.IsMapVisible(map)); item.IsChecked = view.IsMapVisible(map); };
                target.Add(item);
            }
        }
    }

    /// <summary>F8 切换；地面显示打开时，键盘操作（范围、平移等）交给地面显示。</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (overlay == null) return;
        if (e.Key == Key.F8 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            Show(current != null ? null : last ?? LogonGround() ?? GroundPositions().OrderBy(p => p.Name).FirstOrDefault());
            return;
        }
        if (current == null || ground == null || main?.FocusManager?.GetFocusedElement() is TextBox) return;
        if (e.Source is Visual v && (v is MenuItem || v.FindAncestorOfType<Menu>() != null)) return;
        ground.HandleKeyCommand(e);
    }

    /// <summary>登录呼号所在机场的地面席位（ZSSS_TWR → ZSSS）。</summary>
    private static LogicalPositions.Position? LogonGround()
    {
        string airport = (Network.IsConnected ? Network.Me.Callsign : "").Split('_')[0];
        return airport.Length == 4
            ? GroundPositions().FirstOrDefault(p => string.Equals(p.ASMGCSAirport?.ICAOName, airport, StringComparison.OrdinalIgnoreCase))
            : null;
    }

    // 地面显示不在客户端的子窗口列表里，重绘请求和航迹变化时自己刷新
    private void OnRedraw(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Invalidate);

    private void OnTrafficChanged() => Dispatcher.UIThread.Post(Invalidate);

    private void Invalidate()
    {
        if (current != null) ground?.InvalidateVisual();
    }

    private void OnConnected(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() => last ??= LogonGround());
}
