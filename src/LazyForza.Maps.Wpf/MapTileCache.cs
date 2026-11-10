using System.Windows.Media.Imaging;

namespace LazyForza.Maps.Wpf;

// A shared, bounded decoded-tile cache; viewport requests replace obsolete work instead of queuing it.
public sealed class MapTileCache : IDisposable
{
    private readonly object sync = new();
    private readonly Dictionary<(MapTileKey Tile, bool Muted), (BitmapSource Image, long Touch, long Bytes)> cache = [];
    private readonly Dictionary<Guid, (MapTileKey Tile, bool Muted)[]> demand = [];
    private readonly HashSet<(MapTileKey Tile, bool Muted)> failed = [];
    private bool running, disposed;
    private long clock, bytes;
    public MapPackage Package { get; }
    public long BudgetBytes { get; }
    public long DecodedBytes { get { lock (sync) return bytes; } }
    public string? Error { get; private set; }
    public event Action? Changed;
    public MapTileCache(MapPackage package, long budgetBytes = 96 * 1024 * 1024)
    { Package = package; BudgetBytes = Math.Max(8 * 1024 * 1024, budgetBytes); }
    public BitmapSource? Get(MapTileKey tile, bool muted = false)
    {
        lock (sync)
        {
            var key = (tile, muted);
            if (!cache.TryGetValue(key, out var entry)) return null;
            cache[key] = (entry.Image, ++clock, entry.Bytes); return entry.Image;
        }
    }
    public void SetDemand(Guid consumer, IEnumerable<MapTileKey> keys, bool muted = false)
    {
        lock (sync)
        {
            if (disposed) return;
            demand[consumer] = keys.Distinct().Take(256).Select(k => (k, muted)).ToArray();
            if (running || !demand.Values.SelectMany(v => v).Any(k => !cache.ContainsKey(k) && !failed.Contains(k))) return;
            running = true; _ = Task.Run(Load);
        }
    }
    public void Release(Guid consumer) { lock (sync) demand.Remove(consumer); }
    private void Load()
    {
        while (true)
        {
            (MapTileKey Tile, bool Muted) key;
            lock (sync)
            {
                var next = demand.Values.SelectMany(v => v).Where(k => !cache.ContainsKey(k) && !failed.Contains(k)).Select(k => ((MapTileKey Tile, bool Muted)?)k).FirstOrDefault();
                if (disposed || next is null) { running = false; return; }
                key = next.Value;
            }
            try
            {
                var size = Package.TileImageSize(key.Tile);
                var image = TileCodec.Decode(Package.ReadTile(key.Tile), size.Width, size.Height);
                if (key.Muted) image = TileCodec.Mute(image);
                var cost = (long)size.Width * size.Height * 4;
                lock (sync)
                {
                    if (disposed) { running = false; return; }
                    cache[key] = (image, ++clock, cost); bytes += cost;
                    while (bytes > BudgetBytes && cache.Count > 1)
                    {
                        var oldest = cache.MinBy(p => p.Value.Touch); bytes -= oldest.Value.Bytes; cache.Remove(oldest.Key);
                    }
                }
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException)
            { lock (sync) { failed.Add(key); Error = error.Message; } }
            Changed?.Invoke();
            // If more tiles are requested than fit, avoid repeatedly decoding the ones just evicted.
            lock (sync)
            {
                if (bytes > BudgetBytes - 2 * 1024 * 1024) { running = false; return; }
            }
        }
    }
    public void Dispose()
    {
        lock (sync) { if (disposed) return; disposed = true; demand.Clear(); cache.Clear(); bytes = 0; }
        Package.Dispose();
    }
}
