using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using RadarClient.Extensions;
using RadarClient.Views;
using vatsys;
using vatsys.Plugin;

namespace StripCallsign;

/// <summary>
/// 进程单项 STRIPCALLSIGN_TELEPHONY：航空公司无线电呼号，有中文的写成 “AIR CHINA/国航”，只有英文的写英文（“LUFTHANSA”）。
/// 按呼号前三个字母（后接数字）查表，查不到的留空。
/// 呼号表读本机的航空公司数据文件（制表符分隔：ICAO、名称、无线电呼号、国家，呼号写成“英文/中文”，GBK 或 UTF-8），
/// 如 EuroScope 扇区包里的 ICAO_Airlines.txt。在 设置 → 进程单呼号表… 选一次，路径存在客户端数据目录 StripCallsign\settings.txt；
/// 也可以把 ICAO_Airlines.txt 放在插件目录。
/// </summary>
public sealed partial class Plugin : ICanPlugin, IStripPlugin
{
    private const string Item = "STRIPCALLSIGN_TELEPHONY";
    private static string SettingsFile => Path.Combine(Helpers.GetClientDataFolder(), "StripCallsign", "settings.txt");

    private readonly object gate = new();
    private Dictionary<string, string>? table;
    private string pluginDirectory = "";
    private MenuItem? settings, menu;

    public string Name => "进程单无线电呼号";

    public void Initialize(MainWindow mainWindow, string pluginDirectory)
    {
        this.pluginDirectory = pluginDirectory;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Plugins.RegisterHost(this);
        settings = mainWindow.FindControl<MenuItem>("SettingsMenu");
        if (settings == null) return;
        menu = new MenuItem { Header = MenuText() };
        menu.Click += async (_, _) => await ChooseFile(mainWindow);
        int at = settings.Items.OfType<object>().ToList().FindIndex(i => i is MenuItem { Header: "检查更新" });
        settings.Items.Insert(at < 0 ? settings.Items.Count : at, menu);
    }

    public void Dispose()
    {
        Plugins.UnregisterHost(this);
        settings?.Items.Remove(menu);
    }

    public CustomStripItem? GetCustomStripItem(string itemType, Track track, FDP2.FDR fdr, RDP.RadarTrack radarTrack)
    {
        if (itemType != Item) return null;
        var m = Airline().Match(fdr?.Callsign ?? "");
        if (!m.Success) return null;
        return Table().TryGetValue(m.Groups[1].Value, out var text) ? new CustomStripItem { Type = itemType, Text = text } : null;
    }

    public void OnFDRUpdate(FDP2.FDR updated) { }

    public void OnRadarTrackUpdate(RDP.RadarTrack updated) { }

    private string MenuText() => $"进程单呼号表…（{Table().Count} 家）";

    private Dictionary<string, string> Table()
    {
        lock (gate) return table ??= Load(TablePath());
    }

    /// <summary>设置里选的文件，否则插件目录的 ICAO_Airlines.txt。</summary>
    private string TablePath()
    {
        try
        {
            if (File.Exists(SettingsFile) && File.ReadAllText(SettingsFile).Trim() is { Length: > 0 } chosen && File.Exists(chosen))
                return chosen;
        }
        catch (Exception) { }
        return Path.Combine(pluginDirectory, "ICAO_Airlines.txt");
    }

    private async Task ChooseFile(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "航空公司无线电呼号表",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("航空公司表 (*.txt)") { Patterns = ["*.txt"] }, FilePickerFileTypes.All]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, path);
        }
        catch (Exception ex) { Errors.Add(ex, Name); }
        lock (gate) table = null;
        if (menu != null) menu.Header = MenuText();
        MMI.RequestRedraw();
    }

    internal static Dictionary<string, string> Load(string path)
    {
        var result = new Dictionary<string, string>();
        if (!File.Exists(path)) return result;
        string text;
        byte[] bytes = File.ReadAllBytes(path);
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.GetEncoding(936).GetString(bytes); }   // GBK
        foreach (string line in text.Split('\n'))
        {
            if (line.StartsWith(';')) continue;
            string[] f = line.TrimEnd('\r').Split('\t');
            if (f.Length < 3 || f[0].Length != 3 || string.IsNullOrWhiteSpace(f[2])) continue;
            string[] parts = f[2].Split('/').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
            string? english = parts.FirstOrDefault(p => !p.Any(IsCjk));
            string? chinese = parts.FirstOrDefault(p => p.Any(IsCjk));
            if (english == null && chinese == null) continue;
            string shown = english == null ? chinese! : chinese == null ? english.ToUpperInvariant() : english.ToUpperInvariant() + "/" + chinese;
            result[f[0].ToUpperInvariant()] = shown;
        }
        return result;
    }

    private static bool IsCjk(char c) => c is >= '⺀' and <= '鿿' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';

    [GeneratedRegex(@"^([A-Z]{3})\d")] private static partial Regex Airline();
}
