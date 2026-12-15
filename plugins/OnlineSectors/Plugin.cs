using Avalonia.Controls;
using Avalonia.Threading;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;

namespace OnlineSectors;

/// <summary>
/// 在线扇区：
/// - 窗口 → 在线扇区：各席实际覆盖的空域、呼号、频率和机场天气（<see cref="CoverageWindow"/>）；
/// - 连线后在 VSCS 里加入只收不发的 121.500 GUARD（<see cref="Guard"/>）。
/// </summary>
public sealed class Plugin : ICanPlugin
{
    private MenuItem? windows, settings, windowItem, guardItem;

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        Guard.Load();
        windows = mainWindow.FindControl<MenuItem>("WindowsMenu");
        if (windows != null)
        {
            windowItem = new MenuItem { Header = "在线扇区" };
            windowItem.Click += (_, _) => CoverageWindow.ShowWindow(mainWindow);
            int at = windows.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "其他" });
            windows.Items.Insert(at < 0 ? windows.Items.Count : at, windowItem);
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
    }

    public void Dispose()
    {
        Network.Connected -= OnConnected;
        Network.Disconnected -= OnDisconnected;
        Network.OnlineATCChanged -= OnAtcChanged;
        Network.PrimaryFrequencyChanged -= OnChanged;
        Audio.VSCSFrequenciesChanged -= OnFrequenciesChanged;
        windows?.Items.Remove(windowItem);
        settings?.Items.Remove(guardItem);
    }

    private void OnConnected(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        Guard.Reset();
        Guard.Update();
        CoverageWindow.Changed();
    });

    private void OnDisconnected(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        Guard.Reset();
        CoverageWindow.Changed();
    });

    private void OnAtcChanged(object? sender, Network.ATCUpdateEventArgs e) => OnChanged(sender, e);

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(CoverageWindow.Changed);

    private void OnFrequenciesChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        Guard.Update();   // 记下手动关掉的 GUARD
        CoverageWindow.Changed();
    });
}
