# 季节赛 WPF 界面预览

独立的 .NET 9 WPF 工具，仅展示季节赛页面。复用主程序控件资源、圆角裁切和文字标识，不启动主程序、不访问用户数据库或遥测、不连接外网。

```powershell
dotnet run --project tools/LazyForza.SeasonalPreview -c Release
```

设计基准：`artifacts/seasonal-design/20261116/race-theme-v7/seasonal-light-keyframe.png`，1584 × 992。窗口以统一比例适配大小。页面由 WPF 控件组成；光带使用 DrawingContext；入场、内容切换使用原生动画。工具链接主程序的[季节赛页面和数据快照](../../src/LazyForza.App/Seasonal)。数据字段与来源见[季节赛数据接口](../../docs/development/SEASONAL_CATALOG.md)。

预览时钟从 2026-11-16 14:30（UTC+8）开始推进，用于重现当前、解锁和失效状态。日期区间显示年份，跨年时标出起止年份。每日挑战按激活后七天计算有效期，长条列表逐项显示完整描述和时间，并高亮最近解锁的一项。每周挑战可通过卡片内的编号按钮点选章节。

顶部四季采用相连的分段切换栏，底色固定为夏季金黄、秋季暖橙、冬季冰蓝、春季嫩绿。每周挑战的章节序号与卡片边框沿用季节配色。切换栏支持方向键及 Home / End。

赛事保留按类型区分的流光、泥地细颗粒和指针柔光。系列和季节切换时更新变化的内容区，同一系列的共享奖励和每月劲敌保持显示。计时器和渲染订阅随控件卸载释放。

各场赛事独立成卡，直接显示要求、按目录顺序排列的分站路线和奖励。EventLab 沿用赛事卡样式，目录提供作者和分享代码时一并展示。特技目标、线上活动和每月劲敌也逐项显示，窄窗中赛事改为单列。

右上角可选择公制或英制，默认公制。速度显示 km/h 或 mph，特技距离显示 m 或 ft，驾驶里程显示 km 或 mi。切换单位时原位更新要求和目标值，换算以官网原始数值为基准，显示到一位小数。预览程序的单位偏好保存在同目录的 `preview-settings.json`。

历史系列和四季可切换。预览默认展示简中活动内容，主程序侧栏使用相同页面，并按系统时间和界面语言显示。

导出原生 WPF 画面：

```powershell
dotnet run --project tools/LazyForza.SeasonalPreview -c Release -- --capture artifacts/seasonal-design/20261116/wpf-preview
```

可附加 `--series 6 --season 0` 指定系列和季节；季节索引依次为夏、秋、冬、春。构建与预览均只涉及本工具项目。页面修改从主程序的 `Seasonal/` 目录继续，已有设计素材位于上文的 `race-theme-v7` 目录。

截图模式附加 `--routes 0` 可在 `routes/` 下额外导出带路线清单的赛事卡和文字布局，索引从 0 开始。

截图模式附加 `--units-menu` 可在 `units/` 下额外导出公英制下拉框。

截图模式附加 `--history` 可在 `history/` 下导出系列封面弹窗。预览构建从 `datasets/seasonal/covers/` 复制本地缓存样本。

`--units metric` 或 `--units imperial` 可临时指定单位，不写入偏好。单位换算、偏好读写与 WPF 刷新时序检查：`dotnet test tests/LazyForza.SeasonalPreview.Tests -c Release`。
