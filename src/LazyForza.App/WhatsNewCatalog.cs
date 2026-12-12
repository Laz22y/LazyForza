using System.Windows;
using LazyForza.Domain;
using LazyForza.Update;

namespace LazyForza.App;

internal enum WhatsNewAction
{
    ConfigureRaceSummary,
    PreviewRaceSummary,
    ConfigureEnrollment,
    PreviewEnrollment,
    ConfigureSeasonalFinish,
    PreviewSeasonalFinish,
    OpenSeasonal,
    OpenOfficialTrackCatalog,
    ConfigureFormulaHud,
    OpenMap,
    OpenDrivingSummary,
    OpenHudSettings,
    OpenCurrentRace,
    OpenLapAnalysis,
    OpenEstateRace,
    OpenTelemetrySettings,
    OpenGeneralSettings
}

internal sealed record WhatsNewScreenshot(string FileName, string AccessibleName, Int32Rect? Crop = null, bool Compact = false)
{
    public Uri Source => new($"pack://application:,,,/LazyForza.App;component/Assets/WhatsNew/{FileName}");
}

internal sealed record WhatsNewHighlight(string Id, string Title, string Summary, string ActionLabel, WhatsNewAction Action,
    bool? Enabled = null, WhatsNewScreenshot? Screenshot = null, WhatsNewScreenshot? SecondaryScreenshot = null);

internal sealed record WhatsNewPage(UpdateSemanticVersion Version, IReadOnlyList<WhatsNewHighlight> Highlights, string ReleaseName);

internal static class WhatsNewCatalog
{
    internal const string LocalUpgradeDemoVersion = "1.6.2-whats-new-1";

    // See docs/development/WHATS_NEW.md before preparing the next release.
    private static readonly (UpdateSemanticVersion Version, Func<SeasonalFinishHudSettings, WhatsNewHighlight[]> Highlights)[] Releases =
    [
        (UpdateSemanticVersion.Parse("1.6.3"), Highlights163),
        (UpdateSemanticVersion.Parse("1.6.2"), _ => Highlights162()),
        (UpdateSemanticVersion.Parse("1.6.1"), Highlights161),
        (UpdateSemanticVersion.Parse("1.6.1-formula-15"), Highlights161),
        (UpdateSemanticVersion.Parse("1.6.0"), _ => MapHighlights()),
        (UpdateSemanticVersion.Parse("1.5.5"), _ => CityLifeHighlights()),
        (UpdateSemanticVersion.Parse("1.5.4"), _ => GridLinkHighlights()),
        (UpdateSemanticVersion.Parse("1.5.3"), _ => RadioCheckHighlights()),
        (UpdateSemanticVersion.Parse("1.5.1"), _ => AppearanceHighlights())
    ];

    internal static IReadOnlyList<WhatsNewPage> PagesThrough(UpdateSemanticVersion current, SeasonalFinishHudSettings notifications,
        IReadOnlySet<string>? seen = null, UpdateSemanticVersion? firstVersion = null)
    {
        var excluded = seen is null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(seen, StringComparer.Ordinal);
        var pages = new List<WhatsNewPage>();
        // The local demo needs a current page and must compare newer than 1.6.1.
        var releases = current.Value == LocalUpgradeDemoVersion
            ? Releases.Prepend((Version: current, Highlights: (Func<SeasonalFinishHudSettings, WhatsNewHighlight[]>)Highlights161))
            : Releases;
        foreach (var release in releases.OrderByDescending(release => release.Version))
        {
            if (release.Version.CompareTo(current) > 0 || release.Version.CompareTo(firstVersion) < 0) continue;
            var items = release.Highlights(notifications).Where(item => excluded.Add(item.Id)).ToArray();
            if (items.Length > 0) pages.Add(new(release.Version, items, ReleaseName(release.Version.Value)));
        }
        return pages;
    }

    private static string ReleaseName(string version) => version switch
    {
        "1.6.1" => "Playlist Update",
        "1.6.0" => T("release.mapUpdate", "地图更新"),
        "1.5.5" => "City Life",
        "1.5.4" => T("release.gridLink", "赛道相连"),
        "1.5.3" => "Radio Check",
        _ when version == ApplicationVersionInfo.Informational => ApplicationVersionInfo.ReleaseName,
        _ => ""
    };

    // The original popup only offered the three cards from these two builds.
    internal static IEnumerable<string> LegacyShownIds(string version) =>
        version is "1.6.1" or "1.6.1-formula-15" ? ["seasonalFinish", "seasonalProgress", "formula"] : [];

    private static WhatsNewHighlight[] Highlights163(SeasonalFinishHudSettings settings) =>
    [
        new("raceSummary", T("raceSummary.title", "赛后摘要"),
            settings.ShowRaceSummary
                ? T("raceSummary.on", "回到自由驾驶后，查看本场最快圈或完赛用时，以及与赛前最佳成绩的差距。")
                : T("raceSummary.off", "开启后，回到自由驾驶即可查看本场最快圈或完赛用时。"),
            settings.ShowRaceSummary ? T("raceSummary.preview", "预览赛后摘要") : T("raceSummary.configure", "设置赛后摘要"),
            settings.ShowRaceSummary ? WhatsNewAction.PreviewRaceSummary : WhatsNewAction.ConfigureRaceSummary,
            settings.ShowRaceSummary),
        new("trackEnrollment", T("trackEnrollment.title", "赛道录入提示"),
            settings.ShowTrackEnrollment
                ? T("trackEnrollment.on", "手动录入赛道、起终点线或维修区时，HUD 会提示下一步和重试原因。")
                : T("trackEnrollment.off", "开启后，手动录入普通赛道或地产环道时可在 HUD 查看操作提示。"),
            settings.ShowTrackEnrollment ? T("trackEnrollment.preview", "预览录入提示") : T("trackEnrollment.configure", "设置录入提示"),
            settings.ShowTrackEnrollment ? WhatsNewAction.PreviewEnrollment : WhatsNewAction.ConfigureEnrollment,
            settings.ShowTrackEnrollment),
        new("playlistOverview", T("playlistOverview.title", "季节赛活动一览"),
            T("playlistOverview.summary", "每项锦标赛都有独立卡片，七项每日挑战的完整要求也可一次查看。"),
            T("seasonalSeriesCovers.open", "打开季节赛"), WhatsNewAction.OpenSeasonal)
    ];

    private static WhatsNewHighlight[] Highlights162() =>
    [
        new("seasonalSeriesCovers", T("seasonalSeriesCovers.title", "按封面浏览季节赛"),
            T("seasonalSeriesCovers.summary", "查看各系列的封面、日期和本地积分，打开历史系列时从夏季开始。"),
            T("seasonalSeriesCovers.open", "打开季节赛"), WhatsNewAction.OpenSeasonal),
        new("officialTrackCatalog", T("officialTrackCatalog.title", "官方赛道库独立更新"),
            T("officialTrackCatalog.summary", "新赛道可独立下载，重启后便可使用，包括本次加入的雪见环道赛。"),
            T("officialTrackCatalog.open", "打开官方赛道库"), WhatsNewAction.OpenOfficialTrackCatalog)
    ];

    private static WhatsNewHighlight[] Highlights161(SeasonalFinishHudSettings settings) =>
    [
        new("seasonalFinish", T("seasonalFinish.title", "赛后确认"),
            settings.Enabled
                ? T("seasonalFinish.enabledSummary", "锦标赛结束后，按 F8 标记完成。")
                : T("seasonalFinish.disabledSummary", "锦标赛结束后，可在弹窗中确认完成。"),
            settings.Enabled
                ? AppLocalization.Text("settings.hud.seasonalPreview", "预览弹窗")
                : T("seasonalFinish.configure", "配置赛后确认"),
            settings.Enabled ? WhatsNewAction.PreviewSeasonalFinish : WhatsNewAction.ConfigureSeasonalFinish,
            settings.Enabled,
            new("seasonal-finish.png", T("seasonalFinish.screenshot", "街头领先的赛后确认弹窗"))),
        new("seasonalProgress", T("seasonalProgress.title", "季节赛完成记录"),
            T("seasonalProgress.summary", "标记已完成活动，查看离奖励还差多少分。"),
            T("seasonalProgress.open", "打开季节赛"), WhatsNewAction.OpenSeasonal,
            Screenshot: new("seasonal-progress.png", T("seasonalProgress.screenshot", "季节赛的奖励进度和完成标记"),
                new Int32Rect(244, 132, 850, 364))),
        new("formula", T("formula.title", "FORMULA 仪表盘与圈速 HUD"),
            T("formula.summary", "切换赛车风格仪表盘，独立开启带滚动分段的圈速 HUD。"),
            T("formula.configure", "设置 HUD"), WhatsNewAction.ConfigureFormulaHud,
            Screenshot: new("formula-lap.png", T("formula.lapScreenshot", "FORMULA 圈速 HUD，显示圈时、Delta 和分段")),
            SecondaryScreenshot: new("formula-dashboard.png", T("formula.dashboardScreenshot", "FORMULA 仪表盘，显示速度、挡位和换挡提示")))
    ];

    private static WhatsNewHighlight[] MapHighlights() =>
    [
        Highlight("map", "日本地图与驾驶足迹", "浏览官方和个人赛道，记录公路与越野足迹。",
            "openMap", "打开地图", WhatsNewAction.OpenMap, "map.png"),
        Highlight("drivingSummary", "驾驶总结", "按天、周、月或年回看驾驶距离、常用车辆与轨迹分布。",
            "openSummary", "查看总结", WhatsNewAction.OpenDrivingSummary, "driving-summary.png")
    ];

    private static WhatsNewHighlight[] CityLifeHighlights() =>
    [
        Highlight("unmatchedRoutes", "记录未匹配赛道", "保留尚未录入的蓝图等路线的成绩，赛后再整理。",
            "openAnalysis", "打开圈速分析", WhatsNewAction.OpenLapAnalysis, "unmatched-routes.png"),
        Highlight("liveDelta", "连续实时 Delta", "圈中随时查看与参考成绩的差距，并选择对比范围。",
            "openCurrentRace", "打开当前比赛", WhatsNewAction.OpenCurrentRace, "live-delta.png"),
        Highlight("hudProfiles", "HUD 布局方案", "保存多套 HUD 位置、大小和显示设置，随时切换。",
            "configureHud", "设置 HUD", WhatsNewAction.OpenHudSettings, "hud-profiles.png")
    ];

    private static WhatsNewHighlight[] GridLinkHighlights() =>
    [
        Highlight("directRooms", "地产赛事直连房间", "在房主电脑上运行赛事服务，用邀请代码与密码邀请车手。",
            "openEstateRace", "打开地产赛事", WhatsNewAction.OpenEstateRace, "direct-rooms.png"),
        Highlight("lapSessions", "按比赛场次复盘圈速", "查看一整场的圈速、波动和逐圈节奏。",
            "openAnalysis", "打开圈速分析", WhatsNewAction.OpenLapAnalysis, "lap-sessions.png"),
        Highlight("telemetryForwarding", "遥测转发", "将实时遥测转发给其他软件或设备。",
            "openTelemetry", "打开遥测设置", WhatsNewAction.OpenTelemetrySettings, "telemetry-forwarding.png")
    ];

    private static WhatsNewHighlight[] RadioCheckHighlights() =>
    [
        Highlight("raceEngineer", "语音比赛工程师", "用语音听取旗语、处罚、个人最佳与进站提示。",
            "openEstateRace", "打开地产赛事", WhatsNewAction.OpenEstateRace, "race-engineer.png"),
        Highlight("cornerAnalysis", "手动弯道分析", "在走线上框选区间，对比两圈的制动、速度与油门。",
            "openAnalysis", "打开圈速分析", WhatsNewAction.OpenLapAnalysis, "corner-analysis.png"),
        Highlight("quickSettings", "侧栏快捷设置", "把常用设置固定在侧栏，随手调整。",
            "openGeneral", "打开常规设置", WhatsNewAction.OpenGeneralSettings, "quick-settings.png")
    ];

    private static WhatsNewHighlight[] AppearanceHighlights() =>
    [
        Highlight("accentColors", "六种界面强调色", "从六种配色中选择喜欢的界面高亮和选中颜色。",
            "openGeneral", "打开常规设置", WhatsNewAction.OpenGeneralSettings, "accent-colors.png"),
        Highlight("serverFavorites", "服务器收藏与连接测试", "保存常用地产赛事服务器，加入前检查连通性和兼容性。",
            "openEstateRace", "打开地产赛事", WhatsNewAction.OpenEstateRace, "server-favorites.png")
    ];

    private static WhatsNewHighlight Highlight(string id, string title, string summary,
        string actionKey, string actionLabel, WhatsNewAction action, string screenshot)
    {
        var localizedTitle = T($"{id}.title", title);
        return new(id, localizedTitle, T($"{id}.summary", summary), T($"action.{actionKey}", actionLabel), action,
            Screenshot: new(screenshot, AppLocalization.Format("whatsNew.screenshot", "{0}界面截图", localizedTitle), Compact: true));
    }

    private static string T(string key, string fallback) => AppLocalization.Text($"whatsNew.{key}", fallback);
}
