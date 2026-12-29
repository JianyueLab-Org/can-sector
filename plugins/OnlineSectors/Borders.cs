using Avalonia;
using Avalonia.LogicalTree;
using Avalonia.Media;
using RadarClient.Views;
using vatsys;

namespace OnlineSectors;

/// <summary>
/// 在雷达屏上用深红线描出下级和相邻的在线管制员实际负责的空域。几块空域合起来只描外圈，不画内部分界。
/// 层级比本席高的在线时（如进近头顶的区调）描本席自己的外圈，不描它的：它的空域把本席整个包在里面。
/// </summary>
internal static class Borders
{
    private const double StepNm = 0.25, GapNm = 0.4, NearNm = 5;
    private static readonly Pen Line = new(Brushes.DarkRed, 2.5);

    /// <summary>空域边 A→B 上属于外圈的一段，用比例记，画的时候才和空域填充的直边重合。</summary>
    internal readonly record struct Piece(Coordinate A, Coordinate B, double From, double To);

    private static List<Piece> pieces = [];
    private static string drawn = "";

    private sealed class Shape(List<Coordinate> points)
    {
        public readonly List<Coordinate> Points = points;
        private readonly double[] lat = points.Select(p => p.Latitude).ToArray(), lon = points.Select(p => p.Longitude).ToArray();
        private readonly double south = points.Min(p => p.Latitude), north = points.Max(p => p.Latitude),
            west = points.Min(p => p.Longitude), east = points.Max(p => p.Longitude);

        public bool Contains(double y, double x)
        {
            if (y < south || y > north || x < west || x > east) return false;
            bool inside = false;
            for (int i = 0, j = lat.Length - 1; i < lat.Length; j = i++)
                if (lat[i] > y != lat[j] > y && x < (lon[j] - lon[i]) * (y - lat[i]) / (lat[j] - lat[i]) + lon[i]) inside = !inside;
            return inside;
        }
    }

    private static List<Shape> Shapes(IEnumerable<SectorsVolumes.Sector> sectors) =>
        sectors.SelectMany(s => s.Volumes).Distinct().Where(v => v.Boundary.Count > 2).Select(v => new Shape(v.Boundary)).ToList();

    public static void Update(MainWindow main)
    {
        foreach (var view in Views(main))
        {
            view.DrawOverlay -= Paint;
            view.DrawOverlay += Paint;
        }
        var holders = Coverage.Holders();
        var owners = Coverage.Owners(holders);
        var controlled = MMI.SectorsControlled.Where(s => !s.IsDummy).ToList();
        string me = Coverage.Me() ?? "";
        string now = holders.ContainsKey(me)
            ? me + "|" + string.Join(",", controlled.Select(s => s.Name)) + "|" + string.Join(",", owners.Select(o => o.Key.Name + "=" + o.Value)) : "";
        if (now == drawn) return;
        drawn = now;
        pieces = now == "" ? [] : Compute(holders, owners, me, controlled);
        main.RedrawAsd();
    }

    public static void Clear(MainWindow main)
    {
        foreach (var view in Views(main)) view.DrawOverlay -= Paint;
        pieces = [];
        drawn = "";
        main.RedrawAsd();
    }

    private static IEnumerable<AsdView> Views(MainWindow main) =>
        main.ChildWindows.Prepend(main).SelectMany(w => w.GetLogicalDescendants().OfType<AsdView>()).Where(v => !v.IsGround);

    internal static List<Piece> Compute(Dictionary<string, Holder> holders, Dictionary<SectorsVolumes.Sector, string?> owners,
        string me, IEnumerable<SectorsVolumes.Sector> controlled)
    {
        var mine = Shapes(controlled);
        int layer = holders[me].Seats.Min(Coverage.Layer);
        var result = new List<Piece>();
        bool above = false;
        foreach (var h in holders.Values.Where(h => h.Key != me))
        {
            var theirs = Shapes(owners.Where(o => o.Value == h.Key).Select(o => o.Key));
            var outline = Outline(theirs, mine, out bool near);
            if (!near && !mine.Any(m => m.Points.Any(p => theirs.Any(t => t.Contains(p.Latitude, p.Longitude))))) continue;
            if (h.Seats.Min(Coverage.Layer) < layer) above = true;
            else result.AddRange(outline);
        }
        if (above) result.AddRange(Outline(mine, [], out _));
        return result;
    }

    /// <summary>把每条边切成小段，去掉外侧紧挨着（隔 <see cref="GapNm"/> 海里以内，配置包里相邻空域常有细缝）另一块空域的。</summary>
    /// <param name="near">外圈有一处在本席空域内，或往外 <see cref="NearNm"/> 海里就到本席空域。</param>
    private static List<Piece> Outline(List<Shape> shapes, List<Shape> mine, out bool near)
    {
        near = false;
        var result = new List<Piece>();
        foreach (var shape in shapes)
        {
            var points = shape.Points;
            var others = shapes.Where(s => s != shape).ToList();
            for (int i = 0; i < points.Count; i++)
            {
                Coordinate a = points[i], b = points[(i + 1) % points.Count];
                double cos = Math.Cos(a.Latitude * Math.PI / 180), dy = (b.Latitude - a.Latitude) * 60, dx = (b.Longitude - a.Longitude) * 60 * cos;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-6) continue;
                int n = (int)Math.Ceiling(length / StepNm), start = -1;
                for (int k = 0; k <= n; k++)
                {
                    bool outer = false;
                    if (k < n)
                    {
                        double t = (k + 0.5) / n, y = a.Latitude + (b.Latitude - a.Latitude) * t, x = a.Longitude + (b.Longitude - a.Longitude) * t;
                        double ny = -dx / length / 60, nx = dy / length / 60 / cos;   // 每海里的垂直方向
                        bool Hit(List<Shape> list, double nm) => list.Any(s => s.Contains(y + ny * nm, x + nx * nm));
                        int outward = shape.Contains(y + ny * 0.01, x + nx * 0.01) ? -1 : 1;
                        outer = !Hit(others, 0.01 * outward) && !Hit(others, GapNm * outward);
                        if (outer && !near) near = Hit(mine, 0) || Hit(mine, NearNm * outward);
                    }
                    if (outer && start < 0) start = k;
                    if (outer || start < 0) continue;
                    result.Add(new Piece(a, b, (double)start / n, (double)k / n));
                    start = -1;
                }
            }
        }
        return result;
    }

    private static void Paint(AsdView view, DrawingContext context)
    {
        foreach (var p in pieces)
        {
            Point a = view.ProjectLocation(p.A), d = view.ProjectLocation(p.B) - a;
            context.DrawLine(Line, a + d * p.From, a + d * p.To);
        }
    }
}
