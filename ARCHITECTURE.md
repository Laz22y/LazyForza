# LazyForza 架构

## 数据流

```text
FH6 UDP / Deterministic Simulator / .lfztelemetry Replay
        -> explicit 324-byte little-endian parser + plausibility checks
        -> immutable TelemetryFrame (Raw + Normalized + source label)
        -> TelemetryHub (reference-counted source, bounded subscriber channels)
             -> DashboardModule -> ShiftLearner -> Dashboard HUD state
             -> LapAnalysisModule -> Track matcher/lap state -> Lap HUD state
             -> EstateRaceModule -> estate timing/network -> race HUD state
             -> Recorder -> versioned raw packet file
             -> Live-only raw UDP forwarding -> one configured destination
        -> WPF/Win32 Overlay (render only)
        -> winsqlite3 metadata/derived-data store

EstateRaceModule <-> LazyForza.RaceServer protocol v2
                 <-> ASP.NET native server / Cloudflare Durable Object
                 <-> optional EstatePeer.Host on the host player's PC (HTTPS/WSS)
```

`TelemetryHub` 在存在订阅者或开启遥测转发时运行数据源；HUD/实时分析订阅是 bounded、`DropOldest` 的 latest-wins 通道。模块停用会取消自己的 Task、释放订阅并移除 HUD contribution。所有业务模块关闭后主窗口、模块管理与诊断仍能运行。

遥测转发默认关闭，由 Hub 内部的 `TelemetryForwarder` 消费已解析的 Live 原始包，保持全部 324 字节不变。独立发送任务使用容量 64 的 `DropOldest` 队列，接收热路径只入队，目标错误不反压遥测；Simulator／Replay 不发送。切换目标或关闭会取消旧发送任务并释放 socket；本机监听端口不能作为转发目标，监听重配置也检查同一约束。监听端口 5200–5300 是可忽略的建议，数值范围与实际 socket 绑定检查仍然有效。

## 项目边界

- `LazyForza.Domain`：不可变领域记录；无 UI、网络、数据库引用；
- `LazyForza.Telemetry`：324 字节解析、UDP、Simulator、流统计、录制/回放与订阅 Hub；
- `LazyForza.Analysis`：鲁棒 RPM 桶、逐挡换挡交点、路线重采样、受约束投影、确定性分段和颜色状态；
- `LazyForza.Storage`：`winsqlite3.dll` 薄封装、迁移、设置/学习/路线/圈仓储；
- `LazyForza.Modules.Abstractions`：模块、遥测订阅、HUD contribution 与持久化契约；
- `LazyForza.Modules.Dashboard`：Dashboard 生命周期、状态快照和学习器编排；
- `LazyForza.Modules.LapAnalysis`：路线/圈状态机、存储与 Lap HUD 状态；
- `LazyForza.Modules.EstateRace`：地产环道几何、计时、维修区、赛事网络客户端与赛事 HUD 状态；
- `LazyForza.EstatePeer`：轻量直连邀请与回执、固定 TLS 指纹、候选连接、UDP／QUIC 适配、本机管道和可选房主组件的签名验证、兼容版本选择、安装与回退；复用 `Update` 的来源与版本语义，不引用 ASP.NET 或赛事权威引擎；
- `LazyForza.EstatePeer.Host`：独立可选进程，复用固定版本 RaceServer Core / Protocol 离线包，承载 HTTPS/WSS、权威状态与用户级加密恢复文件；主客户端通过当前用户命名管道管理；
- `LazyForza.Overlay`：WPF 矢量 HUD 和 Win32 窗口样式；不解析 UDP、不计算业务算法；
- `LazyForza.Update`：更新查询、下载和更新包完整性验证；
- `LazyForza.Speech`：可替换的合成／播放契约、有界 PCM、原创无线电音和可取消输出；不依赖 WPF、网络 SDK 或赛事状态；
- `LazyForza.App`：WPF Fluent 风格主壳、编译期可信模块目录、导航、设置与诊断；
  季节赛页面与版本化目录位于 `src/LazyForza.App/Seasonal`，首次进入时通过 `ISeasonalCatalogSource` 异步取得快照。独立预览在编译时链接同一组 WPF 源文件。两端分别提供时钟和单位偏好存储。[数据接口说明](docs/development/SEASONAL_CATALOG.md)。
- `tools/*`：官方赛道目录生成、性能门禁和地产诊断工具，不参与产品运行时依赖。
- `LazyForza.Maps`：原始世界 X/Z 与地图像素的转换、区域多边形与选区、TrackTemplate 轨迹投影、地图包读取、视野与定位状态；仅依赖 Domain，不接收 UDP。
- `LazyForza.Maps.Wpf`：按视野加载分块、共享解码缓存、区域与赛道覆盖层、地图控件和供 MapVerify 使用的地图 Overlay；主程序地图页与独立 MapVerify 工具共用显示组件。区域多边形及选区位于 `Maps`，按世界 X/Z 投影；赛道使用 `TrackTemplate` 投影。区域和赛道独立选择，标准地图和道路简图共用坐标、地图包与渲染接口。道路图层提取、压缩制作与比较位于工具层。

模块之间不使用全局静态服务定位器。`BuiltInModuleCatalog` 只注册可信编译期模块，当前产品不执行未知 DLL。

## 地图组件

主程序由 `MapWorkspace` 装配足迹、总结和赛道页。`LazyForza.Maps` 提供坐标、区域、轨迹和地图包模型；`LazyForza.Maps.Wpf` 提供显示与交互。独立 MapVerify 复用这两层，地图采集与资源制作位于工具层。主程序地图页不提供地图 HUD。

Schema 18 为 `TrackTemplates` 增加 `WorldId`。现有记录与旧格式文件默认为 `fh6-japan`。日本、`fh6-dlc1`、`fh6-dlc2` 共用赛道表及全局唯一的赛道 ID，每个 ID 只能属于一个世界。归属来自本地配置与目录，FH6 遥测不提供该字段。迁移保留历史赛道修订、分段和圈速。升级前的客户端无法直接打开 Schema 18 数据库。

`WorldSettings` 在存储打开时读取，默认仅启用日本。`LazyForzaStore.SetWorldsForNextStartup` 只允许选择已启用的驾驶世界，配置变更在下次启动生效。普通与地产录入、未收录路线恢复和归并、实时匹配及季节赛结算使用驾驶世界。地图图层按底图 ID 投影，足迹按驾驶世界保存，统计与日历按指定世界读取。浏览地图不会修改驾驶世界。目前主程序的底图和区域资源仅提供日本，未开放 DLC 选择或自动判断地图。

主程序的官方赛道库按世界以独立清单和压缩快照发布。应用启动时通过 `OfficialTrackCatalogClient` 检查清单，已启用世界共用一次更新询问，分别校验和缓存快照。重启时在构造圈速模块前导入可用的新修订，将赛道、英文名称和已应用版本写入同一个 SQLite 事务。同 ID 的已录入路线须保持原几何和分段，已安装目录在断网时可用。发布流程见[官方赛事目录](docs/PLAYGROUND_OFFICIAL_TRACK_CATALOG.md)。

### 资源与显示

地图资源从配套仓库的 GitCode/GitHub Release 按需下载，也可离线导入；存放于数据目录的 `Maps`。`MapResourceManager` 在安装和打开时校验资源身份、大小与 SHA-256，完成后替换目标文件。主程序包不包含底图。

`.lfzmap` 格式版本 1 包含 `manifest.json`、坐标元数据 `map.json` 和分层图块。所有层共用原生像素及世界 X/Z 映射，Y 保留为高度。`MapPackage` 读取地图包，`MapTileCache` 按视野加载并共享缓存；宿主负责关闭时解除订阅和释放资源。图层读取不依赖用于制作的源 PNG。

三个标签分别保存底图选择，所选资源不可用时回退到已安装资源。缺少资源或校验失败时进入资源管理界面。地图页设置及维护页可删除单个底图，释放对应缓存并保留驾驶记录。地图视野限制在可显示范围内，轨迹与统计继续保留原始世界坐标。

### 区域与赛道

| 覆盖层 | 数据 | 接口 |
| --- | --- | --- |
| 区域 | `MapRegionCatalog` 的世界 X/Z 多边形及名称，边界为近似分区 | `MapRegionLayer.Project`、`FindAt`、`SetRegionLayer`、`SelectRegion`、`FitRegions` |
| 赛道 | `TrackTemplate` 的原始点序及端点 | `MapRouteLayer.Project`、`SetRouteLayer`、`SelectRoute`、`FitRoutes` |

日本区域来源随 `Assets/JapanRegions.json` 保存；官方赛事由内置目录提供。主程序赛道页默认全图总览，类型、区域、来源与具体赛道可组合筛选；筛选不自动移动视野。鼠标指向路线时高亮整条赛道，停留后显示记录信息和圈速分析入口；指针或键盘焦点留在卡片内时保持显示。区域悬停提示默认关闭，通过地图右下角按钮切换。

### 足迹与总结

`FootprintRecorder` 在用户确认后独立订阅现有 `TelemetryHub`，仅消费 Live 数据，与圈速分析可同时运行；暂停、关闭和卸载负责结束自身记录与订阅。道路和越野均按实际世界位置统计。`FootprintAccumulator` 处理有效驾驶与连续性，`FootprintFile` 保存版本化文件，Schema 17 为 `Footprints` 增加索引和摘要。已有数据库通过追加迁移升级，原始遥测与圈速文件格式不变。

足迹文件保存在数据目录的 `Footprints`。达到存储限制或磁盘空间不足时暂停记录并保留已有数据。现有圈记录备份不包含足迹文件；迁移完整驾驶数据时需保留数据库与足迹目录。

`FootprintReport` 和 `FootprintInsights` 在本机生成分周期统计，空间统计由地图层处理。界面按有效记录提供日、周、月、年及自选范围，支持滚动；年度驾驶日历可打开单日总结。缺少数据的日期灰显，缺失路径不生成对应空间统计。总结不调用大模型。

总结动画按轨迹调整播放时长，可在地图页设置中关闭自动播放。标签选中态、日历、图表、足迹和动画使用应用主题色；赛道类别颜色保持独立。完整使用方法见[地图说明](docs/MAPS.md)。

## Overlay

WPF `AllowsTransparency=True` 提供逐像素 alpha，`WindowStyle=None` 去除标题栏。运行时 HUD 使用 `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT`，并通过 `WM_MOUSEACTIVATE` 和 `WM_NCHITTEST` 保持不激活及点击穿透。HUD 显示、应用布局、收到显示或 DPI 变化通知，以及检测到原生窗口退出置顶层后，都会检查原生置顶状态。缺少 `WS_EX_TOPMOST` 时通过 `SetWindowPos(HWND_TOPMOST)` 恢复，保留窗口位置、大小和焦点。渲染由 `CompositionTarget.Rendering` 驱动并以 `FrameRateLimiter` 限制到最多 60 Hz。

Dashboard 和 Lap 是两个独立 `IHudContribution`。经典皮肤同时显示两者时共享同一弧心；只有 Lap 时 Overlay 改用紧凑独立面板。位置、缩放、不透明度、显示器标识、点击穿透、锁定、减少动态、加速度跟随开关/强度及全部 HUD 等待与淡入淡出时间保存在 `OverlayLayout`。`DashboardHudDynamics` 负责可测试的静止判定、透明度过渡与加速度弹簧状态；`LapHudDynamics` 对持续无匹配证据计时，淡出后按 `CompetitionSessionId` 锁定到比赛结束。菜单、暂停和回转沿用同一会话 ID，不会解除锁定。窗口仍保持透明、置顶、穿透，业务模块不直接操纵窗口。

仪表盘由 `TelemetryHudThemes` 提供经典与 FORMULA 皮肤，`OverlayLayout.DashboardThemeId` 选择单一皮肤，两套部件布局分别持久化。经典与 FORMULA 圈速 HUD 使用独立显示开关、位置、缩放和吸附状态，消费同一份 `LapHudState`；显示切换不修改模块或参考数据。旧布局默认只启用经典圈速 HUD；旧 `LapThemeId=formula` 迁移为只启用 FORMULA，并保留旧位置、大小与吸附状态。未知皮肤 ID 保留并回退经典绘制。FORMULA 使用紧凑画布比例，布局编辑器和运行窗口共用 `OverlayLayoutGeometry.BaseSize`；吸附时新圈速面板位于仪表盘上方，经典面板已吸附时进一步向上排列。`LapHudState` 分别提供当前遥测圈号、本场上一圈、选定参考圈、有效计时状态和按原始路线投影计算的段内进度，历史记录数不作为当前圈号。`FormulaLapPresentation` 只控制有效 Delta 的接入、退场与覆盖动画，不选择参考或计算成绩；它按已有分段用时限制提示时长并保留圈时可见间隔，过密触发不排队，不改变模块的差值可用性。无有效值时不保留 Delta 区域，三个分段槽滚动展示真实段号，指示标沿当前段进度条移动。

地产 HUD 的主题由 `HudSurface.Themes.cs` 中的编译期注册表管理，`EstateRaceHudThemes` 向设置页提供同一份主题目录。各 `EstateRaceHudWidgetPlacement.ThemeId` 保存稳定 ID，当前仅注册 `classic`。新增主题应注册新 ID 和渲染器，复用已有组件状态、可见性、赛事阶段隔离和动画控制；不加载外部主题 DLL，也不复制赛事规则。设置页按目录生成逐组件选择器；仅有经典且无未知主题配置时收起主题列。

主题只改变绘图，位置、缩放和不透明度继续由统一组件变换处理。`EstateRaceDrawingLayers` 区分底板与内容，底板只合成一次不透明度；限速牌等保证文字对比度的语义底色属于内容层。`HudTypography` 提供明确列宽、单行省略和共享基线。原始计时与排名不读取显示动画状态。`HudSurface.TimingPanels.cs` 保留 PIT WINDOW、PIT STOP 和处罚指示器的独立绘图样式，未注册为可选主题；复用方式见 [保留的 HUD 面板样式](docs/HUD_TIMING_PANEL_STYLES.md)。

布局仍作为原有 `overlay.layout` JSON 保存，不修改数据库结构。缺少 `ThemeId` 的旧布局默认使用经典主题；已撤下的 `broadcast` ID（不区分大小写）归一化为 `classic`，其他位置、缩放、不透明度和显示设置保持不变。其他未知 ID 以经典绘制并保留至再次保存。不要将已撤下的 ID 分配给新设计。早于主题功能的旧版可以读取布局，但再次保存时可能丢弃它不认识的主题字段。

HUD 命名方案由 `Storage/OverlayLayoutProfileStore` 管理，集合及当前方案 ID 保存在 `overlay.profiles`（格式版本 1）。每次修改和切换均通过 SQLite 事务同步写入集合与原有 `overlay.layout`，不增加数据库 Schema。启动以原有当前布局同步选中方案，保留旧版客户端改动和旧备份；损坏集合在重建写入前保留到 `overlay.profiles.recovery`。配置备份沿用 AppSettings 路径。App 在切换前完成延迟保存并刷新 HUD 设置控件，复用 `OverlayCoordinator.SetLayoutAsync` 应用显示配置，不改动模块生命周期、遥测订阅或业务状态。

## 协议与状态

解析器只解释官方命名偏移 0..322；偏移 323 保留为 `UndefinedTailByte`，没有业务含义。所有字段显式小端读取，同时使用 `IsRaceOn`、RPM、速度、Class/PI、驱动形式与 Fuel 范围检查该假设。`TimestampMS` 处理重复、乱序、回绕和间隔估计；断流只进入 Stale/Disconnected，不推断暂停、倒带或完赛。

每个 `TelemetryFrame` 同时保留原始包、原始字段和已确认的换算值。`TireTemp` 不附温标；`GripUi = clamp(1 - abs(TireCombinedSlip), 0, 1)` 明确属于 UI 推导。

## 换挡

车辆名称由 `VehicleNameCatalog` 的不可变快照按编号即时解析；用户重命名单独保存在车辆配置中，名称库更新不改写学习记录。`Update/VehicleNameCatalogClient` 只从固定 GitHub Gist 查询提交元数据，用户确认后下载所展示的指定修订；App 负责启动提示、按修订忽略及设置页检查。Storage 校验名称映射并原子替换当前数据目录的 `Cache/vehicle-names.json`，之后切换内存快照、刷新页面。缓存缺失、损坏或比内置数据旧时使用内置快照；检查、下载或校验失败保留现有数据。该流程独立于程序版本更新，不修改数据库 Schema。

名称库写入再次比较当前有效修订和提交时间，迟到的下载或旧备份不能覆盖较新缓存。同一进程内的下载、导入与目录迁移串行写入；同修订或同时间保留现有缓存，不按 SHA 排序。选择配置或车辆备份时附带独立的 `vehicle-names.json` 清单文件，沿用便携备份格式 1；旧备份可不含此项，旧读取器仍可校验并读取数据库数据。恢复前验证名称格式、大小和哈希，名称文件写入失败时不执行数据库导入，数据库事务失败时还原名称文件；突然中断最多留下新版公共名称库，数据库仍由 SQLite 事务保护。设置中切换数据目录时同样携带名称库，目标目录已有较新数据时保留目标版本。

预览和正式打包都先在工作目录下载并校验固定 GitHub 修订，再通过 `VehicleNameCatalogPath` 构建属性嵌入，保留原资源名称；不修改已提交源码快照或用户缓存。网络失败时校验并使用仓库兜底快照，输出警告及快照日期。`BUILDINFO.txt` 记录实际内置修订、提交 UTC 时间、数量、压缩文件 SHA-256 和刷新结果；可用 `scripts/Test-VehicleNamePackaging.ps1` 离线验证打包数据流。

有效样本按 RPM 桶收集 Power/Torque/Boost，使用中位数和中位绝对偏差；各挡以 `RPM / Speed` 拟合可观测传动比例。每对相邻挡位独立计算：

```text
n_after = n * K_next / K_current
T(n) * K_current <= T(n_after) * K_next
cueRpm = targetRpm - rpmRiseRate * totalLatency
```

无交点时才使用限制器前安全 fallback。车辆指纹至少含 CarOrdinal、Class、PI、Drivetrain、Cylinders、MaxRPM，并预留曲线/挡位摘要；可观察配置改变会使模型 Stale。

## 路线与圈

设置 `lap.recordUnmatchedTracks` 默认关闭，缺少或无效的旧设置也按关闭处理。开关只控制未匹配普通赛事的实时采集，不影响官方／个人赛道计圈、手动路线学习及历史记录管理。关闭时与遥测帧处理串行，丢弃当前未完成片段和对应检查点；此前已完成圈及启动时恢复的既有数据保留。圈中开启从后续采样开始，不补录关闭期间的数据。

开启后，普通赛事未匹配目录时，`UnmatchedLapCapture` 保留约 10 Hz 的分析采样，每 5 秒由持久化队列合并写入恢复检查点。少于 40 个样本、实际采样跨度不足 10 秒或连续轨迹不足 100 米的片段不生成圈记录，恢复时使用同一条件。完整圈生成 `IsRecordOnly` 路线及固定分段，首圈也保存为可分析记录，后续圈投影到同一参考路线。未收录路线不进入普通赛事自动识别候选；完整路线形成后由 `RecordedRouteAssociation` 比较同来源、布局、方向、起终点、长度及双向几何覆盖，符合保守阈值时复用已有未收录路线。启动时也归并相符的历史完整路线；中途加入、缺包、倒带与退出留下的可用片段保持未完成状态。未知定点路线需计时完成信号；暂停或退出本身不证明到达终点。

删除最后一条圈记录会清理对应空的未收录路线，有待恢复检查点的路线暂时保留；分析选择器不展示空的未收录路线。手动归入已有普通赛道前进行几何比较，未完成片段只比较实际覆盖的路段，严重不匹配须明确选择强制归入。匹配归入重新投影距离并计算目标分段，保留圈 ID、会话、总用时、原始位置、驾驶输入及注释；强制不匹配只移动归属，保留原距离轴和路线修订，记录保持无效，不能成为参考圈或最快圈。存储层核对来源、路线修订和完整圈 ID 集合后事务提交，失败时保留原数据。路线管理仅在比赛结束后执行，管理期间暂停圈速模块自身帧处理，不阻塞 TelemetryHub 或其他订阅者。

Schema 16 增加 `TrackTemplates.IsRecordOnly` 和 `PendingLapCaptures`。最终路线、圈速与检查点清理由同一事务提交；启动恢复未完成检查点，已经提交的圈按 ID 去重。收录及名称修改不改变路线修订。圈记录备份包含分析路线和检查点；带路线的 `.lfzlap` 使用 payload schema 2，读取器仍接受 schema 1，导入的嵌入路线默认为未收录。原始遥测容器及单圈遥测格式不变。

环形模板显式闭合，定点模板保留独立起终点；5 m 重采样后保存三维点、累计 `s` 和切向。投影只在上一段附近搜索，同时使用高度，避免交叉/立交桥跳段。路线状态从 Unknown → Candidate → Confirmed；置信度下降会退回。分段算法版本为 `sector-v1.1.0-start-line`、SchemaVersion 2，目标数为 `clamp(round(length/350m), 4, 16)`，优先已有有效圈的稳定制动入口，特征不足时按距离均分。

有效圈要求整圈至少 95% 投影可信且每个分段覆盖完整。起终点回绕帧先结束上一圈，再进入新圈，防止 `CurrentLap=0` 污染最后一段时间。

累计分段 Delta 与分段颜色使用不同基准：颜色可按单个分段比较本场/全数据集最优；Delta 选择同赛道、方向及兼容修订中的真实有效完整圈，可按赛道、性能等级、PI 或车型取最快，默认同性能等级。参考圈在每圈开始时固定，圈中修改范围于下一圈生效；累计分段 Delta 使用该圈从 S1 到已通过分段的时间。当前圈边界时间在首次进入下一分段时锁定，因此显示的是从圈起点到分段终点的累计差，不是单段差，也不是拼接的理论圈。旧圈没有修订标识时沿用赛道、方向和分段版本兼容规则。

连续实时 Delta 默认关闭，由 `LapDeltaAnalysis` 构建参考圈的距离／时间曲线，模块按当前路线进度二分插值得到时间差。只在参考圈变化时按需加载完整采样并缓存曲线；无覆盖、缺包间隔和异常进度不外推。倒带或当前圈遥测不连续时暂停提供实时差值，下一圈重新建立比较。参考采样读取失败不终止记录。原分段及整圈 Delta 的短时显示保留，连续模式另占一行。选项保存于 `lap.delta.continuous`、`lap.delta.comparison`，独立于 HUD 布局方案；离线分析的参考圈选择保持独立。

历史圈从 SQLite 恢复后按路线、方向和 `SectorSchemaVersion` 限定比较范围。模块常驻内存的历史圈只保存 `LapSummary`（元数据和分段），不加载高密度 `LapSamples`。圈速分析默认将元数据按会话、赛道修订、方向、分段版本与玩家分组；性能等级筛选匹配整个场次，整场统计不截取其中部分圈。记录总用时包含所有有限正数圈时，有效圈中位数和标准差只统计有效圈。单圈页签按需创建，UI 勾选 0–4 圈后点击“查看对比”批量加载采样；模块只缓存最近使用的 8 个完整圈。速度曲线使用保留峰谷的包络降采样和冻结几何，悬停命中继续使用按进度二分；走线图缓存绘制和屏幕空间命中网格。每条赛道默认以 500 圈为保留目标，可设置为 1–10,000 圈。自动清理保护收藏、固定参考，以及同车型、性能等级、PI、驱动、气缸数和兼容可观测转速／齿比／动力特征下的最快有效代表圈；路线修订、方向、分段与玩家各自隔离。保护圈所在场次和最近场次整体保留，再补充最近场次，因此保护与完整场次可使数量超过目标。缺少会话 ID 的旧记录按独立条目保留。

## 存储

手动弯道分析使用 `ManualCornerAnalyzer`，入口位于圈速对比、赛后复盘和回放工作台。手动区间按本地路线修订、方向及分段版本保存在 AppSettings；新圈在记录时携带 `LapTrackRevision`，身份包含模板几何、修订时间、方向、计时类型及游戏版本信息。几何按毫米、切向按 1e-6 精度规范化，避免 SQLite 数值往返改变身份。该标识属于 LazyForza，不是 FH6 官方赛事版本。旧圈缺少标识或完整车辆条件时不参与弯道比较，不补猜历史版本。

分析只选择另一条真实有效 `LapRecord`；要求相同路线修订、方向、分段版本，以及兼容的车型、Class/PI、驱动、气缸、最大转速和已有配置签名。尚未观察到的调校、天气等条件不被视为已确认相同。两条圈的区间边界必须被采样覆盖，每侧至少 8 点，相邻不超过 25 m / 0.75 s，距离与时间必须严格递增；拒绝异常、乱序与缺口，不外推。按共同距离轴线性插值耗时和速度，原始输入上以 25% 制动、70% 油门阈值及至少 0.15 s / 3 m 的持续证据定位操作；恢复油门需位于最低速度之后且制动不超过 10%。未捕获阈值跨越时显示缺失而非断言没有操作。最多生成三条中文差异说明，只描述观测关系，不估算潜在提速收益。

当前 `LazyForzaStore.CurrentSchemaVersion` 为 16。基础表包含 AppSettings、ModuleSettings、Sessions、VehicleProfiles、EngineCurveBins、GearModels、ShiftTargets、TrackTemplates、TrackPoints、SectorDefinitions、Laps、LapSegments 与 LapSamples；后续迁移加入动态遥测、地产赛道定义/检查点/维修区/计时类型、地产策略样本和圈速玩家代号。圈速显式保存官方 CarClass/PI；升级前缺失的 CarClass 会先从旧车辆指纹恢复 PI，再按 D 100–400、C 401–500、B 501–600、A 601–700、S1 701–800、S2 801–900、R 901–998、X 999 的规范区间补齐。

Schema 13 以事务追加可空的 `Laps.TrackRevision` 和 `VehicleSnapshot`，新圈同时保存本地路线修订与完整车辆指纹。原有简化指纹继续保留；旧行的新字段保持空，不能从当前配置反填历史条件。便携备份同时保存新增列，并能为旧备份补空列；数据库快照仍按现有迁移备份流程处理。`.lfzlap` 与单圈 `.lfztelemetry` 的圈对象新增可选 `TrackRevision`，容器版本不变，新读取器接受旧文件中的缺失字段，旧读取器忽略新增字段；旧应用会拒绝更高版本的数据库，降级应使用升级前备份。赛事网络协议不变。

Schema 14 追加可空的 `Laps.SessionInfo` 和赛道／会话索引。新记录区分普通比赛、地产独立计时、练习、排位和正赛。地产记录使用已有服务端阶段与车手身份生成稳定的本地分析 ID，同阶段重连或暂停恢复继续归入原场次；旧服务端缺少阶段 ID 时仅保持本次连接内的归属。普通地图使用客户端已有的比赛会话识别，不代表 FH6 官方赛事 ID。旧记录仅依赖原有 SessionId，不能补猜阶段，也不能恢复曾被清理的圈。备份、圈速交换文件和单圈回放保留可选 SessionInfo；旧文件缺失时按空读取，网络协议不变。

圈速列表使用两次批量查询读取圈元数据与所有分段，不再逐圈查询；只有图表确认显示的圈才批量读取 `LapSamples`。兼容用的 `LoadLaps` 也改为固定次数的批量查询。写入使用事务，开启外键与 WAL；高频原始包不写 SQLite，而是顺序写入版本化 `.lfztelemetry`。

Schema 15 在 `Laps.Annotation` 中保存可选的 `LapAnnotation`（名称、备注、收藏、固定参考），不修改计时和样本。元数据更新与同条件参考替换在单个事务内完成；自动清理和圈保存共用写入锁，避免清理时遗漏刚保存的收藏。保留目标存于 AppSettings 的 `lapLibrary.capacityPerTrack`，修改本身不删除数据，从下一次保存起执行。列表虚拟化展示，空间统计在后台通过 SQL 聚合与 SQLite 页数读取，不加载所有样本。圈数据大小是有效载荷估算；数据库占用含其他表、索引与可复用空闲页。

迁移必须按版本顺序追加并能直接升级旧用户库。备份、导入导出和兼容读取属于结构变更的同一影响面；详细修改检查见 [`AGENTS.md`](AGENTS.md)。

## 地产赛事跨仓库边界

维修计时几何由 Analysis 的 `EstatePitTimingTracker` 管理：通道计时门与换胎区在同一终点平面上的有限交线共同构成合法过线范围；一次维修通行的过线消费状态独立于每圈重置和维修停留计时。`EstateCircuitModule` 只在接受过线后消费它，网络层继续使用既有可靠圈事件。换胎停留、处罚执行和策略预测不控制是否生成圈事件。

服务端 `RaceProgressTimeline` 只处理有效归一化进度、遥测顺序和共同距离的通过时刻，不读取进站或换胎标记。合法维修通路上的有效进度与主路线使用同一时间线；暂停期间不采样，恢复后保留上一位置作为跨线顺序依据。圈完成事件提供距离下界，接收时刻不进入通过时刻历史；权威计圈仍只接受可靠事件。时间线有界、仅存于内存，赛事切换或进程重建后重新建立，恢复身份、成绩、处罚和去重记录仍由原有持久化负责。

语音工程师只消费现有 `EstateRaceHudState` 权威快照及进站预测，不重新计算成绩或处罚。`RaceEngineerObserver` 提取重要变化，`RaceEngineer` 负责有界队列（16 条）、阶段隔离、最近 4096 个事件去重、优先级、过期和分类冷却，仅依赖 `ISpeechOutput`。消息到期也会取消已开始的合成／播放。静音、关闭、退出和赛事切换取消当前输出并清空队列；语音故障仅停用输出。开关、静音与音量沿用 AppSettings 保存，无数据库迁移或网络协议变化。

`LazyForza.Speech` 的 `RadioSpeechOutput` 通过 `ISpeechSynthesisProvider` 获得 PCM，由 `ISpeechAudioPlayer` 按接通音、语音、断开音顺序播放。合成默认超时 10 秒，内存缓存上限为 32 条／4 MiB，最多允许两次合成重叠以容纳取消中的请求；迟到结果不能播放。App 的 `LocalRaceSpeech` 装配 Windows SAPI 内存合成（独立 STA、24 kHz 单声道）与播放器独占并复用的 waveOut 句柄；取消只停止本次音频，退出时关闭设备。原创起止音由 `RadioCues` 合成。用户可在同一配置浮窗中选择 ElevenLabs、Azure Speech、腾讯云、阿里云 NLS、千问 AI 平台或 MiniMax：适配器使用官方 HTTPS 地址，共用有界 HTTP 传输、错误分类和可取消请求，输出统一为 16 或 24 kHz 单声道 PCM16。阿里云 NLS 与千问模型服务分别配置凭据和音色。凭据由 App 分别通过当前用户 DPAPI 加密持久保存，服务切换重建输出；可选 Windows 故障回退带请求冷却且不缓存回退声音。接口、资源所有权与适配要求见 [语音输出说明](docs/RACE_ENGINEER_SPEECH.md)。

起止音与语音之间分别保留 180／220 ms 可取消停顿。自定义音频在 App 中通过 NAudio／Windows Media Foundation 解码为受限 PCM 副本，作为版本 1 的独立 AppSettings 值原子保存；不存在外部文件路径依赖。每次输出固定 `RadioTransmission` 快照，设置变化只作用于后续播报。手动试听通过 `RaceEngineer.PreviewAsync` 使用同一输出并服从静音，支持离线及自动播报关闭场景；试听不进入赛事去重或冷却，真实赛事消息优先取消试听。

协议 v2 的三端模型由 RaceServer 仓库的 `protocol/race-protocol.schema.json` 统一生成。客户端使用已提交的 `EstateRaceProtocol.g.cs`，独立构建无需服务端仓库或 Node.js；生成文件不手工修改。

客户端上传本机轨迹和可靠圈/维修事件；服务端权威管理圈数、排名、阶段、旗语、处罚、调查和结果。连续遥测可以 latest-wins，圈完成与维修完成事件必须通过事件 ID、确认和去重可靠传递。完整同步文件和验证命令见客户端与 RaceServer 两边的 `AGENTS.md`。

圈完成事件由 `LapEventSendQueue` 保留至服务端接受或拒绝回执，在线产生的事件不受 `DisconnectedLapRecoveryEnabled` 控制，重连重试保留原始事件 ID 和在线属性；离线产生的圈仍受补圈开关及服务端恢复窗口限制。重试间隔至少 2 秒，由遥测处理和心跳驱动，无遥测时也继续等待确认。重复或未知回执不改变后续圈的发送状态。待确认队列上限为 12 条，满时保留已有事件、拒绝新事件并持续提示本阶段存在未上传成绩，同时记录日志。

待发圈按赛道、有效阶段、练习／排位节次隔离，并将快照的可选 `stageId` 固定在原始上传事件中。稳定阶段 ID 使服务端重启后的计时调整不会清空待确认队列；旧服务端未提供该字段时仍以开始／截止时间推断阶段。新阶段、新车手或主动重新连接清理旧队列，同阶段自动重连、暂停恢复及结束后的回执等待保留队列。发送前再次检查事件是否仍待确认。

协议仍为 v2。Schema 新增的 `stageId` 与回执 `validationStatus` 默认为空，旧端忽略新属性，新客户端仍可读取旧回执。新服务端拒绝明确错误的阶段、圈序、分段数量和时间，区分待审核与证据不足；待审核圈沿用原有计圈规则并创建人工调查，不自动判罚。充分遥测才按原始客户端时间窗核对进度，进站或断续样本不会直接判作弊。旧客户端未提供阶段 ID 时无法保证跨阶段消息归属；旧服务端也不提供新增校验保证。具体规则见 RaceServer README。

RaceServer 原生与 Cloudflare 入口可配置登录失败窗口、未认证 WebSocket 名额和每连接消息／字节预算。HTTP 超限返回 429 与 `Retry-After`，WebSocket 返回 `rateLimited` 错误后以 1013 关闭；登录拒绝和错误载荷的可选 `retryAfterSeconds` 由 Schema 生成。旧载荷缺少该字段时仍可读取，文字提示也包含重试秒数；当前客户端不保证自动按新字段退避。限速错误不代表圈事件已被接受，事件仍由原有回执机制处理。代理信任、共享出口配置及部署限制见 RaceServer README。
