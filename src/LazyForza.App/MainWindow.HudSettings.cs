using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Threading;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;

namespace LazyForza.App;

internal sealed partial class MainWindow
{
    private bool hudLayoutExpanded = true;
    private bool hudDynamicsExpanded;
    private bool seasonalFinishHudExpanded;
    private sealed record HudThemeChoice(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    private UIElement BuildHudSettings()
    {
        var reveal = hudSettingsToReveal;
        hudSettingsToReveal = null;
        if (reveal == WhatsNewAction.ConfigureFormulaHud) hudAppearanceExpanded = true;
        if (reveal is WhatsNewAction.ConfigureSeasonalFinish or WhatsNewAction.ConfigureRaceSummary or WhatsNewAction.ConfigureEnrollment)
            seasonalFinishHudExpanded = true;
        var current = overlay.CurrentLayout;
        var currentDashboardWidgets = DashboardWidgetLayoutSettings.Normalize(
            current.DashboardWidgets, current.DashboardThemeId);
        var currentEstateRaceWidgets = EstateRaceHudLayoutSettings.Normalize(
            current.EstateRaceWidgets);
        var estateRaceWidgetKinds = Enum.GetValues<EstateRaceHudWidgetKind>();
        var controls = new StackPanel();
        controls.Children.Add(BuildHudProfiles());
        var hudDisplay = new StackPanel();
        var hudLayout = new StackPanel();
        var hudAppearance = new StackPanel();
        var hudComponents = new StackPanel();
        var hudOpacity = new StackPanel();
        var hudTiming = new StackPanel();

        var overlayHeader = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        overlayHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        overlayHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var headerText = new StackPanel();
        headerText.Children.Add(Label("Overlay 设置", 17, FontWeights.SemiBold));
        var interactionNote = Label(
            "运行时点击穿透；拖动位置请使用布局编辑器。",
            10,
            FontWeights.Normal,
            "MutedBrush");
        interactionNote.Margin = new Thickness(0, 3, 0, 0);
        headerText.Children.Add(interactionNote);
        overlayHeader.Children.Add(headerText);

        var headerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        var editLayout = new Button
        {
            Content = "设置 Overlay 布局",
            Padding = new Thickness(13, 7, 13, 7),
            ToolTip = "以 Forza Horizon 6 当前窗口为背景，拖动并缩放 Overlay"
        };
        editLayout.Click += async (_, _) =>
            await ConfigureOverlayLayoutAsync(editLayout);
        headerActions.Children.Add(editLayout);
        var resetDefaults = new Button
        {
            Content = AppLocalization.Text("hud.profiles.reset", "重置当前方案"),
            Margin = new Thickness(12, 0, 0, 0),
            Padding = new Thickness(12, 7, 12, 7),
            ToolTip = AppLocalization.Text("hud.profiles.resetTip", "恢复当前方案的默认布局与显示设置")
        };
        resetDefaults.Click += async (_, _) =>
        {
            if (AppDialog.Show(
                    AppLocalization.Text("hud.profiles.resetPrompt", "将当前方案的布局与显示设置恢复默认值？"),
                    AppLocalization.Text("hud.profiles.reset", "重置当前方案"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            var defaultLayout = LazyForzaDefaults.CreateOverlayLayout();
            await FlushSettingsAsync();
            await SaveHudLayoutAsync(defaultLayout);
            RenderSelectedPage();
        };
        headerActions.Children.Add(resetDefaults);
        Grid.SetColumn(headerActions, 1);
        overlayHeader.Children.Add(headerActions);
        controls.Children.Add(overlayHeader);

        var primarySettings = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        primarySettings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        primarySettings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        primarySettings.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var appearance = new StackPanel();
        var dashboardTheme = AddDrivingTheme(appearance,
            AppLocalization.Text("settings.hud.dashboardSkin", "仪表盘皮肤"), current.DashboardThemeId, "hud-dashboard-theme");
        primarySettings.Children.Add(appearance);
        var lapDisplay = new StackPanel();
        lapDisplay.Children.Add(Label("圈速 HUD", 11, FontWeights.SemiBold));
        var classicLapVisible = new CheckBox { Content = AppLocalization.Literal("经典圈速 HUD"),
            IsChecked = OverlayLayoutGeometry.IsEnabled(current, OverlayHudKind.Lap), Margin = new Thickness(0, 10, 0, 8) };
        var formulaLapVisible = new CheckBox { Content = AppLocalization.Literal("FORMULA 圈速 HUD"),
            IsChecked = OverlayLayoutGeometry.IsEnabled(current, OverlayHudKind.FormulaLap), Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(classicLapVisible, "hud-classic-lap-visible");
        AutomationProperties.SetAutomationId(formulaLapVisible, "hud-formula-lap-visible");
        classicLapVisible.ToolTip = AppLocalization.Literal("显示原有分段环与差值提示。");
        formulaLapVisible.ToolTip = AppLocalization.Literal("显示圈时、Delta 与滚动分段。");
        lapDisplay.Children.Add(classicLapVisible); lapDisplay.Children.Add(formulaLapVisible);
        Grid.SetColumn(lapDisplay, 2); primarySettings.Children.Add(lapDisplay);
        hudDisplay.Children.Add(primarySettings);
        var sizeItems = new UniformGrid { Columns = 2 };
        var dashboardScale = AddValueSlider(
            sizeItems, "仪表盘大小", "", current.Scale,
            OverlayScaleSettings.Minimum,
            OverlayScaleSettings.Maximum,
            OverlayScaleSettings.Step,
            value => value.ToString("P0"));
        dashboardScale.SmallChange = OverlayScaleSettings.Step;
        dashboardScale.LargeChange = 0.05;
        var lapScale = AddValueSlider(
            sizeItems, "经典圈速 HUD 大小", "",
            current.LapHudScale ?? current.Scale,
            OverlayScaleSettings.Minimum,
            OverlayScaleSettings.Maximum,
            OverlayScaleSettings.Step,
            value => value.ToString("P0"));
        lapScale.SmallChange = OverlayScaleSettings.Step;
        lapScale.LargeChange = 0.05;
        var formulaLapScale = AddValueSlider(sizeItems, "FORMULA 圈速 HUD 大小", "", current.FormulaLapHudScale ?? current.Scale,
            OverlayScaleSettings.Minimum, OverlayScaleSettings.Maximum, OverlayScaleSettings.Step, value => value.ToString("P0"));
        formulaLapScale.SmallChange = OverlayScaleSettings.Step; formulaLapScale.LargeChange = .05;
        var driftScale = AddValueSlider(
            sizeItems,
            "漂移 HUD 大小 · 实验性",
            "",
            current.DriftHudScale ?? current.Scale,
            OverlayScaleSettings.Minimum,
            OverlayScaleSettings.Maximum,
            OverlayScaleSettings.Step,
            value => value.ToString("P0"));
        driftScale.SmallChange = OverlayScaleSettings.Step;
        driftScale.LargeChange = 0.05;
        var opacityControls = new StackPanel();
        var opacity = AddValueSlider(
            opacityControls, "整体不透明度", "同时调整所有 HUD 的文字与底板；会与部件不透明度叠加。", current.Opacity,
            0.25, 1, 0.05, value => value.ToString("P0"));
        var estateBackdropOpacity = AddValueSlider(
            opacityControls, "地产赛事底板不透明度", "只调整赛事面板底色，文字、旗语和状态标识保持清晰。",
            current.EstateRaceBackdropOpacity, 0, 1, 0.05, value => value.ToString("P0"));
        syncHudOpacityPreferences = () =>
        {
            opacity.Value = overlay.TimingLayout.Opacity;
            estateBackdropOpacity.Value = overlay.TimingLayout.EstateRaceBackdropOpacity;
        };
        var monitor = Label(
            AppLocalization.Format("settings.overlay.monitor", "当前显示器：{0}", current.MonitorId),
            10,
            FontWeights.Normal,
            "MutedBrush");
        monitor.Margin = new Thickness(0, 0, 0, 4);
        hudLayout.Children.Add(sizeItems);
        hudLayout.Children.Add(monitor);
        void RefreshLapControls()
        {
            lapScale.IsEnabled = classicLapVisible.IsChecked == true;
            formulaLapScale.IsEnabled = formulaLapVisible.IsChecked == true;
        }
        classicLapVisible.Checked += (_, _) => RefreshLapControls();
        classicLapVisible.Unchecked += (_, _) => RefreshLapControls();
        formulaLapVisible.Checked += (_, _) => RefreshLapControls();
        formulaLapVisible.Unchecked += (_, _) => RefreshLapControls();
        RefreshLapControls();

        var interaction = new StackPanel();
        var toggleRow = new WrapPanel { Margin = new Thickness(-4, -2, 0, 8) };
        var reduceMotion = new ToggleButton
        {
            Content = current.ReduceMotion ? "减少动态：开" : "减少动态：关",
            IsChecked = current.ReduceMotion
        };
        var dashboardMotion = new ToggleButton
        {
            Content = current.DashboardMotionEnabled ? "加速度跟随：开" : "加速度跟随：关",
            IsChecked = current.DashboardMotionEnabled,
            ToolTip = "让仪表盘随车辆加速度轻微移动"
        };
        toggleRow.Children.Add(WithQuickSettingPin(reduceMotion, SidebarQuickSettings.Motion));
        toggleRow.Children.Add(dashboardMotion);
        interaction.Children.Add(toggleRow);
        var motionIntensity = AddValueSlider(
            interaction, "动态强度", "控制加速度跟随的位移幅度",
            current.DashboardMotionIntensity, 0, 1, 0.05, value => value.ToString("P0"));

        void RefreshInteractionControls()
        {
            reduceMotion.Content = AppLocalization.Literal(
                reduceMotion.IsChecked == true ? "减少动态：开" : "减少动态：关");
            dashboardMotion.Content = AppLocalization.Literal(
                dashboardMotion.IsChecked == true ? "加速度跟随：开" : "加速度跟随：关");
            motionIntensity.IsEnabled = dashboardMotion.IsChecked == true && reduceMotion.IsChecked != true;
        }

        reduceMotion.Click += (_, _) => RefreshInteractionControls();
        dashboardMotion.Click += (_, _) =>
        {
            RefreshInteractionControls();
        };
        RefreshInteractionControls();
        syncHudMotionPreference = () =>
        {
            reduceMotion.IsChecked = overlay.TimingLayout.ReduceMotion;
            RefreshInteractionControls();
        };
        interaction.Children.Add(opacityControls);
        var interactionGroup = SettingGroup(
            "透明度与动态",
            "调节整体可见度、赛事底板与动态效果。",
            interaction);
        hudAppearance.Children.Add(interactionGroup);

        var dashboardComponentItems = new[]
        {
            (DashboardWidgetKind.RpmArc, "转速灯带"),
            (DashboardWidgetKind.SpeedGear, "速度 / 挡位"),
            (DashboardWidgetKind.EngineOutput, "转速 / 动力"),
            (DashboardWidgetKind.Tires, "轮胎状态"),
            (DashboardWidgetKind.Pedals, "油门 / 制动"),
            (DashboardWidgetKind.Steering, "方向指示"),
            (DashboardWidgetKind.ClassBadge, "等级 / PI")
        };
        var componentToggles = new Dictionary<DashboardWidgetKind, ToggleButton>();
        var componentPanel = new WrapPanel { Margin = new Thickness(-4, -2, 0, 0) };
        foreach (var (kind, name) in dashboardComponentItems)
        {
            var toggle = new ToggleButton
            {
                IsChecked = currentDashboardWidgets.Get(kind).IsVisible,
                Margin = new Thickness(4, 2, 4, 6),
                Padding = new Thickness(10, 6, 10, 6),
                MinWidth = 106
            };
            AutomationProperties.SetAutomationId(toggle, "hud-widget-" + kind);
            void RefreshComponentToggle() => toggle.Content = AppLocalization.Format(
                "settings.hud.componentToggle",
                "{0}：{1}",
                AppLocalization.Literal(name),
                AppLocalization.Literal(toggle.IsChecked == true ? "开" : "关"));
            toggle.Click += (_, _) => RefreshComponentToggle();
            RefreshComponentToggle();
            componentToggles[kind] = toggle;
            componentPanel.Children.Add(toggle);
        }
        hudComponents.Children.Add(SettingGroup(
            "主仪表盘部件",
            "各部件可独立开关；位置请在 Overlay 布局编辑器中拖动，并可一键恢复当前默认布局。",
            componentPanel));

        var shiftIndicators = new ToggleButton
        {
            IsChecked = current.ShowShiftIndicators, HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 7, 12, 7)
        };
        void RefreshShiftIndicators() => shiftIndicators.Content = AppLocalization.Literal(
            shiftIndicators.IsChecked == true ? "HUD 换挡提示：显示" : "HUD 换挡提示：隐藏");
        shiftIndicators.Checked += (_, _) => RefreshShiftIndicators();
        shiftIndicators.Unchecked += (_, _) => RefreshShiftIndicators();
        RefreshShiftIndicators();
        syncHudShiftPreference = () =>
        {
            shiftIndicators.IsChecked = overlay.TimingLayout.ShowShiftIndicators;
            RefreshShiftIndicators();
        };
        hudComponents.Children.Add(SettingGroup("HUD 换挡提示", "显示仪表盘与漂移 HUD 的换挡提示符号。",
            WithQuickSettingPin(shiftIndicators, SidebarQuickSettings.ShiftIndicators)));

        var estateRaceComponentItems = new[]
        {
            (EstateRaceHudWidgetKind.Leaderboard, "比赛排行榜"),
            (EstateRaceHudWidgetKind.TrackMap, "赛道一览"),
            (EstateRaceHudWidgetKind.GripStatus, "抓地提示"),
            (EstateRaceHudWidgetKind.Banner, "赛事横幅"),
            (EstateRaceHudWidgetKind.StartLights, "五盏红灯"),
            (EstateRaceHudWidgetKind.PitStopInfo, "维修站信息"),
            (EstateRaceHudWidgetKind.PitLimiter, "维修区限速"),
            (EstateRaceHudWidgetKind.PenaltyStatus, "罚时指示器"),
            (EstateRaceHudWidgetKind.PracticeProgram, "练习项目提示"),
            (EstateRaceHudWidgetKind.PitWindowSuggestion, "进站窗口建议"),
            (EstateRaceHudWidgetKind.FullRaceStrategy, "整场进站策略")
        };
        var estateRaceToggles = new Dictionary<EstateRaceHudWidgetKind, ToggleButton>();
        var estateRaceOpacitySliders = new Dictionary<EstateRaceHudWidgetKind, Slider>();
        var estateRaceThemes = new Dictionary<EstateRaceHudWidgetKind, ComboBox>();
        var showThemeChoices = EstateRaceHudThemes.Definitions.Count > 1 || estateRaceWidgetKinds.Any(kind =>
            !string.Equals(currentEstateRaceWidgets.Get(kind).ThemeId, EstateRaceHudThemeIds.Classic, StringComparison.OrdinalIgnoreCase));
        var themeControls = new StackPanel();
        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 12),
            Visibility = showThemeChoices ? Visibility.Visible : Visibility.Collapsed };
        foreach (var theme in EstateRaceHudThemes.Definitions)
        {
            var preset = new Button
            {
                Content = AppLocalization.Format("settings.hud.allTheme", "全部使用{0}", AppLocalization.Literal(theme.Name)),
                FontSize = 12, Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 8, 0)
            };
            preset.Click += (_, _) =>
            {
                foreach (var selector in estateRaceThemes.Values) selector.SelectedValue = theme.Id;
            };
            presets.Children.Add(preset);
        }
        themeControls.Children.Add(presets);
        Grid ComponentRow()
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.7, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = showThemeChoices ? new GridLength(1.25, GridUnitType.Star) : new GridLength(0) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            return row;
        }
        var tableHeader = ComponentRow();
        var titles = new[] { "组件", "主题", "显示", "不透明度" };
        for (var column = 0; column < titles.Length; column++)
        {
            var label = Label(titles[column], 11, FontWeights.Normal, "MutedBrush");
            label.Margin = new Thickness(4, 0, 0, 4);
            if (column == 1 && !showThemeChoices) label.Visibility = Visibility.Collapsed;
            Grid.SetColumn(label, column);
            tableHeader.Children.Add(label);
        }
        themeControls.Children.Add(tableHeader);
        foreach (var (kind, name) in estateRaceComponentItems)
        {
            var placement = currentEstateRaceWidgets.Get(kind);
            var row = ComponentRow();
            var nameLabel = Label(name, 12, FontWeights.Normal);
            nameLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            nameLabel.ToolTip = AppLocalization.Literal(name);
            nameLabel.VerticalAlignment = VerticalAlignment.Center;
            nameLabel.Margin = new Thickness(4, 0, 8, 0);
            row.Children.Add(nameLabel);
            var choices = EstateRaceHudThemes.Definitions.Select(theme => new HudThemeChoice(
                theme.Id, AppLocalization.Literal(theme.Name))).ToList();
            if (!choices.Any(choice => string.Equals(choice.Id, placement.ThemeId, StringComparison.OrdinalIgnoreCase)))
                choices.Add(new HudThemeChoice(placement.ThemeId,
                    AppLocalization.Format("settings.hud.unavailableTheme", "{0}（暂用经典）", placement.ThemeId)));
            var selector = new ComboBox
            {
                ItemsSource = choices, DisplayMemberPath = nameof(HudThemeChoice.Name),
                SelectedValuePath = nameof(HudThemeChoice.Id),
                SelectedValue = choices.First(choice => string.Equals(choice.Id, placement.ThemeId, StringComparison.OrdinalIgnoreCase)).Id,
                FontSize = 12, MinWidth = 0, MinHeight = 34, Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Visibility = showThemeChoices ? Visibility.Visible : Visibility.Collapsed,
                ToolTip = AppLocalization.Literal("只改变样式，保留组件的位置、缩放和透明度。")
            };
            AutomationProperties.SetName(selector, AppLocalization.Literal(name) + " · " + AppLocalization.Literal("主题"));
            estateRaceThemes[kind] = selector;
            Grid.SetColumn(selector, 1);
            row.Children.Add(selector);
            var toggle = new ToggleButton
            {
                IsChecked = placement.IsVisible, Margin = new Thickness(0, 0, 12, 0),
                FontSize = 12, Padding = new Thickness(6), VerticalAlignment = VerticalAlignment.Center
            };
            void RefreshToggle() => toggle.Content = AppLocalization.Literal(toggle.IsChecked == true ? "开" : "关");
            toggle.Click += (_, _) => RefreshToggle();
            RefreshToggle();
            AutomationProperties.SetName(toggle, AppLocalization.Literal(name));
            estateRaceToggles[kind] = toggle;
            Grid.SetColumn(toggle, 2);
            row.Children.Add(toggle);
            var opacityCell = new Grid();
            opacityCell.ColumnDefinitions.Add(new ColumnDefinition());
            opacityCell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(45) });
            var value = Label(placement.Opacity.ToString("P0"), 11, FontWeights.Normal, "MutedBrush");
            value.VerticalAlignment = VerticalAlignment.Center;
            value.TextAlignment = TextAlignment.Right;
            var slider = new Slider
            {
                Minimum = 0.15, Maximum = 1, Value = placement.Opacity,
                TickFrequency = 0.05, SmallChange = 0.05, IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
            };
            slider.ValueChanged += (_, _) => value.Text = slider.Value.ToString("P0");
            AutomationProperties.SetName(slider, AppLocalization.Literal(name) + " · " + AppLocalization.Literal("不透明度"));
            estateRaceOpacitySliders[kind] = slider;
            opacityCell.Children.Add(slider);
            Grid.SetColumn(value, 1);
            opacityCell.Children.Add(value);
            Grid.SetColumn(opacityCell, 3);
            row.Children.Add(opacityCell);
            themeControls.Children.Add(row);
        }
        var themeNote = Label("每个组件可独立选择主题。", 12, FontWeights.Normal, "MutedBrush");
        themeNote.Visibility = showThemeChoices ? Visibility.Visible : Visibility.Collapsed;
        themeNote.Margin = new Thickness(0, 0, 0, 14);
        themeControls.Children.Insert(0, themeNote);
        hudOpacity.Children.Add(themeControls);

        var timingItems = new UniformGrid { Columns = 2 };
        var dashboardIdleWait = AddTimeSlider(timingItems, "仪表盘静止等待", current.DashboardIdleWaitSeconds, 0, 15, 0.5);
        var dashboardFade = AddTimeSlider(timingItems, "仪表盘淡入 / 淡出", current.DashboardVisibilityFadeSeconds, 0.1, 3, 0.1);
        var completedLapHold = AddTimeSlider(timingItems, "完成圈分段保留", current.LapCompletedHoldSeconds, 0, 10, 0.5);
        var noMatchConfirmation = AddTimeSlider(timingItems, "无匹配赛道确认", current.LapNoMatchConfirmationSeconds, 1, 30, 0.5);
        var noMatchFade = AddTimeSlider(timingItems, "无匹配圈速 HUD 淡出", current.LapNoMatchFadeSeconds, 0.1, 3, 0.1);
        var liveHudStale = AddTimeSlider(timingItems, "Live HUD 断流隐藏", current.LiveHudStaleSeconds, 0.1, 3, 0.1);
        hudTiming.Children.Add(SettingGroup(
            "HUD 时间",
            "调整 HUD 的等待、保留和淡入淡出时间。",
            timingItems));

        var displaySection = SettingsSectionExpander(
            AppLocalization.Text("settings.hud.display", "显示内容"),
            AppLocalization.Text("settings.hud.displayDetail", "选择仪表盘皮肤，分别开关两种圈速 HUD。"),
            hudDisplay,
            hudAppearanceExpanded,
            expanded => hudAppearanceExpanded = expanded);
        if (reveal == WhatsNewAction.ConfigureFormulaHud)
            RevealHudSettingsOnLoad(displaySection, dashboardTheme);
        controls.Children.Add(displaySection);
        controls.Children.Add(SettingsSectionExpander(
            AppLocalization.Text("settings.hud.layoutSize", "布局与大小"),
            AppLocalization.Text("settings.hud.layoutSizeDetail", "各 HUD 独立缩放；位置在布局编辑器中调整。"),
            hudLayout, hudLayoutExpanded, expanded => hudLayoutExpanded = expanded));
        controls.Children.Add(SettingsSectionExpander(
            AppLocalization.Text("settings.hud.appearance", "外观与动态"),
            AppLocalization.Text("settings.hud.dynamicsDetail", "透明度、加速度跟随与动态效果。"),
            hudAppearance, hudDynamicsExpanded, expanded => hudDynamicsExpanded = expanded));
        controls.Children.Add(SettingsSectionExpander(
            AppLocalization.Text("settings.hud.components", "部件显示"),
            AppLocalization.Text(
                "settings.hud.componentsDetail",
                "管理仪表盘的显示内容。"),
            hudComponents,
            hudComponentsExpanded,
            expanded => hudComponentsExpanded = expanded));
        controls.Children.Add(SettingsSectionExpander(
            showThemeChoices ? AppLocalization.Text("settings.hud.themes", "赛事主题与组件")
                : AppLocalization.Text("settings.hud.raceWidgets", "赛事组件"),
            showThemeChoices ? AppLocalization.Text("settings.hud.themesDetail", "逐项选择主题、显示开关和不透明度。")
                : AppLocalization.Text("settings.hud.raceWidgetsDetail", "逐项调整显示开关和不透明度。"),
            hudOpacity,
            hudOpacityExpanded,
            expanded => hudOpacityExpanded = expanded));
        controls.Children.Add(SettingsSectionExpander(
            AppLocalization.Text("settings.hud.timing", "显示时序"),
            AppLocalization.Text(
                "settings.hud.timingDetail",
                "调整 HUD 的等待、保留和淡入淡出时间。"),
            hudTiming,
            hudTimingExpanded,
            expanded => hudTimingExpanded = expanded));

        var seasonal = SeasonalFinishHudSettings.Normalize(current.SeasonalFinishHud);
        var seasonalItems = new StackPanel();
        var seasonalEnabled = new CheckBox
        {
            Content = AppLocalization.Text("settings.hud.seasonalEnabled", "显示季节赛确认"),
            IsChecked = seasonal.Enabled, Margin = new(0, 0, 0, 10)
        };
        seasonalItems.Children.Add(seasonalEnabled);
        var raceSummaryEnabled = new CheckBox
        {
            Content = AppLocalization.Text("settings.hud.raceSummaryEnabled", "显示赛后摘要"),
            IsChecked = seasonal.ShowRaceSummary, Margin = new(0, 0, 0, 10)
        };
        seasonalItems.Children.Add(raceSummaryEnabled);
        var enrollmentEnabled = new CheckBox
        {
            Content = AppLocalization.Text("settings.hud.trackEnrollment", "显示赛道录入提示"),
            IsChecked = seasonal.ShowTrackEnrollment, Margin = new(0, 0, 0, 10)
        };
        AutomationProperties.SetAutomationId(enrollmentEnabled, "hud-track-enrollment");
        seasonalItems.Children.Add(enrollmentEnabled);
        var seasonalScale = AddValueSlider(seasonalItems,
            AppLocalization.Text("settings.hud.seasonalSize", "弹窗大小"), "", seasonal.Scale,
            OverlayScaleSettings.Minimum, OverlayScaleSettings.Maximum, .05, value => value.ToString("P0"));
        var seasonalOpacity = AddValueSlider(seasonalItems,
            AppLocalization.Text("settings.hud.seasonalOpacity", "弹窗不透明度"), "", seasonal.Opacity,
            .25, 1, .05, value => value.ToString("P0"));
        var seasonalSeconds = AddTimeSlider(seasonalItems,
            AppLocalization.Text("settings.hud.seasonalSeconds", "季节赛确认时长"), seasonal.Seconds,
            SeasonalFinishHudSettings.MinimumSeconds, SeasonalFinishHudSettings.MaximumSeconds, 1);
        var seasonalPreview = new Button
        {
            Content = AppLocalization.Text("settings.hud.playlistConfirmationPreview", "预览季节赛确认"),
            HorizontalAlignment = HorizontalAlignment.Left, Padding = new(10, 4, 10, 4)
        };
        seasonalPreview.Click += async (_, _) => await PreviewSeasonalFinishAsync();
        var summaryPreview = new Button
        {
            Content = AppLocalization.Text("settings.hud.raceSummaryPreview", "预览赛后摘要"),
            Padding = new(10, 4, 10, 4), Margin = new(8, 0, 0, 0)
        };
        summaryPreview.Click += async (_, _) =>
        {
            await FlushSettingsAsync();
            PreviewNotification(WhatsNewAction.PreviewRaceSummary);
        };
        var enrollmentPreview = new Button
        {
            Content = AppLocalization.Text("settings.hud.trackEnrollmentPreview", "预览录入提示"),
            Padding = new(10, 4, 10, 4)
        };
        enrollmentPreview.Click += async (_, _) =>
        {
            await FlushSettingsAsync();
            PreviewNotification(WhatsNewAction.PreviewEnrollment);
        };
        foreach (var preview in new[] { seasonalPreview, summaryPreview, enrollmentPreview })
            preview.Margin = new Thickness(0, 0, 8, 6);
        seasonalItems.Children.Add(new WrapPanel { Children = { seasonalPreview, summaryPreview, enrollmentPreview } });
        var seasonalSection = SettingsSectionExpander(
            AppLocalization.Text("settings.hud.seasonalTitle", "通知"),
            AppLocalization.Text("settings.hud.seasonalDetail", "各类通知共用 HUD 位置。录入提示仅用于手动录入赛道，赛后摘要沿用「当前比赛」的 Delta 对比范围。"),
            seasonalItems, seasonalFinishHudExpanded, expanded => seasonalFinishHudExpanded = expanded);
        var notificationFocus = reveal switch
        {
            WhatsNewAction.ConfigureSeasonalFinish => seasonalEnabled,
            WhatsNewAction.ConfigureRaceSummary => raceSummaryEnabled,
            WhatsNewAction.ConfigureEnrollment => enrollmentEnabled,
            _ => null
        };
        if (notificationFocus is not null) RevealHudSettingsOnLoad(seasonalSection, notificationFocus);
        controls.Children.Add(seasonalSection);

        var applyStatus = AutoApplyStatus();
        controls.Children.Insert(0, applyStatus);
        var syncingControls = false;
        var lastDashboardScale = dashboardScale.Value;
        var lastLapScale = lapScale.Value;
        var lastFormulaScale = formulaLapScale.Value;
        var lastDriftScale = driftScale.Value;
        var automatic = AutoApplySettings(controls, async () =>
        {
            var dashboardWidgets = DashboardWidgetLayoutSettings.Normalize(
                overlay.CurrentLayout.DashboardWidgets, overlay.CurrentLayout.DashboardThemeId);
            foreach (var (kind, toggle) in componentToggles)
            {
                var placement = dashboardWidgets.Get(kind);
                dashboardWidgets = dashboardWidgets.Set(
                    kind,
                    placement with { IsVisible = toggle.IsChecked == true });
            }
            var estateRaceWidgets = EstateRaceHudLayoutSettings.Normalize(
                overlay.CurrentLayout.EstateRaceWidgets);
            foreach (var (kind, toggle) in estateRaceToggles)
            {
                var placement = estateRaceWidgets.Get(kind);
                estateRaceWidgets = estateRaceWidgets.Set(
                    kind,
                    placement with
                    {
                        IsVisible = toggle.IsChecked == true,
                        Opacity = estateRaceOpacitySliders[kind].Value,
                        ThemeId = estateRaceThemes[kind].SelectedValue as string ?? placement.ThemeId
                    });
            }
            var next = overlay.CurrentLayout with
            {
                Opacity = opacity.Value,
                EstateRaceBackdropOpacity = estateBackdropOpacity.Value,
                ClickThrough = true,
                IsLocked = true,
                ReduceMotion = reduceMotion.IsChecked == true,
                ShowShiftIndicators = shiftIndicators.IsChecked == true,
                DashboardMotionEnabled = dashboardMotion.IsChecked == true,
                DashboardMotionIntensity = motionIntensity.Value,
                DashboardIdleWaitSeconds = dashboardIdleWait.Value,
                DashboardVisibilityFadeSeconds = dashboardFade.Value,
                LapCompletedHoldSeconds = completedLapHold.Value,
                LapNoMatchConfirmationSeconds = noMatchConfirmation.Value,
                LapNoMatchFadeSeconds = noMatchFade.Value,
                LiveHudStaleSeconds = liveHudStale.Value,
                DashboardWidgets = dashboardWidgets,
                EstateRaceWidgets = estateRaceWidgets
            };
            next = next with
            {
                SeasonalFinishHud = SeasonalFinishHudSettings.Normalize(next.SeasonalFinishHud) with
                {
                    Enabled = seasonalEnabled.IsChecked == true, ShowRaceSummary = raceSummaryEnabled.IsChecked == true,
                    ShowTrackEnrollment = enrollmentEnabled.IsChecked == true, Scale = seasonalScale.Value,
                    Opacity = seasonalOpacity.Value, Seconds = seasonalSeconds.Value
                }
            };
            next = next with { ShowClassicLapHud = classicLapVisible.IsChecked == true, ShowFormulaLapHud = formulaLapVisible.IsChecked == true };
            if (next.ShowFormulaLapHud == true && (next.FormulaLapHudLeft is null || next.FormulaLapHudTop is null))
                next = PositionNewFormulaLap(next);
            var themeChanged = dashboardTheme.SelectedValue is string chosen && !string.Equals(chosen, next.DashboardThemeId, StringComparison.OrdinalIgnoreCase);
            if (themeChanged && dashboardTheme.SelectedValue is string dashboardId)
                next = OverlayLayoutGeometry.ChangeTheme(next, OverlayHudKind.Dashboard, dashboardId);
            if (Math.Abs(dashboardScale.Value - lastDashboardScale) > 1e-9)
                next = OverlayLayoutGeometry.ScaleAroundCenter(next, OverlayHudKind.Dashboard, dashboardScale.Value);
            if (Math.Abs(lapScale.Value - lastLapScale) > 1e-9)
                next = OverlayLayoutGeometry.ScaleAroundCenter(next, OverlayHudKind.Lap, lapScale.Value);
            if (Math.Abs(formulaLapScale.Value - lastFormulaScale) > 1e-9)
                next = OverlayLayoutGeometry.ScaleAroundCenter(next, OverlayHudKind.FormulaLap, formulaLapScale.Value);
            if (Math.Abs(driftScale.Value - lastDriftScale) > 1e-9)
                next = OverlayLayoutGeometry.ScaleAroundCenter(next, OverlayHudKind.Drift, driftScale.Value);
            await SaveHudLayoutAsync(next);
            syncingControls = true;
            try
            {
                var applied = overlay.CurrentLayout;
                dashboardScale.Value = lastDashboardScale = applied.Scale;
                lapScale.Value = lastLapScale = applied.LapHudScale ?? applied.Scale;
                formulaLapScale.Value = lastFormulaScale = applied.FormulaLapHudScale ?? applied.Scale;
                driftScale.Value = lastDriftScale = applied.DriftHudScale ?? applied.Scale;
            }
            finally { syncingControls = false; }
            applyStatus.Visibility = Visibility.Collapsed;
            RefreshSidebar();
            if (themeChanged) _ = Dispatcher.BeginInvoke(new Action(() => RenderSelectedPage(true)), DispatcherPriority.Background);
        }, applyStatus);
        controls.AddHandler(Slider.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, _) => { if (!syncingControls) automatic.Request(); }));
        classicLapVisible.Checked += (_, _) => automatic.Request(); classicLapVisible.Unchecked += (_, _) => automatic.Request();
        formulaLapVisible.Checked += (_, _) => automatic.Request(); formulaLapVisible.Unchecked += (_, _) => automatic.Request();
        seasonalEnabled.Checked += (_, _) => automatic.Request(); seasonalEnabled.Unchecked += (_, _) => automatic.Request();
        raceSummaryEnabled.Checked += (_, _) => automatic.Request(); raceSummaryEnabled.Unchecked += (_, _) => automatic.Request();
        enrollmentEnabled.Checked += (_, _) => automatic.Request(); enrollmentEnabled.Unchecked += (_, _) => automatic.Request();
        foreach (var toggle in componentToggles.Values.Concat(estateRaceToggles.Values).Append(reduceMotion).Append(dashboardMotion).Append(shiftIndicators))
        {
            toggle.Checked += (_, _) => automatic.Request();
            toggle.Unchecked += (_, _) => automatic.Request();
        }
        foreach (var theme in estateRaceThemes.Values) theme.SelectionChanged += (_, _) => automatic.Request();
        dashboardTheme.SelectionChanged += (_, _) => automatic.Request();
        return controls;

        ComboBox AddDrivingTheme(Panel parent, string title, string selectedId, string automationId)
        {
            var items = TelemetryHudThemes.Definitions.Select(theme => new HudThemeChoice(theme.Id,
                theme.Id == TelemetryHudThemeIds.Classic ? AppLocalization.Text("settings.hud.classicSkin", "经典") : theme.Name)).ToList();
            if (!items.Any(item => string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase)))
                items.Add(new(selectedId, AppLocalization.Format("settings.hud.unavailableTheme", "{0}（使用经典）", selectedId)));
            var label = Label(title, 11, FontWeights.SemiBold);
            label.Margin = new Thickness(0, 0, 0, 5);
            parent.Children.Add(label);
            var combo = new ComboBox
            {
                ItemsSource = items, DisplayMemberPath = nameof(HudThemeChoice.Name), SelectedValuePath = nameof(HudThemeChoice.Id),
                SelectedValue = items.First(item => string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase)).Id,
                MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12)
            };
            AutomationProperties.SetAutomationId(combo, automationId);
            AutomationProperties.SetName(combo, title);
            parent.Children.Add(combo);
            return combo;
        }

        Slider AddValueSlider(
            Panel parent,
            string title,
            string description,
            double value,
            double minimum,
            double maximum,
            double tick,
            Func<double, string> format)
        {
            var container = new StackPanel { Margin = new Thickness(0, 0, 14, 14) };
            var heading = new Grid();
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            heading.Children.Add(Label(title, 12, FontWeights.SemiBold));
            var valueLabel = Label(format(Math.Clamp(value, minimum, maximum)), 12, FontWeights.SemiBold, "AccentBrush");
            valueLabel.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(valueLabel, 1);
            heading.Children.Add(valueLabel);
            container.Children.Add(heading);
            if (!string.IsNullOrWhiteSpace(description))
            {
                var help = Label(description, 10, FontWeights.Normal, "MutedBrush");
                help.Margin = new Thickness(0, 2, 0, 5);
                container.Children.Add(help);
            }
            var slider = new Slider
            {
                Minimum = minimum,
                Maximum = maximum,
                TickFrequency = tick,
                IsSnapToTickEnabled = true,
                Value = Math.Clamp(value, minimum, maximum),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(slider, AppLocalization.Literal(title));
            AutomationProperties.SetHelpText(slider, AppLocalization.Literal(description));
            slider.ValueChanged += (_, _) => valueLabel.Text = format(slider.Value);
            container.Children.Add(title == "整体不透明度" ? WithQuickSettingPin(slider, SidebarQuickSettings.HudOpacity)
                : title == "地产赛事底板不透明度" ? WithQuickSettingPin(slider, SidebarQuickSettings.EstateBackdropOpacity) : slider);
            parent.Children.Add(container);
            return slider;
        }

        Slider AddTimeSlider(
            Panel parent,
            string title,
            double value,
            double minimum,
            double maximum,
            double tick)
        {
            var item = new StackPanel { Margin = new Thickness(6, 3, 14, 12) };
            var slider = AddValueSlider(
                item, title, "", value, minimum, maximum, tick,
                currentValue => AppLocalization.Format("settings.seconds", "{0:0.0} 秒", currentValue));
            parent.Children.Add(item);
            return slider;
        }

        Border SettingGroup(string title, string description, UIElement body)
        {
            var group = new StackPanel();
            group.Children.Add(Label(title, 14, FontWeights.SemiBold));
            var help = Label(description, 10, FontWeights.Normal, "MutedBrush");
            help.Margin = new Thickness(0, 3, 0, 12);
            group.Children.Add(help);
            group.Children.Add(body);
            return new Border
            {
                Background = Brush("PanelBrush"),
                BorderBrush = Brush("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Child = group
            };
        }

    }

    private void RevealHudSettingsOnLoad(FrameworkElement section, Control focus)
    {
        section.Loaded += (_, _) =>
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!section.IsLoaded) return;
                section.BringIntoView();
                focus.Focus();
            }), DispatcherPriority.Loaded);
        };
    }

    private void PreviewNotification(WhatsNewAction action)
    {
        var target = ForzaHorizonWindow.CreatePreviewTarget(this);
        if (action == WhatsNewAction.PreviewRaceSummary)
            _ = overlay.ShowRaceSummary(OverlayCoordinator.RaceSummaryPreview(), target, preview: true);
        else if (action == WhatsNewAction.PreviewEnrollment)
            _ = overlay.ShowEnrollment(EnrollmentNoticeText.Create(new(TrackEnrollmentStep.FirstTrace)), target, preview: true);
    }

    private async Task PreviewSeasonalFinishAsync()
    {
        await FlushSettingsAsync();
        var prompt = OverlayCoordinator.ChampionshipPreview();
        _ = overlay.ShowSeasonalFinish(prompt, ForzaHorizonWindow.CreatePreviewTarget(this), _ => true, preview: true);
    }
}
