using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;

namespace SectorTheme;

/// <summary>
/// 地图菜单与窗口：
/// - 地图菜单按机场和类别分级（<see cref="MapMenu"/>），主窗口、第二 ASD 和地面窗口都分；
/// - 地面窗口菜单栏多一项“旋转”（<see cref="GroundRotation"/>）；
/// - 恢复上次打开的窗口（<see cref="WindowRestore"/>，设置 → 恢复上次窗口）。
/// </summary>
public sealed class Plugin : ICanPlugin
{
    private MainWindow? main;
    private MenuItem? maps, settings, restoreMenu;
    private WindowRestore? restore;
    private INotifyPropertyChanged? vm;
    private bool restored;

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        main = mainWindow;
        GroundRotation.Load();
        maps = mainWindow.FindControl<MenuItem>("MapsMenu");
        if (maps != null) maps.SubmenuOpened += OnMapsOpened;
        mainWindow.ChildWindowOpened += OnChildOpened;
        restore = new WindowRestore(mainWindow);
        settings = mainWindow.FindControl<MenuItem>("SettingsMenu");
        if (settings != null)
        {
            restoreMenu = new MenuItem { Header = "恢复上次窗口", ToggleType = MenuItemToggleType.CheckBox, IsChecked = restore.Enabled };
            restoreMenu.Click += (_, _) => { restore.SetEnabled(!restore.Enabled); restoreMenu.IsChecked = restore.Enabled; };
            int at = settings.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "检查更新" });
            settings.Items.Insert(at < 0 ? settings.Items.Count : at, restoreMenu);
        }
        // 配置包在插件之后载入：载入后（客户端建好地图菜单）再分级、恢复窗口
        vm = mainWindow.DataContext as INotifyPropertyChanged;
        if (vm != null) vm.PropertyChanged += OnVmChanged;
        if (Profile.Loaded) Dispatcher.UIThread.Post(OnProfileLoaded, DispatcherPriority.Background);
    }

    public void Dispose()
    {
        if (maps != null) maps.SubmenuOpened -= OnMapsOpened;
        if (main != null) main.ChildWindowOpened -= OnChildOpened;
        if (vm != null) vm.PropertyChanged -= OnVmChanged;
        restore?.Detach();
        settings?.Items.Remove(restoreMenu);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "ProfileLoaded" && Profile.Loaded)
            Dispatcher.UIThread.Post(OnProfileLoaded, DispatcherPriority.Background);
    }

    private void OnProfileLoaded()
    {
        if (maps != null) Arrange(() => MapMenu.Arrange(maps, 3));
        if (restored) return;
        restored = true;
        restore?.Restore();
    }

    // 重建过的菜单在打开时补上分级
    private void OnMapsOpened(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (e.Source == maps && maps != null) Arrange(() => MapMenu.Arrange(maps, 3));
    }

    private void OnChildOpened(Window window)
    {
        if (NameScope.GetNameScope(window) is not { } scope) return;
        if (scope.Find<MenuItem>("RadarMapsMenu") is { } radarMaps) Arrange(() => MapMenu.Arrange(radarMaps, 0));
        if (scope.Find<AsdView>("Asd") is { IsGround: true } asd)
            GroundRotation.Attach(asd, scope.Find<MenuItem>("RadarMapsMenu")?.Parent as Menu);
    }

    private static void Arrange(Action action)
    {
        try { action(); }
        catch (Exception ex) { Errors.Add(new Exception("地图菜单分级：" + ex.Message), "地图菜单与窗口"); }
    }
}
