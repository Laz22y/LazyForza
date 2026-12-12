(function initializeWebsiteLocalization(globalObject) {
  "use strict";

  const STORAGE_KEY = "lazyforza.website.language";
  const ENGLISH = {
    "1.6.3 发行说明": "1.6.3 release notes",
    "赛后查看最快圈和完赛用时，录入赛道时跟随 HUD 提示。季节赛各项赛事独立成卡，七项每日挑战的完整要求集中展示。": "Review your best lap or finish time after a race and follow HUD tips when recording tracks. Playlist events have separate cards, and all seven daily challenges show their full requirements together.",
    "1.6.3 新增赛后摘要和赛道录入提示，季节赛活动改为独立卡片。继续兼容 RaceServer 0.6.0 与协议 v2。": "Version 1.6.3 adds race summaries, track recording tips and individual Festival Playlist cards. It remains compatible with RaceServer 0.6.0 and protocol v2.",
    "离线可浏览缓存或内置的 S01–S09 目录。每项锦标赛、终极考验和 EventLab 都有独立卡片。每周挑战分章节查看，七项每日挑战集中显示完整要求、时间和完成状态。EventLab 由用户手动标记完成。": "Browse cached playlists or the bundled S01–S09 offline. Championships, The Trial and EventLab each have their own card. Browse weekly chapters and see all seven daily challenges with full requirements, timing and completion status. Mark EventLab events complete manually.",
    "HUD 通知": "HUD notifications",
    "在「设置 → HUD → 通知」开启季节赛确认。完成生效中的锦标赛并回到自由驾驶后，按 F8 记录完成，按 F9 关闭提示。": "Enable Festival Playlist confirmation in Settings → HUD → Notifications. After completing an active championship and returning to free roam, press F8 to record completion or F9 to dismiss.",
    "赛后摘要默认关闭。开启后，完赛回到自由驾驶时可查看环道最快圈、最近最多三个有效圈的成绩或点到点完赛用时。差距沿用「当前比赛」的 Delta 对比范围。连续开赛时，普通摘要只展示末场。季节赛确认卡按参赛顺序列出已识别的两场或三场。开启赛后摘要后，每站还会显示最快圈或完赛用时，缺少计时的分站显示「—」。": "Race summaries are off by default. Enable them to see your best lap and up to three recent valid laps or your sprint finish time when you return to free roam. Gaps use the Current Race Delta setting. After back-to-back races, the regular summary covers the final race. Festival Playlist confirmations list two or three races in the order you drove them. Enable race summaries to see each best lap or finish time. A dash indicates a missing time.",
    "赛道录入提示默认开启。手动录入普通赛道、地产环道、起终点线或维修区时，HUD 会提示下一步、重试原因和保存结果。后台记录未匹配赛道时保持静默。三类通知可独立开关和预览。": "Track recording tips are on by default. See the next step, retry guidance and save results while recording custom tracks, estate circuits, start lines or pit lanes. Background recording stays silent. You can switch and preview each notification type independently.",
    "更新官方赛道库": "Update the official track catalog",
    "从侧栏打开「季节赛」，点击右上角的系列封面。弹窗显示各系列的封面、名称、起止日期和本地记录积分。主题色边框和眼睛图标指示正在查看的系列，满分会用金色显示分数和进度条。切换到历史系列时，默认打开夏季，之后可用四季标签切换。": "Open Festival Playlist from the sidebar and select the series cover in the upper right. The picker shows each series’ cover, name, date range, and locally recorded points. A theme-colored border and an eye icon mark the series you’re viewing. A perfect score turns the score and progress bar gold. Past series open in Summer, and you can change seasons using the tabs.",
    "封面随季节赛数据更新，已缓存的图片可以离线查看。部分系列的封面可能显示为占位图。个人完成记录保存在本机。": "Series covers update with the playlist data. Cached covers are available offline. Some series may show a placeholder image. Your completion records stay on your device.",
    "在「设置 → 维护 → 官方赛道库」查看当前版本，或点击「检查赛道库更新」。正常遥测模式启动时，发现新版本也会提醒。": "Go to Settings → Maintenance → Official track catalog to view the installed revision or select Check for track catalog updates. LazyForza also checks for new revisions at startup in live telemetry mode.",
    "选择「下载更新」后，应用会下载并校验赛道数据。完成后可点击「立即重启」，或点击「稍后重启」在下次启动时生效。「稍后更新」会在下次启动时再次提醒，「忽略本次更新」只跳过该版本。离线时可继续使用当前已安装的赛道库，首次使用时也有内置目录可用。": "Select Download update to download and verify the track data. When it finishes, select Restart now or Restart later to apply the update on your next launch. Choose Later to be reminded on the next launch, or Ignore this revision to skip that revision. The installed catalog is available offline, and a bundled catalog is available on first launch.",
    "LazyForza：Forza Horizon 6 实时 HUD、圈速分析、地图足迹、驾驶总结与赛事工具。": "LazyForza: Forza Horizon 6 live HUDs, lap analysis, map footprints, driving summaries and race tools.",
    "查看日本地图，记录道路与越野足迹，生成驾驶总结，并使用圈速分析、实时 HUD 和地产赛事功能。": "Explore Japan, record road and off-road footprints, generate driving summaries, and use lap analysis, live HUDs and estate races.",
    "查看地平线季节赛与完成进度，使用实时 HUD、圈速分析、地图足迹和遥测回放。个人驾驶数据保存在本机。": "Track the Festival Playlist and use live HUDs, lap analysis, map footprints and telemetry replay. Personal driving records stay on your PC.",
    "季节赛": "Festival Playlist",
    "季节赛与完成记录": "Festival Playlist and completion records",
    "查看季节赛使用说明": "Read the Festival Playlist guide",
    "选择经典或 FORMULA 仪表盘皮肤，独立开启 FORMULA 圈速 HUD。速度、挡位、转速与换挡提示可自由布局。": "Choose the Classic or FORMULA dashboard skin and enable the separate FORMULA lap HUD. Move speed, gear, RPM and shift cues to suit your layout.",
    "在活动卡片上记录完成，或用「批量标记」一次保存多项。使用「选择撤销已完成项」撤销记录。进度栏同时显示完成数量和积分，奖励达标后会高亮。": "Mark activities on their cards or select several with Mark multiple. Choose completed items to undo to remove records. The progress bar shows completed activities and points, and highlights rewards you have earned.",
    "在「设置 → HUD → 显示内容」选择 FORMULA 仪表盘或开启 FORMULA 圈速 HUD。「关于 → 更新公告 → 新功能」可回看更新亮点。": "Choose the FORMULA dashboard or turn on the FORMULA lap HUD in Settings → HUD → Display. Revisit highlights from About → Release announcements → What's New.",
    "地图、足迹与总结": "Maps, footprints and summaries",
    "按需下载日本地图，查看道路与越野足迹，筛选官方及个人赛道；按日、周、月、年生成本地驾驶总结。": "Download Japan maps on demand, view road and off-road footprints, filter official and personal tracks, and generate local summaries by day, week, month or year.",
    "查看地图使用说明": "Read the map guide",
    "地图与足迹": "Maps and footprints",
    "资源与底图": "Resources and base maps",
    "从侧栏打开「地图」，首次进入可下载完整日本地图（约 113.50 MiB）或透明道路图（约 12.91 MiB），也可导入配套资源。安装包与便携包不附带地图资源，三个标签分别记忆底图选择。": "Open Map from the sidebar. On first use, download the full Japan map (about 113.50 MiB) or transparent road map (about 12.91 MiB), or import a supported package. The installer and portable package do not include map resources. Each tab remembers its base map.",
    "驾驶足迹": "Driving footprints",
    "资源指引中的「记录驾驶足迹」默认勾选，确认后开始记录实时道路与越野驾驶。足迹与圈速分析可在比赛中同时记录，切换页面不影响采集。页面顶部可暂停或继续，地图页设置可关闭记录；模拟与回放不写入真实足迹。": "Record driving footprints is selected by default in the resource guide. Confirm to record live road and off-road driving. Footprints and lap analysis can record during the same race, including while you browse other pages. Pause or resume at the top, or turn recording off in Map settings. Simulation and replay do not write live footprints.",
    "日期入口提供今天、最近 7 天、全部时间及起止日期选择，可结合车辆筛选查看轨迹或热力图。记录只包含实际接收并保存的数据。": "Choose Today, Last 7 days, All time or start and end dates. Filter by car to view routes or a heatmap. Records include only data that was received and saved.",
    "分周期总结": "Summaries by period",
    "总结按日、周、月、年或自选日期生成。日总结侧重驾驶时段与单次驾驶，周、月总结展示驾驶节奏与车辆偏好，年度总结增加驾驶日历、连续驾驶、单日最远及每月常用车辆。可向下滚动查看更多内容，速度、爬升和到访区域等统计按已有数据展示。": "Choose daily, weekly, monthly, yearly or custom-period summaries. Daily summaries focus on driving times and individual drives; weekly and monthly views show rhythm and vehicle preferences. Yearly summaries add a driving calendar, streaks, the farthest day and monthly favorite cars. Scroll for details, including speed, ascent and visited regions when data is available.",
    "无数据的日期、月份和年份以灰色标识。年度日历中有记录的日期可打开当天总结，「其他车辆」在所选行附近展开。行驶分布动画按轨迹调整时长，可在地图页设置中关闭自动播放。总结由本机程序计算，无需大模型。": "Dates, months and years without data are dimmed. Select a recorded day in the annual calendar to open its summary; Other cars opens beside its row. Driving animation duration adapts to the routes, and automatic playback can be disabled in Map settings. Summaries are computed locally without an AI model.",
    "赛道与跳转": "Tracks and shortcuts",
    "赛道默认显示全图，可组合筛选类型、区域、来源与具体赛道。鼠标指向路线时高亮整条赛道，停留后显示名称、圈记录数量和最近记录时间；移入信息卡可点击圈速分析入口。分析页和赛道列表也提供地图快捷入口。": "Tracks starts with a full-map overview. Combine filters for type, region, source and specific tracks. Hover to highlight a route; pause to see its name, lap count and latest record time. Move into the card to open lap analysis. Analysis and track lists also provide map shortcuts.",
    "右下角区域按钮控制区域悬停提示，默认关闭；区域边界为近似分区。地图标签、日期选择器、图表与足迹适配六种主题色，赛道类型保留分类色。": "The region button at the lower right controls hover region labels and is off by default. Region boundaries are approximate. Map tabs, date pickers, charts and footprints follow all six accent colors; track types retain their category colors.",
    "地图页设置及「设置 → 维护」可删除底图资源，保留足迹与圈速记录。地图显示在主窗口内，不提供地图 HUD。": "Delete base maps from Map settings or Settings → Maintenance while keeping footprints and lap records. Maps appear in the main window; there is no map HUD.",
    "按需下载的地图资源": "Map resources downloaded on demand",
    "已记录的驾驶足迹": "Saved driving footprints",
    "现有圈记录备份不包含足迹文件。迁移全部驾驶记录时，退出软件后一起保留数据库与 Footprints；地图资源可重新下载。足迹达到存储限制或磁盘空间不足时暂停记录，已有数据保留。": "Existing lap-record backups do not include footprint files. To move all driving records, exit the app and keep the database together with Footprints; map resources can be downloaded again. Recording pauses when the footprint storage limit is reached or disk space is low, keeping saved data.",
    "「设置 → 遥测与录制」允许使用 1–65535 端口；5200–5300 的游戏冲突建议可以关闭，实际端口占用仍会报错。同页开启「遥测转发」，可将 Live 原始 324 字节包发送到一个软件或设备的 IP 与 UDP 端口，模拟与回放不转发。同机目标可填": "Settings → Telemetry and recording accepts ports 1–65535. The game-conflict recommendation for ports 5200–5300 can be dismissed; actual binding failures still report an error. Enable Telemetry forwarding on the same page to send original 324-byte Live packets to one app or device IP and UDP port. Demo and replay are not forwarded. For an app on this PC, use",
    "，目标端口须与 LazyForza 自己的监听端口不同。": "; choose a destination port different from LazyForza's own listening port.",
    "房主组件 0.6.0-r6 提供实验性直连房间，房主通过本机 Web 总控管理赛事，加入者无需安装组件。直连需要可达的 TCP 或 UDP／QUIC 通路。连接失败后可交换回执尝试 UDP 与反向 TCP。UDP／QUIC 要求双方使用支持 QUIC 的 Windows 11，反向 TCP 需要加入者具有可入站地址。组件支持签名校验、离线导入、项目备份与回退。": "Host component 0.6.0-r6 provides experimental direct rooms with local web controls for the host. Joining players need no extra component. A reachable TCP or UDP/QUIC path is required. Exchange a receipt to try UDP and reverse TCP if connection fails. UDP/QUIC needs QUIC-capable Windows 11 on both ends. Reverse TCP needs an inbound path to the joining player. The component supports signature checks, offline import, project backups and rollback.",
    "主动退出释放、阶段归属和换胎区计圈修复需要客户端 1.5.3。原生服务端升级前请备份数据目录；0.5.0 的公开快照无法续赛，应完成并归档赛事后移走旧快照，再启动 0.6.0。新版恢复中的赛事先以红旗暂停，管理员核对后发布全场绿旗续赛。": "Explicit departure, stage ownership and the service-box lap fix require client 1.5.3. Back up native server data before upgrading. A 0.5.0 public snapshot cannot resume a race: finish and archive the event, then move the old snapshot aside before starting 0.6.0. Restored active events pause under a red flag until an administrator checks the state and issues a full green flag.",
    "RaceServer 0.6.0 改进项目与规则管理、逐场记录和主动退出释放，并支持原生服务端重启后恢复赛事。": "RaceServer 0.6.0 improves event and rule management, per-event records and slot release on departure, and restores native races after a restart.",
    "RaceServer 0.6.0 按比赛现场、赛事项目、规则与赛程、赛果与记录、服务器组织总控。一项目对应一场赛事；准备下一场时归档旧赛果并清理实时成绩和离线占位。客户端主动退出后释放席位；暂时掉线保留恢复身份，大厅离线占位五分钟后释放。": "RaceServer 0.6.0 organizes control into the live event, projects, rules and schedule, results and records, and server settings. Each project represents one event. Preparing the next archives earlier results and clears live standings and offline slots. Explicit departure releases a slot; temporary disconnections retain recovery identities, and offline lobby slots expire after five minutes.",
    "语音比赛工程师": "Race engineer",
    "窗口与快速设置": "Window and quick settings",
    "设置上方的「关于」页提供品牌图、版本信息、官网与代码仓库入口。更新公告可浏览全部历史版本，仅在公告栏内分页，每页 5 条；正式版仅显示正式更新。公告可展开阅读，跟随界面语言选择正文，并保留本地缓存供离线翻页。": "About, above Settings, shows the brand graphic, version, website and repository links. Browse release history five entries at a time within the announcements section; stable builds show stable releases only. Expand notes to read them in the interface language, and browse saved pages offline.",
    "圈记录可收藏、命名、备注和固定参考，自定义保存数量；结合速度、输入、走线和弯道分析比较差异。": "Favorite, name and annotate laps, pin references and choose how many to keep. Compare speed, inputs, racing lines and corner data.",
    "按车型、性能等级和可观测调校特征保存换挡学习结果。": "Save learned shift targets by vehicle, performance class and observable tune traits.",
    "遥测与推导分开": "Telemetry and inference",
    "赛事识别、驾驶建议和抓地趋势由 LazyForza 推导，官方 UDP 字段单独保留。": "LazyForza derives event identification, driving advice and grip trends while preserving official UDP fields separately.",
    "开发信息": "Development",
    "GPT-5.6 Sol 参与了此前版本的开发。1.5.3 版本起由 GPT-6 Astra 开发。": "GPT-5.6 Sol contributed to earlier versions. Development from version 1.5.3 is by GPT-6 Astra.",
    "语音工程师支持 Windows 本地语音和六家在线服务，可调整播报密度与类别、查看最近记录，并重复仍有效的上一条播报。": "The race engineer supports Windows speech and six online providers, adjustable callout density and categories, recent history and replay of the last callout while it remains valid.",
    "支持 Windows 本地语音及 ElevenLabs、Azure Speech、腾讯云、阿里云 NLS、千问 AI 平台和 MiniMax。通过「语音服务…」浮窗配置，提示音可独立开关，音量与静音随时调整。": "Use Windows speech or ElevenLabs, Azure Speech, Tencent Cloud, Alibaba NLS, Qianwen AI and MiniMax. Configure providers in the Speech service window, toggle each radio cue independently, and adjust volume or mute at any time.",
    "品牌顶栏显示版本号与更新名，侧栏底部提供遥测状态和自选快速设置。原控件旁的图钉可固定或移除侧栏入口，与常规设置的勾选列表同步。设置页修改后自动保存并应用；数据目录切换在自行重启后生效。": "The branded title bar shows the version and release name. Telemetry status and configurable quick settings sit at the bottom of the sidebar. Pins beside the original controls add or remove sidebar entries and stay in sync with the checklist in General settings. Settings save and apply automatically; data-folder changes take effect when you choose to restart.",
    "「当前比赛」顶部可开启连续实时 Delta，与分段 Delta 同时显示。Delta 对比可选择同赛道、同性能等级、同性能分或同车辆最佳有效圈，默认同性能等级；圈中修改于下圈生效，两项均可固定到侧栏。": "Enable continuous live Delta at the top of Current race to show it alongside sector Delta. Choose the best valid lap on the same track, in the same performance class, at the same performance index or in the same car as the Delta reference. The default is the same performance class. Changes during a lap apply from the next lap, and both controls can be pinned to the sidebar.",
    "「设置 → HUD」可新建、重命名、切换和删除 HUD 布局方案。新建会复制当前配置，后续调整自动保存到当前方案，重启后恢复上次选择，配置备份包含全部方案。在常规设置中添加「HUD 布局方案」快速入口，可从侧栏直接切换。": "Create, rename, switch and delete HUD layout profiles in Settings → HUD. New profiles copy the current configuration, changes save to the active profile, and the last selection is restored on restart. Settings backups include all profiles. Add HUD layout profiles to quick settings in General to switch directly from the sidebar.",
    "选择在线语音服务后，播报与试听文本发送到所选提供商并使用账户额度；": "With an online speech service selected, race messages and previews send text to that provider and use account credits;",
    "LazyForza：基于 Forza Horizon 6 官方 UDP 的实时 HUD、圈速分析、遥测回放与自托管赛事工具。": "LazyForza turns official Forza Horizon 6 UDP telemetry into live HUDs, lap analysis, replay and self-hosted racing tools.",
    "LazyForza · 读懂每一圈": "LazyForza · Understand every lap",
    "实时 HUD、圈速与走线分析、遥测回放和自托管地产赛事。只使用 FH6 官方 UDP。": "Live HUDs, lap and racing-line analysis, telemetry replay and self-hosted estate racing, powered only by official FH6 UDP data.",
    "LazyForza · FH6 遥测、分析与赛事工具": "LazyForza · FH6 telemetry, analysis and racing",
    "跳到主要内容": "Skip to main content",
    "主导航": "Main navigation",
    "LazyForza 首页": "LazyForza home",
    "页面导航": "Page navigation",
    "功能": "Features",
    "文档": "Docs",
    "语言": "Language",
    "选择语言": "Choose language",
    "读懂每一圈。": "Understand every lap.",
    "下载 LazyForza 客户端": "Download the LazyForza client",
    "下载安装版": "Download installer",
    "GitCode · 中国大陆网络优先": "GitCode · Recommended in mainland China",
    "备用下载安装版": "Installer mirror",
    "GitHub · 全球下载源": "GitHub · Global download",
    "下载便携版 ZIP": "Download portable ZIP",
    "开始使用": "Get started",
    "查看客户端源码": "View client source",
    "Windows 10 / 11 x64 · 安装版与便携版均已包含 .NET 运行时": "Windows 10 / 11 x64 · Installer and portable builds include the .NET runtime",
    "LazyForza 数据流概览": "LazyForza data flow overview",
    "不读内存": "No memory access",
    "不注入 DLL": "No DLL injection",
    "本地存储": "Local storage",
    "项目特点": "Project highlights",
    "官方 UDP": "Official UDP",
    "唯一游戏数据入口": "Only game-data input",
    "本地优先": "Local first",
    "设置、圈速和录制留在本机": "Settings, laps and recordings stay local",
    "开源": "Open source",
    "MIT License，源码与发行记录公开": "MIT License with public source and releases",
    "可扩展赛事": "Flexible race hosting",
    "客户端与 RaceServer 分离部署": "Client and RaceServer deploy independently",
    "从实时信息，到可复盘的数据。": "From live feedback to useful review.",
    "日常驾驶、练习、单圈分析和地产赛事使用同一套本地数据链路。": "Daily driving, practice, lap analysis and estate races share one local telemetry pipeline.",
    "自由布局的实时 HUD": "Flexible live HUDs",
    "速度、挡位、转速、踏板、轮胎、动力和换挡提示可独立开关、移动、缩放与调节透明度。": "Toggle, move, scale and adjust opacity for speed, gear, RPM, pedals, tires, power and shift guidance.",
    "圈速与走线对比": "Lap and racing-line comparison",
    "录制与回放": "Recording and replay",
    "可选自动录制保留赛前与赛后片段；回放工作台联动时间轴、驾驶输入和动态遥测。": "Optional automatic recording keeps pre- and post-session context; replay links the timeline, inputs and live telemetry views.",
    "车辆与换挡学习": "Vehicle and shift learning",
    "地产环道赛事": "Estate circuit racing",
    "可暂存和分项修订环道录入；提供维修区轨迹保护、路线收益切弯证据、弱网提醒与赛果归档。": "Pause and revise circuit capture by component, with pit-route safeguards, shortcut evidence, network warnings and archived results.",
    "可控的数据与更新": "Controlled data and updates",
    "数据目录、备份、录制容量和自动更新都由用户控制；更新包同时校验外部哈希与内部清单。": "You control data paths, backups, recording limits and updates; packages are checked against both external hashes and internal manifests.",
    "三步开始。": "Start in three steps.",
    "安装或完整解压": "Install or fully extract",
    "推荐安装版；便携版可解压到任意目录运行。": "Use the installer for the simplest setup, or extract the portable build anywhere.",
    "开启 FH6 Data Out": "Enable FH6 Data Out",
    "地址设为": "Set the address to",
    "，端口设为": ", port",
    "端口设为": "and the port to",
    "进入驾驶": "Start driving",
    "实时 HUD 自动连接；圈速、赛道与车辆数据按功能设置保存。": "The live HUD connects automatically; lap, track and vehicle data follow your storage settings.",
    "需要办赛时，再部署服务端。": "Deploy the server when you need to host races.",
    "RaceServer 是独立项目。它提供 1–12 名车手、OB、练习与多节排位、正赛控制、稳定秒差、处罚调查、维修区和阶段赛果归档。": "RaceServer is a separate project for 1–12 drivers, observers, practice, multi-session qualifying, race control, stable gaps, penalties, investigations, pit lanes and archived results.",
    "部署方式": "Deployment options",
    "协议 v2": "Protocol v2",
    "RaceServer 资源": "RaceServer resources",
    "先阅读": "Start here",
    "部署与连接指引": "Deployment and connection guide",
    "正式版本": "Stable release",
    "下载 RaceServer": "Download RaceServer",
    "源码与问题": "Source and issues",
    "服务端仓库": "Server repository",
    "一份文档，覆盖使用与开发。": "One guide for users and developers.",
    "安装、Data Out、功能说明、数据目录、RaceServer、常见问题、架构、构建与协议字段都集中在文档站。": "Installation, Data Out, features, storage, RaceServer, troubleshooting, architecture, builds and protocol fields are documented in one place.",
    "打开 LazyForza 文档": "Open LazyForza documentation",
    "项目边界": "Project boundaries",
    "只使用官方 Data Out": "Official Data Out only",
    "不读取游戏内存，不修改游戏进程，不注入 DLL。": "No game-memory access, process modification or DLL injection.",
    "发行可核验": "Verifiable releases",
    "正式包提供 SHA-256，源码与发行记录公开可查。": "Stable packages include SHA-256 files, with public source and release history.",
    "非官方社区项目，与 Microsoft、Xbox 或 Playground Games 无隶属关系。": "An unofficial community project not affiliated with Microsoft, Xbox or Playground Games.",
    "页脚链接": "Footer links",
    "客户端仓库": "Client repository",

    "LazyForza 用户与开发者文档：安装、配置、功能、RaceServer、架构、构建和验证边界。": "LazyForza user and developer documentation for installation, configuration, features, RaceServer, architecture, builds and data boundaries.",
    "LazyForza 文档": "LazyForza Documentation",
    "跳到文档正文": "Skip to documentation",
    "返回 LazyForza 官网": "Back to the LazyForza website",
    "文档外部链接": "Documentation links",
    "官网": "Website",
    "客户端仓库 ↗": "Client repository ↗",
    "服务端仓库 ↗": "Server repository ↗",
    "文档目录": "Contents",
    "概览": "Overview",
    "快速开始": "Quick start",
    "客户端功能": "Client features",
    "数据与更新": "Data and updates",
    "常见问题": "Troubleshooting",
    "开发者指南": "Developer guide",
    "协议字段": "Protocol fields",
    "参考资料": "References",
    "当前文档": "Current docs",
    "用户与开发者文档": "User and developer documentation",
    "了解首次连接、驾驶分析、语音配置、赛事服务端部署与开发。": "Learn about first-time setup, driving analysis, speech configuration, race hosting and development.",
    "客户端": "Client",
    "数据入口": "Data input",
    "数据来自 FH6 官方 UDP Data Out。赛道识别和驾驶建议由 LazyForza 根据遥测推导，并标明数据来源。": "Data comes from official FH6 UDP Data Out. LazyForza derives track recognition and driving guidance from telemetry and identifies their data sources.",
    "下载与安装": "Download and install",
    "从": "Download from",
    "或官网的 GitCode 入口下载安装版。需要免安装使用时，选择": "or the GitCode link on the homepage. For a no-install setup, choose the",
    "便携版并完整解压。两种版本都已包含 .NET 运行时。": "portable build and extract it fully. Both packages include the .NET runtime.",
    "不要在 ZIP 内直接运行": "Do not run from inside the ZIP",
    "更新、日志、数据库和录制需要正常的可写目录。": "Updates, logs, the database and recordings require a normal writable directory.",
    "配置 FH6 Data Out": "Configure FH6 Data Out",
    "打开设置": "Open settings",
    "进入 FH6“设置 > HUD 与游戏玩法”。": "Open Settings > HUD and Gameplay in FH6.",
    "HUD 与游戏玩法”。": "HUD and Gameplay in FH6.",
    "开启 Data Out": "Enable Data Out",
    "地址填写": "Set the address to",
    "设置端口": "Set the port",
    "端口填写": "Set the port to",
    "，返回驾驶。": "and return to driving.",
    "第一次使用": "First run",
    "只开启当前需要的 HUD 部件；": "Enable only the HUD components you need.",
    "用布局编辑器调整位置、缩放和透明度；": "Use the layout editor to adjust position, scale and opacity.",
    "正常完成几圈，让程序建立车辆与赛道记录；": "Complete a few normal laps so the app can build vehicle and track records.",
    "确实需要复盘时再开启自动录制。": "Enable automatic recording only when you need replay data.",
    "实时仪表盘": "Live dashboard",
    "速度、挡位、转速、踏板、方向、轮胎、动力和性能等级可独立开关、移动、缩放与调节透明度。窗口支持置顶和鼠标穿透。": "Speed, gear, RPM, pedals, steering, tires, power and performance class can be toggled, moved, scaled and adjusted independently. HUD windows support always-on-top and click-through modes.",
    "圈速与走线": "Lap times and racing lines",
    "按比赛整理圈记录，查看整场用时、圈速波动与逐圈节奏，再深入对比单圈的速度、踏板和走线。地产练习、排位和正赛分别归档，普通地图按本地比赛会话整理。总用时仅包含已记录圈，不含缺失圈和服务端处罚。": "Group laps by session to review recorded time, variation and lap-by-lap pace, then compare individual speed, input and racing-line data. Estate practice, qualifying and races are separate; ordinary maps use locally detected sessions. Recorded time excludes missing laps and server penalties.",
    "圈速分析页顶部的「记录未匹配赛道」默认关闭，开启后才会记录，可固定到侧栏。关闭时丢弃当前未完成片段，保留已保存记录；无需收录即可分析。重复完整路线自动归并，空路线和无意义短片段不再占用记录列表。可直接删除路线记录，或查看匹配结果后归入已有赛道；严重不匹配时允许强制归入，但不计入最快圈。完整圈仍可一键收录到个人赛道库。圈速导出和圈记录备份均包含分析路线。": "Record unmatched tracks at the top of Lap analysis is off by default and can be pinned to the sidebar. Enable it to capture routes outside the track library. Turning it off discards the unfinished fragment and keeps saved records, which can be analyzed without a preset. Repeated complete routes are grouped together, and empty routes and trivial fragments no longer fill the list. Delete route records directly or review the match before assigning them to an existing track. Severe mismatches can be forced but do not count toward best laps. Complete laps can still be saved to the personal track library. Lap exports and backups include the routes used for analysis.",
    "按车型、性能等级和可观测调校特征保存结果。车辆名称库来自 HDR 的 Car Ordinals，启动检查修订，确认后独立更新；离线沿用缓存或内置快照，手动名称保持不变。应用升级保留较新缓存，配置与车辆备份包含名称库，恢复时保留较新版本。设置中更换数据目录会携带名称库。": "Stores results by vehicle, performance class and observable tune traits. Vehicle names come from HDR's Car Ordinals. The app checks for revisions at startup and updates them independently after confirmation. Offline use keeps cached or bundled names, and custom names remain unchanged. App upgrades preserve newer cached names. Settings and vehicle backups include the name catalog, and restores keep the newer version. Changing the data folder in Settings also carries the catalog over.",
    "自动录制默认关闭。可保留赛前 15 秒与赛后 10 秒；回放工作台联动时间轴、驾驶输入、走线和动态遥测。": "Automatic recording is off by default. It can retain 15 seconds before and 10 seconds after a session; replay links the timeline, driving inputs, line and telemetry.",
    "实验性漂移 HUD": "Experimental drift HUD",
    "根据本车 UDP 遥测显示侧滑角、控车趋势和失控风险提示。换挡建议侧重维持漂移，得分以游戏内显示为准。": "Shows slip angle, control trends and spin-risk guidance from local UDP telemetry. Shift guidance focuses on sustaining a drift; use the in-game display for scores.",
    "地产环道与赛事": "Estate circuits and racing",
    "录入支持暂存、地图预览和分项修订；赛事 HUD 提示弱网状态，服务端可选开启断线计圈恢复。": "Capture can be paused, previewed on a map and revised by component. The race HUD reports network issues, and servers can optionally enable disconnected-lap recovery.",
    "模拟换胎": "Simulated tire change",
    "地产赛事的换胎流程使用游戏内设置模拟。依次进入维修区和换胎区，车辆停稳后暂停游戏，打开“设置 → 难度”，将“损坏与轮胎磨损”调为“外观”并保存；随后调回“拟真”，再次保存并返回游戏。LazyForza 只核对车辆位置和停留条件，不读取暂停菜单，也无法确认游戏内设置是否完成。": "Estate races simulate a tire change through the in-game settings. Enter the pit lane and tire-change zone, stop the car, pause, open Settings > Difficulty, set Damage & Tire Wear to Cosmetic and save. Set it back to Simulation, save again and return to the game. LazyForza checks only vehicle position and dwell conditions; it cannot read the pause menu or confirm that the in-game setting was changed.",
    "数据、隐私与更新": "Data, privacy and updates",
    "默认数据目录": "Default data directory",
    "路径": "Path",
    "内容": "Contents",
    "设置、车辆、赛道和圈速索引": "Settings, vehicles, tracks and lap index",
    "自动或手动遥测录制": "Automatic or manual telemetry recordings",
    "运行日志": "Runtime logs",
    "数据迁移备份": "Migration backups",
    "用户主动生成的诊断资料": "User-generated diagnostics",
    "更新下载和临时文件": "Update downloads and temporary files",
    "使用": "Use",
    "指定独立目录：": "to select a separate data directory:",
    "隐私边界": "Privacy boundaries",
    "默认不要求账号，个人数据保存在本机；": "No account is required by default; personal data stays on your PC.",
    "主动连接 RaceServer 后，赛事所需资料和遥测摘要发送到该服务器；": "Connecting to RaceServer sends the required race details and telemetry summaries to that server;",
    "官方字段与 LazyForza 推导的赛道识别、驾驶分析分别说明来源；": "Official fields and LazyForza-derived track recognition and driving analysis identify their respective sources;",
    "录制容量、轮换、备份和更新均由用户控制。": "Recording limits, rotation, backups and updates remain under user control.",
    "更新": "Updates",
    "正式安装版默认启动检查更新，正式便携版默认关闭，两者都可在设置中修改。正式版只提示、不强制安装，下载优先使用 GitCode，失败时回退 GitHub。预览版使用独立初始化状态和 GitCode/GitHub 预发布更新通道，每次启动强制检查并只自动安装更高预览版；正式版不参与预览通道，预览包不会自动转为正式版。可独立选择首选来源，未找到新版或检查失败时继续检查备用来源。检查或更新失败时可重试，也可继续使用当前版本并在设置中切换更新源。安装前均校验发行包 SHA-256 和包内清单，失败时恢复原版本。": "Stable installed builds check for updates by default; stable portable builds do not, and both settings can be changed. Stable updates are offered rather than forced, with GitCode preferred and GitHub as fallback. Preview builds use separate initialization state and GitCode/GitHub prerelease channels, check on every startup, and install only newer previews automatically. Stable releases never enter the preview channel, so preview builds do not automatically become stable. Their preferred source is configured separately; checks try the other source if no newer preview is found or the first check fails. If a check or update fails, users can retry or continue with the current version and change the update source in Settings. Every package verifies SHA-256 and its internal manifest before installation, with rollback on failure.",
    "RaceServer 是独立项目，只进行日常驾驶和圈速分析时无需安装。": "RaceServer is a separate project and is not required for daily driving or lap analysis.",
    "参赛车手": "Drivers",
    "额外 OB 席位": "Additional observer slots",
    "赛事协议": "Race protocol",
    "提供什么": "Features",
    "1–3 节练习与排位、正赛、五盏红灯和方格旗；": "One to three practice and qualifying sessions, races, five red lights and the checkered flag.",
    "车队、维修区、旗语、处罚、碰撞调查、路线收益切弯证据、OB 和可选断线计圈恢复；": "Teams, pit lanes, flags, penalties, collision investigations, shortcut evidence, observers and optional disconnected-lap recovery.",
    "阶段赛果归档，返回大厅后仍可回看并导出 PNG/CSV；": "Archived session results remain available after returning to the lobby and can be exported as PNG or CSV.",
    "超管、管理员和裁判多账号分权；同一角色可创建多个独立账号；": "Separate super-admin, administrator and steward accounts, with multiple users allowed for each role.",
    "适配电脑宽屏和 Pad 触控的浏览器总控。": "Browser Race Control designed for desktop widescreens and touch tablets.",
    "选择部署方式": "Choose a deployment",
    "方式": "Option",
    "适合场景": "Best for",
    "维护要求": "Operations",
    "原生自托管": "Native self-hosting",
    "本地联机、VPS、固定服务器": "LAN races, VPS or dedicated servers",
    "自行维护进程、端口、TLS 和备份": "Manage the process, port, TLS and backups",
    "不想维护 VPS": "No VPS maintenance",
    "Cloudflare 账号与 Workers 部署权限": "Cloudflare account with Workers deployment access",
    "原生服务端": "Native server",
    "下载对应平台 ZIP。支持": "and download the ZIP for your platform. Supported targets:",
    "和": "and",
    "默认监听": "Listens on",
    "全新原生服务器必须先在服务器交互终端运行": "A new native server must first run",
    "，设置房间密码、初始超级管理员密码和现有基础规则；密码不会回显。初始化完成后再启动服务，默认监听": "in an interactive server terminal to set the room password, initial super-admin password and existing base rules; passwords are not echoed. Start the service after initialization. It listens on",
    "。未初始化时正常启动会在监听端口前退出，浏览器和远程 API 不能完成原生首次设置。已有有效凭据的服务器升级后直接继续使用原配置。公网部署应由 Caddy、Nginx 或同类反向代理终止 TLS，让客户端连接": "by default. An uninitialized normal start exits before listening on any port; browsers and remote APIs cannot perform native first setup. Upgraded servers with valid credentials continue using their existing configuration. For public hosting, terminate TLS with Caddy, Nginx or a similar reverse proxy so clients connect over",
    "。": ".",
    "Cloudflare 部署": "Cloudflare deployment",
    "在服务端仓库使用 Deploy to Cloudflare，或运行：": "Use Deploy to Cloudflare from the server repository, or run:",
    "需要 Node.js 20+、npm 和 PowerShell 7。部署后打开 Worker 域名完成首次设置，再上传": "Requires Node.js 20+, npm and PowerShell 7. After deployment, open the Worker domain to finish setup, then upload the",
    "赛道文件。": "track file.",
    "客户端连接": "Client connection",
    "车手需要服务端域名或 IP、房间密码、匹配的地产赛道、显示名和可选车队。客户端可收藏常用服务器，并在进入房间前测试服务端可达性、协议版本和房间信息；收藏不会保存赛事密码。OB 只接收赛事快照，不上传遥测、不参与排名和处罚。": "Drivers need the server domain or IP, room password, matching estate circuit, display name and optional team. The client can save frequently used servers and test reachability, protocol version and room information before joining; favorites never store the race password. Observers receive race snapshots only; they do not upload telemetry or participate in standings or penalties.",
    "兼容性": "Compatibility",
    "RaceServer": "RaceServer",
    "推荐搭配 LazyForza": "is recommended with LazyForza",
    "，并兼容": "and remains compatible with LazyForza",
    "的协议 v2 主要流程。断线计圈恢复需要客户端": "for the main protocol v2 race flow. Disconnected-lap recovery requires client",
    "支持 LazyForza": "supports the main protocol v2 flow in LazyForza",
    "的协议 v2 主要流程。路线收益切弯证据和本次碰撞识别改进需要客户端": ". Shortcut evidence and the latest collision detection require client",
    "；断线计圈恢复需要客户端": "; disconnected-lap recovery requires client",
    "或更高版本，并由服务端总控开启。": "or later and must be enabled from Race Control.",
    "客户端一直显示没有遥测": "The client shows no telemetry",
    "确认 FH6 已开启 Data Out，IP 为": "Confirm that FH6 Data Out is enabled, with IP",
    "，端口为": "and port",
    "。检查端口占用和本机防火墙；游戏与 LazyForza 的端口必须一致。": ". Check port conflicts and the local firewall; FH6 and LazyForza must use the same port.",
    "HUD 没有显示或位置错误": "The HUD is missing or misplaced",
    "确认对应 HUD 已开启。进入布局编辑器检查显示器、位置、缩放和透明度；多显示器或分辨率变化后可先恢复默认布局。": "Confirm that the HUD is enabled. Use the layout editor to check the display, position, scale and opacity. Restore the default layout after major display or resolution changes if needed.",
    "赛道没有自动识别": "The track is not recognized automatically",
    "先完成一段稳定驾驶，避免倒车、重置、暂停和大幅偏离路线。用户自定义路线需要单独录入；无法可靠区分时程序会要求人工确认。": "Drive a stable section without reversing, resetting, pausing or leaving the route. Custom routes must be captured separately; the app asks for confirmation when it cannot distinguish them reliably.",
    "自动录制停止": "Automatic recording stopped",
    "检查录制目录空间和容量上限。默认达到上限后停止，不自动删除；需要轮换时由用户明确开启。": "Check free space and the recording limit. Recording stops at the limit by default and does not delete files unless rotation is explicitly enabled.",
    "无法连接 RaceServer": "Cannot connect to RaceServer",
    "检查地址、房间密码和协议版本。公网环境需要 HTTPS/WSS，反向代理需转发 WebSocket Upgrade。网页可访问但客户端连接失败时，检查代理的 Upgrade 配置和 WebSocket 连接日志。": "Check the address, room password and protocol version. Public hosting needs HTTPS/WSS and WebSocket Upgrade forwarding. If the webpage opens but the client cannot connect, check the proxy's Upgrade configuration and WebSocket logs.",
    "更新失败": "Update failed",
    "保留提示和": "Keep the error message and logs in",
    "。重新下载完整 ZIP 并解压到新目录即可；个人数据默认不在程序目录中。": ". You can download a complete ZIP and extract it to a new folder; personal data is not stored in the program directory by default.",
    "技术栈": "Technology",
    "构建客户端": "Build the client",
    "开发和 QA 使用隔离目录或模拟输入：": "For development and QA, use an isolated data path or simulated input:",
    "客户端项目结构": "Client projects",
    "项目": "Project",
    "职责": "Responsibility",
    "UDP 接收、解析和遥测帧": "UDP receive, parsing and telemetry frames",
    "领域模型与公共类型": "Domain models and shared types",
    "圈速、路线、分段和驾驶分析": "Lap, route, sector and driving analysis",
    "SQLite、录制、备份与数据目录": "SQLite, recordings, backups and data paths",
    "仪表盘、圈速和地产赛事模块": "Dashboard, lap analysis and estate race modules",
    "透明 HUD、布局与格式化": "Transparent HUDs, layouts and formatting",
    "更新检查、校验与替换": "Update checks, verification and replacement",
    "WPF 主程序与模块装配": "WPF application shell and module composition",
    "构建 RaceServer": "Build RaceServer",
    "原生端与 Cloudflare 端共享协议语义。协议、总控接口和 Web 功能变更必须同步实现并补齐双端测试。": "The native and Cloudflare servers share one protocol contract. Protocol, Race Control API and web changes must be implemented and tested on both platforms.",
    "协议字段边界": "Protocol field boundaries",
    "FH6 官方 Data Out 固定为 324 字节。可以直接获得位置、速度、姿态、输入、动力、悬挂和轮胎状态等字段，但不提供：": "Official FH6 Data Out packets are 324 bytes. They provide position, speed, attitude, inputs, powertrain, suspension and tire state, but do not include:",
    "官方赛道 ID 和赛事 ID；": "Official track or race IDs.",
    "对手车辆遥测；": "Opponent vehicle telemetry.",
    "调校 ID、宽体或精确车辆几何。": "Tune IDs, wide-body state or exact vehicle geometry.",
    "开发时以官方字段定义为准。推导数据必须与官方字段明确区分。": "Use the official field definitions when developing. Derived data must remain clearly distinct from official fields.",
    "客户端架构": "Client architecture",
    "数据流、模块、Overlay 与存储": "Data flow, modules, Overlay and storage",
    "FH6 遥测开发参考": "FH6 telemetry development reference",
    "字段、推导和缺失数据": "Fields, derived values and unavailable data",
    "RaceServer 仓库": "RaceServer repository",
    "协议、总控与部署源码": "Protocol, Race Control and deployment source",
    "车辆标识符文档与离线名称映射来源": "Vehicle identifier documentation and offline name source",
    "客户端 Releases": "Client releases",
    "正式包与 SHA-256": "Stable packages and SHA-256 files",
    "全平台与 Cloudflare 发行包": "All platforms and Cloudflare package",
    "致谢": "Acknowledgements",
    "感谢": "Thanks to",
    "HDR 维护并提供 FH6 Car Ordinals 车辆标识符文档": "HDR for maintaining and sharing the FH6 Car Ordinals documentation",
    "。LazyForza 使用内置快照和本地缓存识别车辆名称。启动发现新修订后可选择下载、稍后或忽略该修订；设置 → 维护 → 车辆名称库可手动检查，无需升级或重启程序。离线或更新失败时继续使用已有名称。": ". LazyForza resolves vehicle names using a bundled snapshot and local cache. When a new revision is found at startup, choose to download it, postpone it or ignore that revision. Check manually in Settings → Maintenance → Vehicle names without upgrading or restarting the app. Existing names remain available offline or if an update fails.",
    "License 与商标": "License and trademarks",
    "LazyForza 和 RaceServer 使用 MIT License。项目为非官方社区作品，与 Microsoft、Xbox 或 Playground Games 无隶属关系；相关商标属于其各自权利人。": "LazyForza and RaceServer use the MIT License. They are unofficial community projects not affiliated with Microsoft, Xbox or Playground Games; all related trademarks belong to their respective owners.",
    "返回顶部 ↑": "Back to top ↑",
    "复制": "Copy",
    "复制代码": "Copy code",
    "已复制": "Copied",
    "复制失败": "Copy failed"
  };

  function chooseLanguage(languages) {
    for (const candidate of languages || []) {
      const value = String(candidate || "").toLowerCase();
      if (value.startsWith("zh")) return "zh-Hans";
      if (value.startsWith("en")) return "en";
    }
    return "en";
  }

  function storedLanguage() {
    if (typeof window === "undefined") return null;
    if (typeof globalObject.localStorage === "undefined") return null;
    try {
      const value = globalObject.localStorage.getItem(STORAGE_KEY);
      return value === "zh-Hans" || value === "en" ? value : null;
    } catch {
      return null;
    }
  }

  function browserLanguage() {
    if (typeof window === "undefined") return "en";
    if (typeof globalObject.navigator === "undefined") return "en";
    const languages = globalObject.navigator.languages?.length
      ? globalObject.navigator.languages
      : [globalObject.navigator.language];
    return chooseLanguage(languages);
  }

  const language = storedLanguage() || browserLanguage();

  function text(value) {
    if (language !== "en" || !value) return value;
    const dateMatch = value.match(/^(\d{4})\.(\d{2})\.(\d{2}) 更新$/u);
    if (dateMatch) return `Updated ${dateMatch[2]}/${dateMatch[3]}/${dateMatch[1]}`;
    return ENGLISH[value] || value;
  }

  function translateTextNode(node) {
    const value = node.nodeValue || "";
    const trimmed = value.trim();
    const translated = text(trimmed);
    if (!trimmed || translated === trimmed) return;
    const leading = value.slice(0, value.indexOf(trimmed));
    const trailing = value.slice(value.indexOf(trimmed) + trimmed.length);
    node.nodeValue = `${leading}${translated}${trailing}`;
  }

  function apply(root) {
    if (typeof document === "undefined") return;
    document.documentElement.lang = language === "en" ? "en" : "zh-CN";
    if (language === "en") {
      const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
      const nodes = [];
      while (walker.nextNode()) nodes.push(walker.currentNode);
      nodes.forEach(translateTextNode);
      for (const element of root.querySelectorAll("[aria-label], [title], [placeholder], meta[content]")) {
        for (const attribute of ["aria-label", "title", "placeholder", "content"]) {
          if (!element.hasAttribute(attribute)) continue;
          const value = element.getAttribute(attribute);
          if (ENGLISH[value]) element.setAttribute(attribute, ENGLISH[value]);
        }
      }
    }

    for (const selector of document.querySelectorAll("[data-language-select]")) {
      selector.value = language;
      selector.addEventListener("change", () => {
        try {
          globalObject.localStorage.setItem(STORAGE_KEY, selector.value);
        } catch {
          // Continue with the current page when storage is unavailable.
        }
        globalObject.location.reload();
      });
    }
  }

  const api = { language, text, apply, chooseLanguage, english: ENGLISH };
  globalObject.WebsiteI18n = api;
  if (typeof module !== "undefined" && module.exports) module.exports = api;

  if (typeof document !== "undefined") {
    if (document.readyState === "loading") {
      document.addEventListener("DOMContentLoaded", () => apply(document));
    } else {
      apply(document);
    }
  }
})(typeof window !== "undefined" ? window : globalThis);
