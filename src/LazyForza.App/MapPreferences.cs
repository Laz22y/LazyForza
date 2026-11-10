using LazyForza.Storage;

namespace LazyForza.App;

internal sealed class MapPreferences(LazyForzaStore store)
{
    private static readonly string[] Tabs = ["footprints", "summary", "tracks"];
    public bool HoverRegions
    {
        get => bool.TryParse(store.GetAppSetting("map.hoverRegions"), out var enabled) && enabled;
        set => store.SetAppSetting("map.hoverRegions", value.ToString());
    }
    public bool AutoPlaySummary
    {
        get => !bool.TryParse(store.GetAppSetting("map.summary.autoPlay"), out var enabled) || enabled;
        set => store.SetAppSetting("map.summary.autoPlay", value.ToString());
    }
    public MapResource? Resolve(int tab, MapResourceManager resources) =>
        MapResourceManager.Catalog.FirstOrDefault(r => r.Id == store.GetAppSetting(Key(tab)) && resources.Installed(r)) ?? resources.Preferred;
    public void Select(int tab, MapResource resource) => store.SetAppSetting(Key(tab), resource.Id);
    private static string Key(int tab) => "map.basemap." + Tabs[tab];
}
