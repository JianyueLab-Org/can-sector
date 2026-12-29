using System.Globalization;
using Avalonia.Media;
using vatsys;

namespace RDF;

/// <summary>设置，存在客户端数据目录 RDF\settings.txt（每行 名称=值），重启后生效；开关由菜单写入。</summary>
internal static class Options
{
    private static string File_ => Path.Combine(Helpers.GetClientDataFolder(), "RDF", "settings.txt");

    public static bool Enabled { get; private set; } = true;
    /// <summary>圆圈半径（像素）。</summary>
    public static double Radius { get; private set; } = 50;
    public static Color Single { get; private set; } = Colors.White;
    /// <summary>几架航空器同时发话时的颜色。</summary>
    public static Color Concurrent { get; private set; } = Colors.Red;

    public static void Load()
    {
        try
        {
            if (!File.Exists(File_)) { Save(); return; }
            foreach (var line in File.ReadAllLines(File_))
            {
                int at = line.IndexOf('=');
                if (at < 0) continue;
                string value = line[(at + 1)..].Trim();
                switch (line[..at].Trim().ToLowerInvariant())
                {
                    case "enabled": Enabled = value != "off"; break;
                    case "radius" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && r is >= 5 and <= 500: Radius = r; break;
                    case "color" when Color.TryParse(value, out var c): Single = c; break;
                    case "concurrent" when Color.TryParse(value, out var c): Concurrent = c; break;
                }
            }
        }
        catch (Exception) { }
    }

    public static void SetEnabled(bool on)
    {
        Enabled = on;
        Save();
    }

    private static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllLines(File_,
            [
                "enabled=" + (Enabled ? "on" : "off"),
                "radius=" + Radius.ToString(CultureInfo.InvariantCulture),
                "color=" + Hex(Single),
                "concurrent=" + Hex(Concurrent),
            ]);
        }
        catch (Exception) { }
    }
}
