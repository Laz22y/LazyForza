using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using LazyForza.Domain;
using LazyForza.Maps;
using LazyForza.Maps.Wpf;
using LazyForza.Modules.Abstractions;
using LazyForza.Storage;
using Microsoft.Win32;
using LazyForza.Analysis;

namespace LazyForza.App;

internal sealed partial class MapWorkspace : UserControl, IDisposable
{
    private readonly LazyForzaStore store;
    private readonly DataDirectoryService directories;
    private readonly FootprintRecorder? recorder;
    private readonly MapResourceManager resources;
    private readonly MapPreferences preferences;
    private readonly Action<Guid>? openAnalysis;
    private readonly ITelemetryFeed? telemetry;
    private MapPositionTracker? position;
    private readonly Grid root = new();
    private readonly ContentControl body = new();
    private readonly TextBlock status = Text(""), footer = Text(""), count = Text("");
    private readonly Button pause;
    private readonly MapView map = new() { ContextualRegions = true, CompactScale = true, FollowPosition = false };
    private readonly HashSet<Guid> selectedTracks = [];
    private readonly HashSet<string> selectedRegions = [];
    private readonly HashSet<string> categories = ["公路", "街头", "泥地", "越野", "山道", "直线", ""];
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? historyCancellation, transferCancellation;
    private readonly DispatcherTimer timer;
    private readonly Grid flyoutHost = new() { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
    private readonly List<Button> tabs = [];
    private TrackTemplate[] tracks = [];
    private MapRouteLayer? routes;
    private MapRegionLayer? regions;
    private MapTileCache? cache;
    private MapResource? activeResource;
    private int tab, sourceFilter, period;
    private DateTime? customFrom, customTo;
    private int? vehicle;
    private Guid? pendingTrack;
    private bool disposed, loading, resourcesVisible, updatingVehiclePicker, transferBusy;
    private long shownRevision = -1;
    private TextBlock? statistics;
    private ComboBox? vehiclePicker;
    private Border? routeInfo;
    private Button? trackFilter, regionFilter;
    private Button? locateButton;
    private readonly string[] categoryNames = ["公路", "街头", "泥地", "越野", "山道", "直线"];
    internal bool Ready => cache is not null && !loading;
    internal void SelectQaTab(int value) => SelectTab(value);
    internal void SelectQaRegions(params string[] ids) { selectedRegions.UnionWith(ids); ApplyTrackFilters(); }

    public MapWorkspace(LazyForzaStore store, DataDirectoryService directories, FootprintRecorder? recorder,
        ITelemetryFeed? telemetry = null, Action<Guid>? openAnalysis = null, bool showSummary = false)
    {
        this.store = store; this.directories = directories; this.recorder = recorder;
        summaryPlayback = new(summaryMap);
        map.TrailBrush = summaryMap.TrailBrush = MapSummaryVisuals.Accent;
        summaryPlayback.StateChanged += UpdateSummaryPlayback;
        summaryPlayback.ProgressChanged += UpdateSummaryPlaybackProgress;
        resources = new(directories.MapsPath);
        preferences = new(store); map.HoverRegions = preferences.HoverRegions;
        this.openAnalysis = openAnalysis;
        InitializeRouteHover();
        this.telemetry = telemetry;
        Margin = new(-8, 0, 0, 0); FontFamily = new("Microsoft YaHei UI"); FontSize = 13;
        root.RowDefinitions.Add(new() { Height = new(48) }); root.RowDefinitions.Add(new());
        var header = new DockPanel { LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        status.VerticalAlignment = VerticalAlignment.Center; status.Margin = new(0, 0, 8, 0); right.Children.Add(status);
        pause = Button("", async () => { if (recorder is not null) await recorder.ConfigureAsync(true, !recorder.Paused); RefreshStatus(); });
        right.Children.Add(pause);
        var country = Text(T("日本", "Japan")); country.Margin = new(22, 0, 12, 0); country.VerticalAlignment = VerticalAlignment.Center; right.Children.Add(country);
        var manage = Button("⚙", ShowResources); manage.Width = 34; manage.Padding = new(4); manage.ToolTip = T("地图资源与记录", "Map resources and recording"); right.Children.Add(manage);
        DockPanel.SetDock(right, Dock.Right); header.Children.Add(right);
        var title = Text(T("地图", "Map"), 27, "TextBrush"); title.FontWeight = FontWeights.Bold; title.Margin = new(0, 0, 28, 0); title.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(title, Dock.Left); header.Children.Add(title);
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var names = new[] { T("足迹", "Footprints"), T("总结", "Summary"), T("赛道", "Tracks") };
        for (var i = 0; i < names.Length; i++)
        {
            var index = i; var item = Button(names[i], () => SelectTab(index)); item.Style = (Style)FindResource("MapTab"); item.Margin = new(0, 0, 12, 0); item.Padding = new(18, 10, 18, 10);
            tabs.Add(item); navigation.Children.Add(item);
        }
        header.Children.Add(navigation); root.Children.Add(header); Grid.SetRow(body, 1); root.Children.Add(body);
        Grid.SetRowSpan(flyoutHost, 2); Panel.SetZIndex(flyoutHost, 20); root.Children.Add(flyoutHost);
        flyoutHost.MouseDown += (_, e) => { if (ReferenceEquals(e.OriginalSource, flyoutHost)) CloseFlyout(); };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) CloseFlyout(); };
        Content = root;
        map.RegionHovered += region => footer.Text = region is null ? T("全图", "Overview") : AppLocalization.CurrentLanguage == "en" ? region.EnglishName : region.Name;
        map.RouteClicked += id => ShowRouteInfo(id);
        timer = new(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            if (!IsVisible) return;
            RefreshStatus();
            if (position is not null && store.DrivingWorldId == cache?.Package.Map.Id && telemetry?.Latest is { } frame)
            { position.Accept(frame, DateTimeOffset.UtcNow); map.Stale = position.IsStale(DateTimeOffset.UtcNow); map.SetPosition(position.Displayed?.InsideMap == true ? position.Displayed.Pixel : null); }
            if (locateButton is not null) locateButton.IsEnabled = position?.Displayed?.InsideMap == true && !map.Stale;
            if (!resourcesVisible && tab == 0 && shownRevision != (recorder?.Revision ?? 0)) _ = LoadHistoryAsync();
            if (!resourcesVisible && tab == 1 && !summaryLoading && !summaryPlayback.HasPlayback && (summaryRevision != (recorder?.Revision ?? 0) || summaryToday != DateOnly.FromDateTime(DateTime.Today))) _ = LoadSummaryAsync();
        }, Dispatcher);
        Loaded += async (_, _) => { timer.Start(); if (cache is null && !loading) await OpenMapAsync(); };
        Unloaded += (_, _) => { timer.Stop(); CloseFlyout(); };
        SelectTab(showSummary ? 1 : 0); RefreshStatus();
    }
    public void OpenTrack(Guid id)
    {
        pendingTrack = id; SelectTab(2);
        if (cache is not null) FocusPendingTrack();
    }
    private void SelectTab(int index)
    {
        historyCancellation?.Cancel();
        CancelSummary();
        HideRouteInfo();
        CloseFlyout(); tab = index; SetResourcesVisible(false);
        if (cache is null)
        {
            if (preferences.Resolve(tab, resources) is null) ShowResources();
            else
            {
                ShowMapLoading();
                _ = OpenMapAsync();
            }
            return;
        }
        if (tab == 1)
        {
            if (preferences.Resolve(tab, resources) is { } summaryResource && summaryResource != activeResource) _ = OpenMapAsync(summaryResource);
            else BuildSummary();
            return;
        }
        if (tab == 2) { selectedTracks.Clear(); selectedRegions.Clear(); sourceFilter = 0; categories.UnionWith(categoryNames); categories.Add(""); }
        var preferred = preferences.Resolve(tab, resources);
        if (preferred is not null && preferred != activeResource) _ = OpenMapAsync(preferred);
        else { BuildMap(); map.Fit(); }
    }
    private static MapRegionLayer RegionsFor(MapMetadata metadata) =>
        MapRegionLayer.Project(metadata, metadata.Id == TrackWorld.Japan
            ? MapRegionCatalog.LoadJapan() : new MapRegionCatalog(metadata.Id, string.Empty, []));

    private async Task OpenMapAsync(MapResource? requested = null)
    {
        if (loading || disposed) return;
        var resource = requested ?? preferences.Resolve(tab, resources);
        if (resource is null) { ShowResources(); return; }
        loading = true;
        try
        {
            var loaded = await Task.Run(() =>
            {
                var package = resources.OpenVerified(resource);
                try
                {
                    var available = store.ListTracks(worldId: package.Map.Id).Where(t => !t.IsRecordOnly || t.Id == pendingTrack)
                        .Select(t => store.LoadTrack(t.Id)?.Track).OfType<TrackTemplate>().Where(t => t.Points.Count >= 2).ToArray();
                    return (Package: package, Tracks: available, Routes: MapRouteLayer.Project(package.Map, available),
                        Regions: RegionsFor(package.Map));
                }
                catch { package.Dispose(); throw; }
            });
            if (disposed) { loaded.Package.Dispose(); return; }
            if (cache?.Package.Map.Id != loaded.Package.Map.Id)
            {
                historyCancellation?.Cancel();
                summaryCancellation?.Cancel();
                dateIndexTask = null;
                summaryTrailRange = null;
                summaryReport = null;
                selectedRegions.Clear();
                vehicle = null;
            }
            map.Attach(null); summaryMap.Attach(null); cache?.Dispose(); cache = new(loaded.Package); activeResource = resource;
            tracks = loaded.Tracks; routes = loaded.Routes; regions = loaded.Regions;
            map.Attach(cache); map.SetRegionLayer(regions); SetResourcesVisible(false);
            position = new(cache.Package.Map);
            if (tab == 1) BuildSummary();
            else { BuildMap(); await Dispatcher.InvokeAsync(map.Fit, DispatcherPriority.Loaded); FocusPendingTrack(); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { if (!disposed) { map.Attach(null); cache?.Dispose(); cache = null; ShowResources(error.Message); } }
        finally
        {
            loading = false;
            if (!disposed && !resourcesVisible && preferences.Resolve(tab, resources) is { } desired && desired != activeResource)
                _ = OpenMapAsync(desired);
        }
    }
    private void ShowMapLoading()
    {
        SetResourcesVisible(false);
        var label = Text(T("正在打开地图…", "Opening map…"), 13);
        label.HorizontalAlignment = HorizontalAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
        body.Content = new Border { Child = label, Background = Brush("PanelBrush"), BorderBrush = Brush("BorderBrush"),
            BorderThickness = new(1), CornerRadius = new(7), Margin = new(0, 60, 0, 0) };
    }
    private void SetResourcesVisible(bool value)
    {
        resourcesVisible = value;
        for (var i = 0; i < tabs.Count; i++)
        {
            var selected = !resourcesVisible && i == tab;
            tabs[i].Background = Brushes.Transparent;
            tabs[i].Foreground = Brush(selected ? "AccentBrush" : "MutedBrush");
            tabs[i].BorderThickness = new(0, 0, 0, selected ? 2 : 0);
            tabs[i].BorderBrush = Brush("AccentBrush");
        }
    }
    private void BuildMap()
    {
        historyCancellation?.Cancel();
        if (footer.Parent is Panel footerParent) footerParent.Children.Remove(footer);
        if (count.Parent is Panel countParent) countParent.Children.Remove(count);
        CloseFlyout();
        var layout = new Grid(); layout.RowDefinitions.Add(new() { Height = new(60) }); layout.RowDefinitions.Add(new()); layout.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 48 });
        var toolbar = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
        var basemap = BaseMapPicker();
        DockPanel.SetDock(basemap, Dock.Right); toolbar.Children.Add(basemap);
        if (tab == 2) BuildTrackToolbar(toolbar); else BuildFootprintToolbar(toolbar);
        layout.Children.Add(toolbar);
        var frame = new Border { Background = Brush("PanelBrush"), BorderBrush = Brush("BorderBrush"), BorderThickness = new(1), CornerRadius = new(7) };
        Grid.SetRow(frame, 1); Grid.SetRowSpan(frame, 2); layout.Children.Add(frame);
        var surface = new Grid(); surface.RowDefinitions.Add(new()); surface.RowDefinitions.Add(new() { Height = GridLength.Auto, MinHeight = 48 });
        frame.Child = surface;
        var drawing = new Grid { Background = Brush("PanelBrush"), ClipToBounds = true };
        if (map.Parent is Panel oldParent) oldParent.Children.Remove(map);
        drawing.Children.Add(map);
        var fit = Button(T("全图", "Overview"), map.Fit); fit.HorizontalAlignment = HorizontalAlignment.Left; fit.VerticalAlignment = VerticalAlignment.Top; fit.Margin = new(14); drawing.Children.Add(fit);
        var zoom = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(14) };
        var regionToggle = new ToggleButton { Style = (Style)FindResource("MapRegionToggle"), Width = 34, Height = 36, IsChecked = preferences.HoverRegions, Margin = new(0, 0, 0, 12) };
        var regionIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M2,5 L8,2 L17,5 L16,17 L9,15 L2,18 Z M8,2 L9,15 M2,9 L16,11"), Width = 18, Height = 18, Stretch = Stretch.Uniform, StrokeThickness = 1.4, StrokeLineJoin = PenLineJoin.Round };
        regionIcon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = regionToggle }); regionToggle.Content = regionIcon;
        AutomationProperties.SetName(regionToggle, T("悬停显示区域", "Show regions on hover")); regionToggle.ToolTip = T("悬停显示区域", "Show regions on hover");
        regionToggle.Checked += (_, _) => preferences.HoverRegions = map.HoverRegions = true;
        regionToggle.Unchecked += (_, _) => preferences.HoverRegions = map.HoverRegions = false;
        zoom.Children.Add(regionToggle);
        var plus = Button("+", () => map.Zoom(1.5)); var minus = Button("−", () => map.Zoom(1 / 1.5)); plus.Width = minus.Width = 34;
        zoom.Children.Add(plus); minus.Margin = new(0, 4, 0, 0); zoom.Children.Add(minus);
        var locate = Button("⊙", () => { if (position?.Displayed is { InsideMap: true } here) { map.Viewport.SetCenter(here.Pixel); map.InvalidateVisual(); } });
        locate.Width = 34; locate.Padding = new(4); locate.IsEnabled = false; locateButton = locate;
        locate.Margin = new(0, 12, 0, 0); locate.ToolTip = T("当前位置", "Current position"); zoom.Children.Add(locate); drawing.Children.Add(zoom);
        routeInfo = CreateRouteInfo();
        drawing.Children.Add(routeInfo); surface.Children.Add(drawing);
        var bottom = new Grid { Margin = new(14, 0, 10, 0) }; bottom.ColumnDefinitions.Add(new()); bottom.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        footer.Text = T("全图", "Overview"); footer.VerticalAlignment = VerticalAlignment.Center; footer.MinWidth = 84; bottom.Children.Add(footer);
        var legend = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(legend, 1); bottom.Children.Add(legend);
        bottom.SizeChanged += (_, _) => legend.MaxWidth = Math.Max(100, bottom.ActualWidth - (bottom.ActualWidth < 1000 ? 94 : 200));
        if (tab == 2)
            foreach (var category in categoryNames)
            {
                var label = new StackPanel { Orientation = Orientation.Horizontal };
                label.Children.Add(new Border { Width = 22, Height = 3, CornerRadius = new(2), Background = new SolidColorBrush(MapView.RouteCategoryColor(category)), Margin = new(0, 0, 9, 0) });
                label.Children.Add(Text(CategoryName(category), 13, "TextBrush"));
                var check = new CheckBox { Content = label, IsChecked = categories.Contains(category), Foreground = Brush("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(check, CategoryName(category));
                check.Checked += (_, _) => { categories.Add(category); ApplyTrackFilters(); };
                check.Unchecked += (_, _) => { categories.Remove(category); ApplyTrackFilters(); };
                legend.Children.Add(new Border { Child = check, BorderBrush = Brush("BorderBrush"), BorderThickness = new(1), CornerRadius = new(5), Padding = new(8, 5, 8, 5), Margin = new(0, 6, 6, 6) });
            }
        Grid.SetRow(bottom, 1); surface.Children.Add(bottom); body.Content = layout;
        map.SetRouteLayer(tab == 2 ? routes : null); map.Footprints = null;
        if (tab == 2) ApplyTrackFilters(); else _ = LoadHistoryAsync();
    }
    private void BuildTrackToolbar(DockPanel toolbar)
    {
        trackFilter = Filter(T("搜索并选择赛道", "Search and select tracks"), () => tracks.Select(t => (t.Id.ToString(), AppLocalization.Literal(t.Name))),
            id => selectedTracks.Contains(Guid.Parse(id)), (id, value) => { if (value) selectedTracks.Add(Guid.Parse(id)); else selectedTracks.Remove(Guid.Parse(id)); ApplyTrackFilters(); },
            () => { selectedTracks.Clear(); ApplyTrackFilters(); }, true);
        trackFilter.Width = 240; toolbar.Children.Add(trackFilter);
        regionFilter = Filter(T("区域  全部", "Regions  All"), () => regions!.Regions.Select(r => (r.Id, AppLocalization.CurrentLanguage == "en" ? r.EnglishName : r.Name)),
            selectedRegions.Contains, (id, value) => { if (value) selectedRegions.Add(id); else selectedRegions.Remove(id); ApplyTrackFilters(); },
            () => { selectedRegions.Clear(); ApplyTrackFilters(); }); toolbar.Children.Add(regionFilter);
        var source = new ComboBox { MinWidth = 155, MinHeight = 36, Height = 36, Margin = new(8, 0, 16, 0), ItemsSource = new[] { T("来源  全部", "Source  All"), T("官方赛道", "Official"), T("自定义赛道", "Custom") }, SelectedIndex = sourceFilter };
        AutomationProperties.SetName(source, T("赛道来源", "Track source"));
        source.SelectionChanged += (_, _) => { sourceFilter = source.SelectedIndex; ApplyTrackFilters(); }; toolbar.Children.Add(source);
        count.VerticalAlignment = VerticalAlignment.Center; toolbar.Children.Add(count);
    }
    private Button Filter(string label, Func<IEnumerable<(string Id, string Name)>> options, Func<string, bool> selected,
        Action<string, bool> changed, Action clear, bool search = false)
    {
        var button = Button(label, () => { }); button.Style = (Style)FindResource("MapFilterButton"); button.Padding = new(14, 0, 14, 0); button.Margin = new(0, 0, 8, 0);
        var panel = new StackPanel(); var list = new StackPanel(); var query = new TextBox { Margin = new(0, 0, 0, 8), MinWidth = 260 };
        void Refresh()
        {
            list.Children.Clear();
            foreach (var option in options().Where(o => !search || o.Name.Contains(query.Text, StringComparison.CurrentCultureIgnoreCase)))
            {
                var check = new CheckBox { Content = option.Name, IsChecked = selected(option.Id), Margin = new(4, 6, 4, 6), Foreground = Brush("TextBrush") };
                check.Checked += (_, _) => changed(option.Id, true); check.Unchecked += (_, _) => changed(option.Id, false); list.Children.Add(check);
            }
        }
        if (search) { query.ToolTip = T("搜索赛道", "Search tracks"); query.TextChanged += (_, _) => Refresh(); panel.Children.Add(query); }
        panel.Children.Add(Button(T("全部", "All"), () => { clear(); Refresh(); }));
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var popup = new Border { Child = panel, Width = search ? 360 : 260, Padding = new(12), Background = Brush("CardBrush"), BorderBrush = Brush("BorderBrush"), BorderThickness = new(1), CornerRadius = new(7), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        button.Click += (_, _) =>
        {
            query.Text = ""; Refresh(); var point = button.TranslatePoint(new(0, button.ActualHeight + 6), root);
            popup.Margin = new(Math.Clamp(point.X, 0, Math.Max(0, root.ActualWidth - popup.Width)), point.Y, 0, 0);
            CloseFlyout(); flyoutHost.Children.Add(popup); flyoutHost.Visibility = Visibility.Visible; if (search) query.Focus();
        }; return button;
    }
    private void ApplyTrackFilters()
    {
        if (routes is null) return;
        HideRouteInfo();
        var sourceIds = tracks.Where(t => sourceFilter == 0 || (t.CatalogKind == TrackCatalogKind.PlaygroundOfficial) == (sourceFilter == 1)).Select(t => t.Id).ToHashSet();
        map.VisibleRouteIds = routes.Routes.Where(r => sourceIds.Contains(r.Id) && categories.Contains(categoryNames.Contains(r.Category) ? r.Category! : "") &&
            (selectedTracks.Count == 0 || selectedTracks.Contains(r.Id)) &&
            (selectedRegions.Count == 0 || regions!.Regions.Any(region => selectedRegions.Contains(region.Id) && MapRouteSelection.Intersects(r, region))))
            .Select(r => r.Id).ToHashSet();
        if (routeInfo?.Tag is Guid shownRoute && !map.VisibleRouteIds.Contains(shownRoute)) routeInfo.Visibility = Visibility.Collapsed;
        count.Text = T($"{map.VisibleRouteIds.Count} 条赛道", $"{map.VisibleRouteIds.Count} tracks");
        if (trackFilter is not null) trackFilter.Content = selectedTracks.Count == 0 ? T("搜索并选择赛道", "Search and select tracks") : T($"已选 {selectedTracks.Count} 条赛道", $"{selectedTracks.Count} tracks selected");
        if (regionFilter is not null) regionFilter.Content = selectedRegions.Count == 0 ? T("区域  全部", "Regions  All") : T($"区域  {selectedRegions.Count} 个", $"Regions  {selectedRegions.Count}");
        if (regionFilter is not null) regionFilter.ToolTip = null;
        if (regionFilter is not null && selectedRegions.Count > 0)
        {
            var names = regions!.Regions.Where(r => selectedRegions.Contains(r.Id)).Select(r => AppLocalization.CurrentLanguage == "en" ? r.EnglishName : r.Name).ToArray();
            regionFilter.ToolTip = string.Join("、", names);
            if (names.Length == 1) regionFilter.Content = names[0];
        }
        map.InvalidateVisual();
    }
    private void FocusPendingTrack()
    {
        if (pendingTrack is not { } id || routes?.Routes.Any(r => r.Id == id) != true) return;
        selectedTracks.Clear(); selectedTracks.Add(id); ApplyTrackFilters(); map.SelectRoute(id); map.FitRoutes(); map.SelectRoute(null); ShowRouteInfo(id); pendingTrack = null;
    }
    private void BuildFootprintToolbar(DockPanel toolbar)
    {
        var date = Button("", () => { }); date.Style = (Style)FindResource("MapFilterButton"); date.MinWidth = 140; date.Margin = new(0, 0, 8, 0);
        var names = new[] { T("今天", "Today"), T("最近 7 天", "Last 7 days"), T("全部时间", "All time") };
        void RefreshDate() => date.Content = period == 3 ? $"{customFrom:yyyy.MM.dd} — {customTo:MM.dd}" : names[period];
        RefreshDate(); AutomationProperties.SetName(date, T("足迹日期", "Footprint dates"));
        date.Click += async (_, _) =>
        {
            var dates = await RecordedDates();
            if (disposed || tab != 0 || resourcesVisible || !date.IsVisible) return;
            var panel = new StackPanel();
            var presets = new UniformGrid { Columns = 3, Margin = new(0, 0, 0, 14) };
            for (var i = 0; i < names.Length; i++)
            {
                var choice = i;
                var preset = MapSummaryVisuals.Action(names[i], () => { period = choice; RefreshDate(); CloseFlyout(); _ = LoadHistoryAsync(); });
                preset.Padding = new(4); preset.Margin = new(2, 0, 2, 0); presets.Children.Add(preset);
            }
            panel.Children.Add(presets);
            panel.Children.Add(new MapDateRangePicker(DateOnly.FromDateTime(customFrom ?? DateTime.Today), DateOnly.FromDateTime(customTo ?? DateTime.Today), (from, to) =>
            {
                customFrom = from.ToDateTime(TimeOnly.MinValue); customTo = to.ToDateTime(TimeOnly.MinValue); period = 3;
                RefreshDate(); CloseFlyout(); _ = LoadHistoryAsync();
            }, (candidate, mode) => dates?.HasRecords(candidate, mode) ?? true));
            ShowSummaryFlyout(panel, 360, date);
        };
        toolbar.Children.Add(date);
        vehiclePicker = new ComboBox { MinWidth = 120, MaxWidth = 180, Margin = new(0, 0, 12, 0) };
        AutomationProperties.SetName(vehiclePicker, T("车辆", "Vehicle"));
        vehiclePicker.Items.Add(new ComboBoxItem { Content = T("全部车辆", "All vehicles") }); vehiclePicker.SelectedIndex = 0;
        vehiclePicker.SelectionChanged += (_, _) => { if (updatingVehiclePicker) return; vehicle = (vehiclePicker.SelectedItem as ComboBoxItem)?.Tag as int?; _ = LoadHistoryAsync(); }; toolbar.Children.Add(vehiclePicker);
        var presentation = new ComboBox { ItemsSource = new[] { T("轨迹", "Trails"), T("热力图", "Heatmap") }, SelectedIndex = map.Heatmap ? 1 : 0, MinWidth = 85, Margin = new(0, 0, 16, 0) };
        AutomationProperties.SetName(presentation, T("足迹显示", "Footprint display"));
        presentation.SelectionChanged += (_, _) => { map.Heatmap = presentation.SelectedIndex == 1; map.InvalidateVisual(); }; toolbar.Children.Add(presentation);
        statistics = Text(""); statistics.VerticalAlignment = VerticalAlignment.Center; toolbar.Children.Add(statistics);
    }
    private async Task LoadHistoryAsync()
    {
        if (cache is null || tab != 0 || resourcesVisible || disposed) return;
        historyCancellation?.Cancel(); historyCancellation?.Dispose(); historyCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = historyCancellation.Token; var metadata = cache.Package.Map;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var calendar = period switch
        {
            0 => FootprintRange.Create(FootprintPeriod.Day, today),
            1 => FootprintRange.Create(FootprintPeriod.Custom, today.AddDays(-6), today),
            3 => FootprintRange.Create(FootprintPeriod.Custom, DateOnly.FromDateTime(customFrom ?? DateTime.Today), DateOnly.FromDateTime(customTo ?? DateTime.Today)),
            _ => null
        };
        var from = calendar?.QueryFrom ?? DateTimeOffset.MinValue;
        var to = calendar?.QueryTo ?? DateTimeOffset.MaxValue;
        var selectedVehicle = vehicle; shownRevision = recorder?.Revision ?? 0;
        footer.Text = T("正在加载足迹…", "Loading footprints…");
        try
        {
            var result = await Task.Run(() =>
            {
                var all = store.ListFootprints(from, to, worldId: metadata.Id).Where(s => calendar is null || calendar.Contains(FootprintReport.LocalDate(s))).ToArray();
                var chosen = all.Where(s => selectedVehicle is null || s.CarOrdinal == selectedVehicle).ToArray();
                var stride = Math.Max(1, (int)Math.Ceiling(chosen.Sum(s => (long)s.PointCount) / 150000d));
                var trails = new List<IReadOnlyList<MapPoint>>(); var heat = new Dictionary<(int X, int Y), double>(); var missing = 0;
                foreach (var summary in chosen)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var chunk = FootprintFile.Read(FootprintFile.ResolvePath(directories.FootprintsPath, summary.RelativePath));
                        if (chunk.Summary.MapId != summary.MapId || chunk.Summary.Id != summary.Id) { missing++; continue; }
                        var trail = new List<MapPoint>();
                        for (var i = 0; i < chunk.Points.Count; i++)
                        {
                            var point = chunk.Points[i]; var pixel = metadata.WorldToPixel.Transform(point.Position.X, point.Position.Z);
                            if (i % stride == 0 || i == chunk.Points.Count - 1) trail.Add(pixel);
                            var key = ((int)Math.Floor(pixel.X / 256), (int)Math.Floor(pixel.Y / 256));
                            var seconds = i == 0 ? 0 : (point.ElapsedMilliseconds - chunk.Points[i - 1].ElapsedMilliseconds) / 1000d;
                            heat[key] = heat.GetValueOrDefault(key) + seconds;
                        }
                        trails.Add(trail);
                    }
                    catch (Exception error) when (error is IOException or System.Text.Json.JsonException) { missing++; }
                }
                var drawing = new MapFootprintDrawing(trails, heat.Select(h => (new MapPoint(h.Key.X * 256 + 128, h.Key.Y * 256 + 128), h.Value)));
                return (All: all, Chosen: chosen, Drawing: drawing, Missing: missing);
            }, token);
            token.ThrowIfCancellationRequested(); map.Footprints = result.Drawing; map.InvalidateVisual();
            if (statistics is not null) statistics.Text = T($"{result.Chosen.Sum(s => s.DistanceMeters) / 1000:0.0} km   {result.Chosen.Sum(s => s.DrivingSeconds) / 3600:0.0} 小时   {result.Chosen.Select(s => s.CarOrdinal).Distinct().Count()} 辆车",
                $"{result.Chosen.Sum(s => s.DistanceMeters) / 1000:0.0} km   {result.Chosen.Sum(s => s.DrivingSeconds) / 3600:0.0} h   {result.Chosen.Select(s => s.CarOrdinal).Distinct().Count()} cars");
            if (vehiclePicker is not null)
            {
                updatingVehiclePicker = true;
                try
                {
                    vehiclePicker.Items.Clear();
                    vehiclePicker.Items.Add(new ComboBoxItem { Content = T("全部车辆", "All vehicles") });
                    var ordinals = result.All.Select(s => s.CarOrdinal).Concat(selectedVehicle is { } selected ? [selected] : Array.Empty<int>());
                    foreach (var ordinal in ordinals.Distinct().Order())
                        vehiclePicker.Items.Add(new ComboBoxItem { Content = VehicleNameCatalog.TryGetName(ordinal) ?? T($"车辆 {ordinal}", $"Car {ordinal}"), Tag = ordinal });
                    vehiclePicker.SelectedItem = vehiclePicker.Items.Cast<ComboBoxItem>().First(item => Equals(item.Tag, selectedVehicle));
                }
                finally { updatingVehiclePicker = false; }
            }
            footer.Text = result.Missing > 0 ? T("部分足迹文件无法读取", "Some footprint files could not be read") : result.Chosen.Length == 0 ? T("暂无足迹", "No footprints") : T("全图", "Overview");
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        { if (!disposed) footer.Text = T("足迹读取失败", "Could not load footprints"); }
    }
    private void ShowResources() => ShowResources(null);
    private void ShowResources(string? error)
    {
        CloseFlyout(); HideRouteInfo(); SetResourcesVisible(true); historyCancellation?.Cancel(); CancelSummary();
        var panel = new StackPanel { MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(Text(T("地图资源", "Map resources"), 24, "TextBrush"));
        var intro = Text(T("选择底图，查看足迹与赛道。", "Choose a map to view footprints and tracks.")); intro.Margin = new(0, 8, 0, 22); panel.Children.Add(intro);
        var choices = new Dictionary<MapResource, CheckBox>();
        var deleteButtons = new List<Button>();
        foreach (var resource in MapResourceManager.Catalog)
        {
            var installed = resources.Installed(resource) && error is null;
            var check = new CheckBox { IsChecked = resources.Installed(resource) || resource == MapResourceManager.Roads, IsEnabled = !installed, VerticalAlignment = VerticalAlignment.Center,
                Content = MapResourceControls.Name(resource), FontSize = 16, Foreground = Brush("TextBrush") };
            choices.Add(resource, check); var row = new DockPanel();
            if (resources.Installed(resource))
            {
                var delete = DeleteResourceButton(resource); delete.IsEnabled = !loading && !transferBusy;
                DockPanel.SetDock(delete, Dock.Right); row.Children.Add(delete); deleteButtons.Add(delete);
            }
            var size = Text(installed ? T("已安装", "Installed") : $"{resource.Bytes / 1048576d:0.00} MiB"); size.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(size, Dock.Right); row.Children.Add(size); row.Children.Add(check);
            var card = new Border { Child = row, Padding = new(20), Margin = new(0, 0, 10, 12), BorderBrush = Brush("BorderBrush"), BorderThickness = new(1), Background = Brush("CardBrush"), CornerRadius = new(7), MinWidth = 600 }; panel.Children.Add(card);
        }
        var collect = new CheckBox { Content = T("记录驾驶足迹", "Record driving footprints"), IsChecked = recorder?.Enabled == true || store.GetAppSetting("map.collection.prompted") is null, Foreground = Brush("TextBrush"), Margin = new(0, 12, 0, 8) }; panel.Children.Add(collect);
        var guidance = Text(T("接收 FH6 遥测时自动记录道路与越野轨迹，可随时暂停。", "Automatically record road and off-road driving from FH6 telemetry. Pause at any time.")); guidance.TextWrapping = TextWrapping.Wrap; panel.Children.Add(guidance);
        var autoPlay = new CheckBox { Content = T("自动播放总结动画", "Automatically play summary animations"), IsChecked = preferences.AutoPlaySummary, Foreground = Brush("TextBrush"), Margin = new(0, 22, 0, 0) };
        autoPlay.Checked += (_, _) => preferences.AutoPlaySummary = true;
        autoPlay.Unchecked += (_, _) => preferences.AutoPlaySummary = false;
        panel.Children.Add(autoPlay);
        var source = new ComboBox { ItemsSource = new[] { "GitCode", "GitHub" }, SelectedIndex = 0, Width = 130, Margin = new(0, 0, 12, 0) };
        var message = Text(error ?? ""); message.TextWrapping = TextWrapping.Wrap; message.Margin = new(0, 16, 0, 10); panel.Children.Add(message);
        var progress = new ProgressBar { Height = 3, Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new(0, 0, 0, 12) }; panel.Children.Add(progress);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 16, 0, 0) }; panel.Children.Add(actions);
        var downloadActions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 12, 0) };
        downloadActions.Children.Add(source); actions.Children.Add(downloadActions);
        var download = Button(T("下载所选资源", "Download selected"), () => { }); downloadActions.Children.Add(download);
        var import = Button(T("导入本地资源", "Import package"), () => { }); actions.Children.Add(import);
        var cancel = Button(T("取消", "Cancel"), () => transferCancellation?.Cancel()); cancel.Margin = new(12, 0, 0, 0); cancel.Visibility = Visibility.Collapsed; actions.Children.Add(cancel);
        MapResource[] ChosenDownloads() => choices.Where(p => p.Value.IsChecked == true && (error is not null || !resources.Installed(p.Key))).Select(p => p.Key).ToArray();
        void RefreshDownloadActions()
        {
            downloadActions.Visibility = ChosenDownloads().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            download.IsEnabled = import.IsEnabled = source.IsEnabled = !transferBusy;
            foreach (var choice in choices) choice.Value.IsEnabled = !transferBusy && (error is not null || !resources.Installed(choice.Key));
        }
        foreach (var choice in choices.Values)
        { choice.Checked += (_, _) => RefreshDownloadActions(); choice.Unchecked += (_, _) => RefreshDownloadActions(); }
        RefreshDownloadActions();
        async Task CompleteAsync(Func<CancellationToken, Task> operation)
        {
            transferCancellation?.Dispose(); transferCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            transferBusy = true; foreach (var button in deleteButtons) button.IsEnabled = false;
            RefreshDownloadActions(); progress.Visibility = cancel.Visibility = Visibility.Visible; message.Text = "";
            try
            {
                await operation(transferCancellation.Token);
                if (recorder is not null) await recorder.ConfigureAsync(collect.IsChecked == true, false);
                store.SetAppSetting("map.collection.prompted", "true"); await OpenMapAsync(); RefreshStatus();
            }
            catch (OperationCanceledException) { message.Text = T("下载已取消", "Download cancelled"); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            { message.Text = exception.Message; }
            finally { transferBusy = false; foreach (var button in deleteButtons) button.IsEnabled = true; RefreshDownloadActions(); progress.Visibility = cancel.Visibility = Visibility.Collapsed; }
        }
        download.Click += async (_, _) =>
        {
            var chosen = ChosenDownloads();
            if (chosen.Length == 0 || transferBusy) { RefreshDownloadActions(); return; }
            await CompleteAsync(async token =>
            { foreach (var resource in chosen) await resources.DownloadAsync(resource, source.SelectedIndex == 1, new Progress<double>(value => progress.Value = value), token); });
        };
        import.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "LazyForza map (*.lfzmap)|*.lfzmap", Multiselect = true };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) await CompleteAsync(async token => { foreach (var file in dialog.FileNames) await resources.ImportAsync(file, token); });
        };
        if (resources.Preferred is not null)
        {
            var done = Button(T("完成", "Done"), async () => { if (recorder is not null) await recorder.ConfigureAsync(collect.IsChecked == true, recorder.Paused); store.SetAppSetting("map.collection.prompted", "true"); SetResourcesVisible(false); if (cache is not null) { if (tab == 1) BuildSummary(); else BuildMap(); } else await OpenMapAsync(); });
            done.Margin = new(12, 0, 0, 0); actions.Children.Add(done);
        }
        body.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    }
    private void RefreshStatus()
    {
        status.Text = recorder?.Error is not null ? T("记录已暂停", "Recording paused") : recorder?.Enabled != true ? T("记录已关闭", "Recording off") : recorder.Paused ? T("已暂停", "Paused") : recorder.Receiving ? T("● 记录中", "● Recording") : T("等待遥测", "Waiting for telemetry");
        status.Foreground = Brush(recorder?.Receiving == true ? "SuccessBrush" : "MutedBrush"); status.ToolTip = recorder?.Error;
        pause.Content = recorder?.Paused == true ? T("继续", "Resume") : T("暂停", "Pause"); pause.Visibility = recorder?.Enabled == true ? Visibility.Visible : Visibility.Collapsed;
    }
    private static string CategoryName(string name) => AppLocalization.Literal(name);
    private static string T(string chinese, string english) => MapText.T(chinese, english);
    private static Brush Brush(string key) => key == "AccentBrush" ? MapSummaryVisuals.Accent : (Brush)Application.Current.FindResource(key);
    private static TextBlock Text(string value, double size = 12, string brush = "MutedBrush") => new() { Text = value, FontSize = size, Foreground = Brush(brush) };
    private static Button Button(string text, Action action)
    { var button = new Button { Content = text, Style = (Style)Application.Current.FindResource("MapButton"), Padding = new(12, 6, 12, 6) }; button.Click += (_, _) => action(); return button; }
    public void Dispose()
    {
        disposed = true; timer.Stop(); lifetime.Cancel(); historyCancellation?.Cancel(); transferCancellation?.Cancel();
        CloseFlyout(); HideRouteInfo();
        CancelSummary(); summaryPlayback.Dispose(); summaryMap.Attach(null); summaryCancellation?.Dispose();
        map.Attach(null); cache?.Dispose(); historyCancellation?.Dispose(); transferCancellation?.Dispose(); lifetime.Dispose();
    }
    private void CloseFlyout() { flyoutHost.Children.Clear(); flyoutHost.Visibility = Visibility.Collapsed; }
}
