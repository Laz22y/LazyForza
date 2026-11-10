namespace LazyForza.MapVerify;

public sealed record RoadMaskStatistics(long WhitePixels, long OrangePixels, long TealPixels, int RetainedComponents, int RemovedComponents);

// Sparse, whole-image connected components: tile boundaries cannot cut a road into small rejected fragments.
public sealed class RoadMask
{
    private readonly record struct Run(int X, int End, int Label);
    private sealed class Component(int parent, byte kind, int x, int y)
    {
        public int Parent = parent, Area, Left = x, Top = y, Right = x, Bottom = y;
        public int TopX = x, BottomX = x, LeftY = y, RightY = y;
        public readonly byte Kind = kind;
        public bool Keep, Strong;
    }
    private readonly List<Run> runs = [];
    private readonly List<Component> components = [];
    private readonly int[] rowStarts;
    private int rows;
    private bool complete;
    public int Width { get; }
    public int Height { get; }
    public RoadMask(int width, int height)
    {
        if (width is < 1 or > 100000 || height is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width; Height = height; rowStarts = new int[height + 1];
    }
    public static byte Classify(ReadOnlySpan<byte> rgba)
    {
        if (rgba[3] != 255) return 0;
        // The game's flat road ink is distinct from its textured terrain. Do not threshold all bright pixels.
        if (rgba[0] == 247 && rgba[1] == 247 && rgba[2] == 247) return 1;
        if (rgba[0] == 255 && rgba[1] == 125 && rgba[2] == 80) return 2;
        if (rgba[0] == 52 && rgba[1] == 224 && rgba[2] == 183) return 3;
        return 0;
    }
    public void AddRow(ReadOnlySpan<byte> rgba)
    {
        if (complete || rows >= Height || rgba.Length != Width * 4) throw new InvalidOperationException("道路提取行数或宽度不符。");
        var previousEnd = runs.Count; var previous = rows == 0 ? previousEnd : rowStarts[rows - 1];
        rowStarts[rows] = runs.Count;
        for (var x = 0; x < Width;)
        {
            var kind = Classify(rgba[(x * 4)..]);
            if (kind == 0) { x++; continue; }
            var start = x++;
            while (x < Width && Classify(rgba[(x * 4)..]) == kind) x++;
            while (previous < previousEnd && runs[previous].End < start) previous++;
            var label = -1;
            for (var i = previous; i < previousEnd && runs[i].X <= x; i++)
            {
                var candidate = Find(runs[i].Label);
                if (components[candidate].Kind != kind) continue;
                label = label < 0 ? candidate : Union(label, candidate);
            }
            if (label < 0) { label = components.Count; components.Add(new(label, kind, start, rows)); }
            var component = components[label]; component.Area += x - start;
            component.Left = Math.Min(component.Left, start); component.Right = Math.Max(component.Right, x - 1); component.Bottom = rows;
            runs.Add(new(start, x, label));
        }
        rows++; rowStarts[rows] = runs.Count;
    }
    private int Find(int label)
    {
        var root = label;
        while (components[root].Parent != root) root = components[root].Parent;
        while (label != root) { var next = components[label].Parent; components[label].Parent = root; label = next; }
        return root;
    }
    private int Union(int first, int second)
    {
        first = Find(first); second = Find(second); if (first == second) return first;
        if (components[first].Area < components[second].Area) (first, second) = (second, first);
        var a = components[first]; var b = components[second]; b.Parent = first;
        a.Area += b.Area; a.Left = Math.Min(a.Left, b.Left); a.Right = Math.Max(a.Right, b.Right);
        a.Top = Math.Min(a.Top, b.Top); a.Bottom = Math.Max(a.Bottom, b.Bottom); return first;
    }
    public RoadMaskStatistics Finish(CancellationToken token = default)
    {
        if (complete || rows != Height) throw new InvalidOperationException("道路提取尚未读取整张地图。");
        // Support for short white tunnel dashes comes from nearby long white tunnel outlines, not from the largest component alone.
        foreach (var c in components)
        {
            var width = c.Right - c.Left + 1; var height = c.Bottom - c.Top + 1; var span = Math.Max(width, height);
            c.Keep = c.Kind == 1
                ? (c.Area >= 2048 && span >= 128) || (c.Area >= 256 && span >= 160 && (double)c.Area / (width + height) <= 4)
                : c.Area >= 24 && span >= 8;
            c.Strong = c.Keep;
        }
        for (var y = 0; y < Height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (var i = rowStarts[y]; i < rowStarts[y + 1]; i++)
            {
                var run = runs[i]; var root = Find(run.Label); runs[i] = run with { Label = root };
                var c = components[root];
                if (y == c.Top) c.TopX = (run.X + run.End - 1) / 2;
                if (y == c.Bottom) c.BottomX = (run.X + run.End - 1) / 2;
                if (run.X == c.Left) c.LeftY = y;
                if (run.End - 1 == c.Right) c.RightY = y;
            }
        }
        // Subpixel tunnel outlines can be split by antialiasing into short narrow components.
        // Link their evidence to nearby accepted ink, but never draw a line across the intervening pixels.
        var thin = components.Select((c, i) => (Component: c, Label: i)).Where(p =>
        {
            var c = p.Component; var w = c.Right - c.Left + 1; var h = c.Bottom - c.Top + 1;
            return c.Parent == p.Label && c.Kind == 1 && !c.Strong && c.Area >= 64 && Math.Max(w, h) >= 24 && (double)c.Area / (w + h) <= 3;
        }).ToArray();
        bool changed;
        do
        {
            changed = false;
            foreach (var (c, label) in thin)
            {
                token.ThrowIfCancellationRequested(); if (c.Strong) continue;
                if (NearStrong(c.TopX, c.Top, label) || NearStrong(c.BottomX, c.Bottom, label) ||
                    NearStrong(c.Left, c.LeftY, label) || NearStrong(c.Right, c.RightY, label))
                { c.Strong = c.Keep = true; changed = true; }
            }
        } while (changed);
        for (var i = 0; i < components.Count; i++)
        {
            var c = components[i]; if (c.Parent != i || c.Kind != 1 || c.Keep) continue;
            var width = c.Right - c.Left + 1; var height = c.Bottom - c.Top + 1;
            if (c.Area < 24 || Math.Max(width, height) > 48 || (double)c.Area / (width * height) < .18) continue;
            // A tunnel dash lies between two outlines. Proximity to just one ordinary road would retain nearby roof fragments.
            var cx = (c.Left + c.Right) / 2; var cy = (c.Top + c.Bottom) / 2;
            foreach (var (dx, dy) in Directions)
                if (OutlineAlong(cx, cy, dx, dy) && OutlineAlong(cx, cy, -dx, -dy)) { c.Keep = true; break; }
        }
        complete = true;
        var roots = components.Where((c, i) => c.Parent == i).ToArray();
        long Count(byte kind) => roots.Where(c => c.Keep && c.Kind == kind).Sum(c => (long)c.Area);
        return new(Count(1), Count(2), Count(3), roots.Count(c => c.Keep), roots.Count(c => !c.Keep));
    }
    private static readonly (double X, double Y)[] Directions = [(1, 0), (0, 1), (.707, .707), (.707, -.707), (.924, .383), (.383, .924), (.924, -.383), (.383, -.924)];
    private bool NearStrong(int cx, int cy, int excludedLabel)
    {
        const int radius = 12;
        for (var y = Math.Max(0, cy - radius); y <= Math.Min(Height - 1, cy + radius); y++)
        {
            var low = rowStarts[y]; var high = rowStarts[y + 1];
            while (low < high)
            { var middle = low + (high - low) / 2; if (runs[middle].End <= cx - radius) low = middle + 1; else high = middle; }
            for (var i = low; i < rowStarts[y + 1] && runs[i].X <= cx + radius; i++)
            { var run = runs[i]; var c = components[run.Label]; if (run.Label != excludedLabel && c.Kind == 1 && c.Strong) return true; }
        }
        return false;
    }
    private bool OutlineAlong(int cx, int cy, double dx, double dy)
    {
        for (var distance = 4; distance <= 24; distance++)
        {
            var x = cx + (int)Math.Round(dx * distance); var y = cy + (int)Math.Round(dy * distance);
            if (x < 0 || y < 0 || x >= Width || y >= Height) continue;
            var low = rowStarts[y]; var high = rowStarts[y + 1] - 1;
            while (low <= high)
            {
                var middle = low + (high - low) / 2; var run = runs[middle];
                if (x < run.X) high = middle - 1;
                else if (x >= run.End) low = middle + 1;
                else { var c = components[run.Label]; if (c.Kind == 1 && c.Strong) return true; break; }
            }
        }
        return false;
    }
    public void ReadKinds(int y, Span<byte> destination)
    {
        if (!complete || destination.Length != Width) throw new InvalidOperationException("道路图层尚未就绪。");
        destination.Clear(); if (y < 0 || y >= Height) return;
        for (var i = rowStarts[y]; i < rowStarts[y + 1]; i++)
        {
            var run = runs[i]; var c = components[run.Label];
            if (c.Keep) destination[run.X..run.End].Fill(c.Kind);
        }
    }
    // One pixel of translucent edge coverage softens extraction boundaries. No skeletonization, path bridging or geographic resampling.
    public static void RenderRow(ReadOnlySpan<byte> above, ReadOnlySpan<byte> row, ReadOnlySpan<byte> below, Span<byte> rgba)
    {
        if (above.Length != row.Length || below.Length != row.Length || rgba.Length != row.Length * 4) throw new ArgumentException("道路图层行宽度不符。");
        rgba.Clear();
        for (var x = 0; x < row.Length; x++)
        {
            var kind = row[x]; byte alpha = 255;
            if (kind == 0)
            {
                kind = above[x] != 0 ? above[x] : below[x];
                if (kind == 0 && x > 0) kind = row[x - 1];
                if (kind == 0 && x + 1 < row.Length) kind = row[x + 1];
                alpha = 96;
                if (kind == 0) continue;
            }
            var pixel = rgba.Slice(x * 4, 4);
            if (kind == 1) { pixel[0] = 247; pixel[1] = 247; pixel[2] = 247; }
            else if (kind == 2) { pixel[0] = 255; pixel[1] = 125; pixel[2] = 80; }
            else { pixel[0] = 52; pixel[1] = 224; pixel[2] = 183; }
            pixel[3] = alpha;
        }
    }
}
