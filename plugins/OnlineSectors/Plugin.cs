using Avalonia.Controls;
using Avalonia.Threading;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;

namespace OnlineSectors;

/// <summary>
/// 在线扇区：
/// - 连线后按在线管制员自动激活本席扇区（<see cref="AutoSectors"/>）；
/// - 窗口 → 在线扇区：各席实际覆盖的空域、呼号、频率和机场天气（<see cref="CoverageWindow"/>）；
/// - 雷达屏上用深红线描出下级和相邻在线管制员的空域边界，上级在线时描本席边界（<see cref="Borders"/>）；
/// - 窗口 → 扩展扇区：手动加管其他扇区（<see cref="Extend"/>，配置包写了 extend=on 才有）；
/// - 连线后在 VSCS 里加入只收不发的 121.500 GUARD（<see cref="Guard"/>）。
/// </summary>
public sealed class Plugin : ICanPlugin
{
    private MainWindow? main;
    private MenuItem? windows, settings, windowItem, extendItem, guardItem;

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        main = mainWindow;
        Guard.Load();
        Extend.Load(pluginDirectory);
        Coverage.LoadTakeover(Path.Combine(pluginDirectory, "..", "..", "OnlineSectors.txt"));
        windows = mainWindow.FindControl<MenuItem>("WindowsMenu");
        if (windows != null)
        {
            windowItem = new MenuItem { Header = "在线扇区" };
            windowItem.Click += (_, _) => CoverageWindow.ShowWindow(mainWindow);
            int at = windows.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "其他" });
            if (at < 0) at = windows.Items.Count;
            windows.Items.Insert(at, windowItem);
            if (Extend.Available)
            {
                extendItem = new MenuItem { Header = "扩展扇区" };
                extendItem.Click += (_, _) => ExtendWindow.ShowWindow(mainWindow);
                windows.Items.Insert(at + 1, extendItem);
            }
        }
        settings = mainWindow.FindControl<MenuItem>("SettingsMenu");
        if (settings != null)
        {
            var item = new MenuItem { Header = "监听 121.5 GUARD", ToggleType = MenuItemToggleType.CheckBox, IsChecked = Guard.Enabled };
            item.Click += (_, _) => { Guard.SetEnabled(!Guard.Enabled); item.IsChecked = Guard.Enabled; };
            int at = settings.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "检查更新" });
            settings.Items.Insert(at < 0 ? settings.Items.Count : at, item);
            guardItem = item;
        }
        Network.Connected += OnConnected;
        Network.Disconnected += OnDisconnected;
        Network.OnlineATCChanged += OnAtcChanged;
        Network.PrimaryFrequencyChanged += OnChanged;
        Audio.VSCSFrequenciesChanged += OnFrequenciesChanged;
        MMI.PrimePositonChanged += OnPositionChanged;
        MMI.SectorsControlledChanged += OnSectorsChanged;
    }

    public void Dispose()
    {
        Network.Connected -= OnConnected;
        Network.Disconnected -= OnDisconnected;
        Network.OnlineATCChanged -= OnAtcChanged;
        Network.PrimaryFrequencyChanged -= OnChanged;
        Audio.VSCSFrequenciesChanged -= OnFrequenciesChanged;
        MMI.PrimePositonChanged -= OnPositionChanged;
        MMI.SectorsControlledChanged -= OnSectorsChanged;
        if (main != null) Borders.Clear(main);
        windows?.Items.Remove(windowItem);
        if (extendItem != null) windows?.Items.Remove(extendItem);
        settings?.Items.Remove(guardItem);
    }

    private void OnConnected(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        Guard.Reset();
        Guard.Update();
        AutoSectors.Reset();
        Refresh();
    });

    private void OnDisconnected(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        Guard.Reset();
        AutoSectors.Reset();
        Refresh();
    });

    private void OnAtcChanged(object? sender, Network.ATCUpdateEventArgs e) => OnChanged(sender, e);

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    /// <summary>在线管制员或频率变了：重新算本席扇区和扩展扇区，再刷新边界线和两个窗口。</summary>
    private void Refresh()
    {
        AutoSectors.Update();
        Extend.Update();
        if (main != null) Borders.Update(main);
        CoverageWindow.Changed();
        ExtendWindow.Changed();
    }

    private void OnPositionChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        AutoSectors.Reset();   // 选席位时客户端把管辖扇区设成了席位的全部扇区
        AutoSectors.Update();
        Extend.PositionChanged();
    });

    private void OnSectorsChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (main != null) Borders.Update(main);
        ExtendWindow.Changed();
    });

    private void OnFrequenciesChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        Guard.Update();   // 记下手动关掉的 GUARD
        Refresh();
    });
}
