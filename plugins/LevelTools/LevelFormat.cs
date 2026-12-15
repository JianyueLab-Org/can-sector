using System.Globalization;
using System.Text.RegularExpressions;

namespace LevelTools;

/// <summary>
/// LEVELTOOLS_* 标牌 / 进程单项的格式：公制为十米四位（8900 米 → 0890，同计划里的 S0890），
/// 英制为百英尺三位；地速除以 10 两位；真空速写成计划格式 K0880 / N0476。高度层表用 <see cref="MetricLevels"/>。
/// </summary>
internal static partial class LevelFormat
{
    /// <summary>英尺 → 米：表内用表值，表外按 0.3048 换算到十米。</summary>
    public static int FeetToMetres(int feet)
    {
        foreach (var (m, f) in MetricLevels.Table) if (f == feet) return m;
        return (int)Math.Round(feet * 0.3048 / 10.0) * 10;
    }

    /// <summary>米 → 英尺：表内用表值，表外按 0.3048 换算到百英尺。</summary>
    public static int MetresToFeet(int metres)
    {
        foreach (var (m, f) in MetricLevels.Table) if (m == metres) return f;
        return (int)Math.Round(metres / 0.3048 / 100.0) * 100;
    }

    public static string Metres(int metres) => (Math.Max(0, metres) / 10).ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>高度层（英尺）：公制 0890，英制 290。</summary>
    public static string Level(int feet, bool metric) =>
        metric ? Metres(FeetToMetres(feet)) : ((int)Math.Round(feet / 100.0)).ToString("D3", CultureInfo.InvariantCulture);

    /// <summary>当前高度（英尺，非高度层）：公制按 0.3048 换算到十米。</summary>
    public static string Altitude(int feet, bool metric) =>
        metric ? Metres((int)Math.Round(feet * 0.3048 / 10.0) * 10)
               : ((int)Math.Round(feet / 100.0)).ToString("D3", CultureInfo.InvariantCulture);

    public static string Speed(double knots, bool metric) =>
        ((int)Math.Round((metric ? knots * 1.852 : knots) / 10.0)).ToString("D2", CultureInfo.InvariantCulture);

    public static string Tas(int knots, bool metric) =>
        metric ? "K" + ((int)Math.Round(knots * 1.852)).ToString("D4", CultureInfo.InvariantCulture)
               : "N" + knots.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>
    /// 手输高度 → 英尺，读不出返回 null。
    /// 公制：S0890 / 0890（十米）、M8900 / 8900 / 900（米）、89 / 125（百米）；英制：F350 / A065 / 350（百英尺）、35000（英尺）。
    /// </summary>
    public static int? Parse(string text, bool metric)
    {
        string s = (text ?? "").Trim().ToUpperInvariant().Replace(" ", "");
        Match m;
        if ((m = SLevel().Match(s)).Success) return MetresToFeet(int.Parse(m.Groups[1].Value) * 10);
        if ((m = MLevel().Match(s)).Success) return MetresToFeet(int.Parse(m.Groups[1].Value));
        if ((m = FLevel().Match(s)).Success) return int.Parse(m.Groups[1].Value) * 100;
        if (!Digits().IsMatch(s)) return null;
        int n = int.Parse(s);
        if (metric)
        {
            if (s.Length == 4 && s[0] == '0') return MetresToFeet(n * 10);
            return MetresToFeet(n >= 300 ? n : n * 100);
        }
        return n >= 1000 ? (int)Math.Round(n / 100.0) * 100 : n * 100;
    }

    [GeneratedRegex(@"^S(\d{4})$")] private static partial Regex SLevel();
    [GeneratedRegex(@"^M(\d{3,5})$")] private static partial Regex MLevel();
    [GeneratedRegex(@"^[FA](\d{2,3})$")] private static partial Regex FLevel();
    [GeneratedRegex(@"^\d{1,5}$")] private static partial Regex Digits();
}
