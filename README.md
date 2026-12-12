<p align="center">
  <img src="docs/assets/LazyForzaReadmeBanner.png" alt="LazyForza" width="720">
</p>

<p align="center">Forza Horizon 6 的本地遥测、驾驶分析与地产赛事工具</p>

<p align="center"><a href="#简体中文">简体中文</a> · <a href="#english">English</a></p>

## 简体中文

当前正式版为 [`1.6.3`](https://github.com/Laz22y/LazyForza/releases/tag/v1.6.3)（[GitCode 镜像](https://gitcode.com/Laz22y/LazyForza/releases/tag/v1.6.3)）。地产赛事推荐搭配 RaceServer `0.6.0`，使用协议 v2。

<p align="center">
  <a href="https://laz22y.github.io/LazyForza/">官网</a> ·
  <a href="https://laz22y.github.io/LazyForza/docs/">完整文档</a> ·
  <a href="https://github.com/Laz22y/LazyForza/releases/latest">下载</a> ·
  <a href="https://github.com/Laz22y/LazyForza.RaceServer">RaceServer</a>
</p>

LazyForza 通过 FH6 官方 UDP Data Out 获取数据，不读取游戏内存、不注入 DLL、不修改游戏进程。设置、圈速、车辆学习和录制默认保存在本机。

在「设置 → HUD → 通知」开启赛后摘要，回到自由驾驶即可查看最快圈或完赛用时。手动录入赛道时，HUD 会提示下一步。季节赛现在按活动分卡展示。

## 功能

| 模块 | 能力 |
| --- | --- |
| 实时 HUD | 速度、挡位、转速、踏板、方向、轮胎、动力和换挡提示；部件可独立移动、缩放和调节透明度 |
| 圈速分析 | 已保存圈速与分段、速度与驾驶输入、走线和距离游标联动 |
| 地图 | 按需下载完整日本地图或道路图；记录道路与越野足迹，生成日／周／月／年总结；筛选赛道并跳转圈速分析 |
| 季节赛 | 查看活动、路线、要求和奖励，管理本地完成记录与积分，支持锦标赛赛后确认 |
| 未匹配路线记录 | 默认关闭，在圈速分析页顶部开启；无需收录即可分析；重复完整路线自动归并，可删除或归入已有赛道，完整圈可加入个人赛道库 |
| 车辆学习 | 按车型、性能等级和可观测调校特征学习换挡目标，离线识别车辆名称 |
| 录制与回放 | 可选自动录制、容量保护、`.lfztelemetry` 导入导出和联动回放 |
| 地产赛事 | 可暂存和局部修订的环道录入、维修区轨迹校验、路线收益切弯证据、赛事 HUD 与弱网提醒，并可连接独立 RaceServer |
| 数据与更新 | 本地数据库、备份、诊断；GitCode/GitHub 更新回退及双层完整性校验 |

实验性漂移 HUD 默认关闭，根据本车 UDP 遥测显示侧滑角、控车趋势和失控风险提示。

### 季节赛

从侧栏打开「季节赛」，默认显示当前系列和季节。点击右上角的系列封面可浏览各系列的日期和本地记录积分。切换到历史系列时从夏季开始，也可用顶部标签切换四季。活动卡片列出比赛要求、路线、奖励和积分，特技目标支持公英制。联网时应用可从 GitCode 或 GitHub 载入最新目录和封面。离线使用已下载目录或内置的 S01–S09，已缓存的封面也可显示。活动随界面语言显示简中或英文。数据超过覆盖日期后仍可查阅最后一季。

每项锦标赛、终极考验和 EventLab 都有独立卡片。每周挑战按章节查看，七项每日挑战列出完整要求、时间和完成状态。EventLab 可手动标记完成。

在「设置 → 维护 → 官方赛道库」可检查赛道更新。下载后重启应用，新赛道即可用于地图和圈速分析。

进度栏显示已完成活动数和已获积分，各自与本季总数对照。未解锁的每日挑战也计入活动和积分总数。在活动卡片上标记完成，也可一次选择多项。「选择撤销已完成项」会把完成标记换成撤销按钮，再按「确认撤销」保存。季节与系列奖励按本地记录中的积分显示是否达标。每月劲敌完成一次后，四季同步标记完成，每季计 1 分，系列合计 4 分。撤销时同步扣回。

在「设置 → HUD → 通知」打开季节赛确认。弹窗大小、不透明度和确认时长可在设置中调整，位置在 HUD 布局编辑器中设置。自动识别限于生效中的锦标赛，支持环道和点到点路线。单人可换车并按任意顺序完成三条路线。多人使用同一辆车连续完赛两场或三场，回到自由驾驶后询问。按 F8 记录完成，按 F9 关闭询问。

「显示赛后摘要」默认关闭，可在同一处开启。完赛回到自由驾驶后，环道显示最快圈和最近的有效圈速（最多三圈），点到点显示完赛用时。摘要沿用「当前比赛」中的 Delta 对比范围，显示与赛前最佳的差距，刷新纪录时以紫色突出。分段完整时还可查看理论最快圈和差距最大的分段。连续开赛时，普通摘要只展示末场。季节赛确认卡按参赛顺序列出已识别的两场或三场。开启赛后摘要后，每站还会显示最快圈或完赛用时，缺少计时的分站显示「—」。

「显示赛道录入提示」默认开启。主动添加普通赛道、录入地产环道或修改起终点线与维修区时，驾驶中会短暂提示当前步骤、需要重试的原因或保存结果。后台记录未匹配赛道时保持安静。录入提示无需按键，可在「通知」中单独关闭。

### 地图、足迹与总结

侧栏「地图」常驻，首次进入可下载或导入完整地图（约 113.50 MiB）及道路图（约 12.91 MiB）。确认开启足迹后，实时驾驶会自动记录，比赛中可与圈速分析同时运行；可随时暂停或关闭。总结在本机计算，支持滚动查看驾驶日历、驾驶节奏、常用车辆等统计，无需调用大模型。

三个标签独立记忆底图，区域悬停提示默认关闭，地图控件跟随六种主题色。地图页设置及「设置 → 维护」可删除底图而保留驾驶记录。使用与数据迁移方法见[地图说明](docs/MAPS.md)。

### 驾驶分析与语音工程师

赛道识别支持后排发车。开局暂停或停车等人后可以继续识别。两条路线共用起步路段时，程序会等到走线足以区分赛道，再补回从起跑线开始的分段和圈速。连续开赛时，程序结合上一场的完赛信息、重置的计时和起跑位置重新识别赛道。低速转移到远处的已知发车位时，即使上一场没有成绩，也能开始新会话。普通暂停和倒带保留当前会话。

圈速对比、赛后复盘和回放工作台支持手动弯道分析：在走线预览上依次点击起点和终点，高亮所选区间，也可输入距离微调。有兼容的固定参考时优先使用，否则默认「仅分析本圈」，显示区间耗时、制动起点、最低速度及恢复油门位置；可从全部保留历史中选择兼容的有效参考圈，按赛道距离比较差异。走线支持滚轮缩放、拖动平移和双击复位；最多显示三条差异说明，点击即可定位曲线。区间标记保存在本机，每个赛道版本最多 32 个；无法确认路线版本的记录按单圈保存标记，跨终点弯请拆成两段。

圈速分析默认按比赛整理记录。地产练习、排位、正赛和独立计时分别归档，普通地图按本地识别的比赛会话归档；选择场次可查看记录总用时、典型圈速、波动和逐圈节奏，再打开某圈深入分析。「单圈对比」通过「选择对比圈」切换最多四圈。圈记录支持收藏、命名、备注和固定参考；可按名称、备注或车型搜索，也可只看收藏。默认每赛道保留目标为 500 圈，可在「设置 → 遥测与录制 → 圈记录存储」自定义为 1–10,000 圈，并查看空间用量。自动清理保护收藏、固定参考及各车型与可观测车辆条件下的代表圈，保留其完整场次；受保护记录与完整比赛可能超出目标。旧记录按已有会话整理，缺失圈不会补全；记录总用时不包含缺失圈和服务端处罚。「曲线」「走线」「弯道」使用统一页签；导入、导出和记录管理常驻页面顶部，实时分段集中在「当前比赛」显示。回放的播放、时间轴与读数集中显示；弯道编辑收起后保留草稿，切换视图仍保持距离游标联动。

弯道比较要求路线修订、方向、分段版本及车辆条件兼容。旧圈缺少路线修订、保存的赛道或完整车辆信息时，仍可按本圈遥测查看曲线、输入与弯道指标；界面说明无法比较的具体原因，不补造历史信息。参考圈区间样本不足时保留本圈指标；缺少输入事件的位置显示「—」。差异说明描述已记录的操作与耗时差异；判断原因还需结合调校、天气等条件。

地产赛事页提供默认关闭的「语音比赛工程师」，播报旗语变化、新处罚、个人最快圈和关键进站预测。设置区域位于赛事信息下方，默认收起，点击标题可展开全部语音设置。可调整音量或立即静音；静音会停止当前语音及提示音并清空待播消息，恢复后不补播。红旗优先打断普通播报，重复事件与频繁预测会被去重和冷却。进站建议保留「预计」「可能」等不确定性表述。

播报密度可选精简、均衡或详细，四类播报可分别开关，设置自动保存。类别与最近播报记录默认折叠，展开可查看最近 20 次播报及完成、中断或失效状态。「重复上一条」只重播仍有效且完整播出的最新一条；旗语变化、处罚修改／撤销／执行、断线或赛事切换后，旧消息不可重播。记录仅保留在当前语音会话中，试听不计入。

语音默认使用 Windows 已安装的对应语言本地 SAPI 语音，无需联网；每次完整播报前后有原创的无线电接通／断开音，包含短双脉冲、轻微扫频和电台噪声尾音。语音准备好后才播放接通音，静音或中断会立即停止本次输出。缺少语音或音频不可用时只停用播报，比赛照常进行。安装对应语音后，可关闭再启用工程师以重试。合成与播放已通过独立接口分离，内置 Windows 本地语音及可选的 ElevenLabs、Azure Speech、腾讯云、阿里云智能语音交互、千问 AI 平台和 MiniMax API；开发接口见 [语音输出说明](docs/RACE_ENGINEER_SPEECH.md)。

接通音后留出 180 毫秒，语音结束后留出 220 毫秒再播放断开音。展开「自定义接通/断开音」可分别导入 WAV、MP3、M4A 或 FLAC（每段最多 5 秒、10 MB，需系统支持解码），也可分别恢复默认；导入后保存音频副本，不依赖原文件路径。「试听」随机选择一句比赛示例，使用当前音量和提示音，无需连接赛事或开启自动播报；静音和零音量时不可试听，真实赛事消息优先。再次点击可停止试听。

提示音支持独立开关接通音和断开音，关闭时跳过对应停顿并保留自定义音频。「Windows 音色」列出本机 SAPI 可用的中英文声音，默认跟随界面语言；选择英文音色时使用英文播报。切换会停止旧输出并清空待播消息，音色、音量、提示音开关和自定义音频均自动保存，重启后继续沿用；保存的音色不可用时提示并回退默认。「试听」使用当前选择。

在工程师旁打开「语音服务…」浮窗，可配置 ElevenLabs API Key、音色、模型和播报语言，或 Azure Speech 资源密钥、全球资源区域和中英文音色，再使用「试听」检查效果。ElevenLabs 默认模型为 Flash v2.5，也可选择 Multilingual v2 或 Eleven v3；Azure 默认跟随音色语言。浮窗还支持腾讯云签名凭据、阿里云 NLS AppKey 与自动续期 Token、千问 Qwen-TTS 平台 API Key，以及 MiniMax 中国站／国际站。阿里云智能语音交互与千问模型服务分别接入，凭据和音色不能混用。各家配置分别保存，凭据经当前 Windows 用户加密；在线合成会发送播报文本并消耗账户额度，可选择服务失败时回退本地语音。Windows 音色选择也收纳在该浮窗中。

## 快速开始

1. 从 [Releases](https://github.com/Laz22y/LazyForza/releases/latest) 下载 Windows 安装包，或下载 `win-x64.zip` 便携版并完整解压；
2. 启动 LazyForza，按首次启动指引选择语言、玩家代号、数据目录和关闭方式；
3. 在指引中按提示开启 FH6 Data Out。收到有效遥测后会自动进入主窗口，也可暂时跳过连接。

安装版默认安装到 `C:\Program Files\LazyForza`，创建开始菜单入口；桌面快捷方式和 `.lfztelemetry`、`.lfzlap`、`.lfzestate` 文件关联可在安装时选择。便携版不写入这些系统项。每个便携版目录独立保存初始化状态；安装版卸载时保留数据库，并在重新安装后再次显示初始化指引。正式安装版默认启动检查更新，正式便携版默认关闭，两者都可在设置中修改。预览版使用独立初始化状态和 GitCode/GitHub 预发布更新通道，每次启动检查并自动安装更高预览版，检查或更新失败后可继续使用当前版本；正式版不参与该通道，预览包不会自动转为正式版。发行说明同时提供中文和英文，程序按当前界面语言显示对应内容。所有包都包含 .NET 运行时，且可在首次启动或设置页选择数据目录。

设置页修改后自动保存并应用，无需点击应用按钮。语言、HUD、录制选项和有效的遥测监听地址／端口可直接生效；切换数据目录后提示重启，由用户选择时机，原目录数据保留在原处。UI 强调色提供默认蓝、暗夜紫、清新绿、鲜艳红、纯粹白和低调灰六种选择。

「设置 → 遥测与录制 → 遥测转发」可将 Live 原始 UDP 包发送给一个其他软件或设备，默认关闭；填入接收端 IP 与端口即可，模拟与回放不转发。监听端口允许 1–65535，5200–5300 的冲突建议可以忽略关闭；实际端口占用仍会报错。[配置说明](docs/SETTINGS_AND_SIDEBAR.md)

侧栏底部显示遥测状态与当前 UDP 端口，模拟／回放模式显示对应来源。设置 → 常规 → 快速设置可选择显示语音工程师静音、HUD 换挡提示、本车换挡推荐、语音音量、HUD 整体不透明度、地产赛事底板不透明度、比赛自动录制和减少动态，默认显示静音与 HUD 换挡提示，已有自定义列表保持原有选择。音量与不透明度通过滑块浮窗调整，与设置页同步并自动保存；关闭比赛自动录制时会保存当前自动录制。HUD 换挡提示控制主仪表盘与漂移 HUD 的提示符号显示，可随时切换；本车换挡推荐控制当前车辆配置是否提供升降挡建议，与「车辆与换挡」页同步，车辆配置就绪后可用。两项独立保存，隐藏符号时继续学习车辆数据。较短窗口或选择较多项目时，快速入口合并为图标行，设置入口固定在底部。

「设置 → HUD → HUD 布局方案」可新建、重命名、切换和删除方案。新建会复制当前配置，布局编辑器、显示设置和侧栏调整自动保存到当前方案；重启后继续使用上次选择。方案包含位置、缩放、部件、透明度、动态与显示时序，配置备份同时保存全部方案。「设置 → 常规 → 快速设置」可添加 HUD 布局方案入口，在侧栏直接切换。

在「设置 → HUD → 显示内容」中，仪表盘可选择经典或 FORMULA 皮肤；经典圈速 HUD 与 FORMULA 圈速 HUD 独立开关，可同时显示。每种圈速 HUD 的位置、大小与吸附状态独立保存，仪表盘两套皮肤分别记忆部件布局，所有选择随布局方案保存。「布局与大小」调整各 HUD 的尺寸，布局编辑器调整位置；透明度、动态、部件和显示时序收在各自的折叠分组中。

FORMULA 使用紧凑数字仪表、挡位上下沿换挡提示和三个滚动分段槽；分段槽显示上一段、当前段和下一段，保留实际分段数量与判定，当前段的指示标随段内路线进度移动。圈速面板采用圆角矩形，主读数在没有有效 Delta 时显示完整计时；实时差值可用时动画接入，关闭实时 Delta 时有效过段差值临时覆盖计时后退场。过段提示按相邻分段用时调整显示时长，两次覆盖之间留出圈时显示时间，密集触发不排队补播。首圈没有上一圈记录时显示「—」，兼容的历史参考仍可用于比较。总圈数仅在地产正赛有已知配置时显示。

「当前比赛」顶部可开启「连续实时 Delta」，与原有分段 Delta 同时显示；「Delta 对比」可选择同赛道、同性能等级、同性能分或同车辆的最佳有效圈，默认同性能等级。圈中更改对比范围于下圈生效；没有可用参考采样时实时值显示「—」。这两项及其他快速设置都可通过原控件旁的图钉固定或移出侧栏，与常规设置的勾选列表同步。

HUD 设置中的“地产赛事底板不透明度”只调整面板底色，文字、旗语与状态标识保持清晰；“整体不透明度”仍同时影响所有 HUD，并与各赛事部件的不透明度叠加。设置保存后在重启时保留。开启“减少动态”可立即显示赛事状态，关闭淡入、位移和闪动效果。

“赛事组件”可独立调整 11 个组件的显示开关与不透明度，修改后自动生效并保存。当前使用经典主题，组件位置、缩放与不透明度分别保存。

主窗口默认以 1440×900 的逻辑尺寸居中打开；按所在屏幕的缩放和工作区自动收敛，给桌面留出边距。小屏幕或手动缩小窗口时仍可滚动查看完整内容。概览集中显示当前赛事、赛道预览、遥测状态和最近圈记录，可直接进入圈速分析或回放工作台；没有赛事或圈记录时显示等待状态。

主窗口使用无系统标题栏的顶部品牌栏：原 Logo、灰色版本号与更新名同排，右侧保留最小化、最大化／还原和关闭按钮。顶部空白可拖动、双击最大化，边缘可缩放，关闭仍遵守退出／托盘设置。版本信息宽度足够时同排，空间不足时淡入淡出轮换，仅超长项缓慢滚动；鼠标悬停暂停并显示完整信息，窗口失焦或最小化时暂停动画。“减少动态”及 Windows 动画开关可使其改为静态省略显示。详见[品牌栏版本信息说明](docs/RELEASE_BRAND_LABEL.md)。

需要通过命令行固定目录时可使用：

```powershell
LazyForza.App.exe --data-dir "D:\LazyForza_Data"
```

完整的安装、功能、数据、故障排查和开发说明见 [LazyForza 文档](https://laz22y.github.io/LazyForza/docs/)。

「关于」入口位于侧栏「设置」上方，展示品牌图、当前版本与更新名，以及官网、使用文档、客户端 GitHub／GitCode 和服务端 GitHub 链接。更新公告可浏览全部历史版本，在公告栏内每页显示 5 条，点击卡片展开正文，并按界面语言选择更新说明。正式版只显示正式更新，预览版包含预览更新；打开页面时按当前更新来源获取公告，失败时尝试备用来源，已加载内容缓存在本机供离线翻页，可手动刷新。

全新安装后可从「关于 → 更新公告 → 新功能」查看当前版本的亮点。从 1.6.1 之前的版本升级到 1.6.1 或更高版本时会展示一次完整亮点历史，之后的升级按版本从新到旧展示尚未看过的亮点。自动提醒可在「设置 → 维护 → 应用更新」关闭。

## RaceServer

[LazyForza.RaceServer](https://github.com/Laz22y/LazyForza.RaceServer) 是独立的地产赛事服务端，提供：

- 1–12 名车手和额外 OB 席位；
- 练习、多节排位、正赛、稳定秒差、旗语、处罚、碰撞调查和可选断线计圈恢复；
- 维修区、车队、赛道文件托管与阶段赛果归档；
- 客户端可收藏常用服务器并在进入房间前测试可达性和协议兼容性；
- Web 总控支持超管、管理员和裁判多账号分权；
- 发车前检查仅作警告，总控可确认后强制发车；
- 可复用赛事规则模板、可迁移赛事项目包和独立令牌保护的公开实时计时页；
- Windows、Linux、macOS 自托管包和 Cloudflare Durable Objects 版本。

只使用实时 HUD 和圈速分析时不需要部署服务端。部署前阅读[赛事服务端指引](https://laz22y.github.io/LazyForza/docs/#race-server)。

RaceServer 0.6.0 将项目、规则与赛程、赛果记录分开管理。一项目对应一场赛事，准备新一场保留旧赛果并释放离线占位；客户端主动退出房间后释放身份与名额，暂时掉线可恢复原身份。原生服务端支持重启恢复，进行中的赛事等待管理员确认后续赛。部署与升级步骤见 [RaceServer 说明](https://github.com/Laz22y/LazyForza.RaceServer#原生重启恢复)。

### 地产赛事直连（实验）

[地产赛事直连房间（实验）](docs/ESTATE_PEER_ROOMS.md)由房主在本机运行赛事服务，其他成员使用邀请代码和密码加入。**直连需要双方的网络环境支持，参与者之间须有可达的 TCP 或 UDP／QUIC 通路。** 客户端 1.6.3 配套房主组件 0.6.0-r6，加入者无需安装组件。连接失败后可交换回执尝试 UDP 与反向 TCP；UDP／QUIC 需要支持 QUIC 的 Windows 11，反向 TCP 需要加入者有可入站地址。房主组件通过 [GitHub](https://github.com/Laz22y/LazyForza.Components/releases)／[GitCode](https://gitcode.com/Laz22y/LazyForza.Components/releases) 按需下载并独立更新，支持签名校验、离线导入、项目备份与恢复上一版。

## 本地构建

需要 Windows 10/11 x64、.NET SDK 9 和 PowerShell 7：

```powershell
dotnet restore LazyForza.sln --configfile NuGet.Config
./scripts/Test-Client.ps1
dotnet run --project src/LazyForza.App/LazyForza.App.csproj --no-build --no-restore -c Debug
```

测试脚本默认构建并运行快速检查；小改动可通过 `-Project` 和 `-Filter` 只检查相关功能。发行前使用 `./scripts/Test-Client.ps1 -Suite Full -Configuration Release`，包含全赛道与真实网络超时回归。运行日志和耗时摘要位于 `artifacts/tests/`。

模拟与回放：

```powershell
dotnet run --project src/LazyForza.App/LazyForza.App.csproj -- --demo
dotnet run --project src/LazyForza.App/LazyForza.App.csproj -- --replay "C:\path\session.lfztelemetry"
```

## 开发资料

GPT-5.6 Sol 参与了此前版本的开发。1.5.3 版本起由 GPT-6 Astra 开发。

- [Coding Agent 开发入口](AGENTS.md)
- [完整用户与开发者文档](docs/LazyForza-Documentation.md)
- [架构](ARCHITECTURE.md)
- [FH6 遥测开发参考](FH6_TELEMETRY_DEVELOPMENT_GUIDE.md)

FH6 UDP 不提供官方赛事 ID、对手遥测或调校 ID。推导数据会与官方字段明确区分。

## 致谢

感谢 [HDR 维护并提供 FH6 Car Ordinals 车辆标识符文档](https://gist.github.com/HDR/0659d1717bc61504bf83750628963f4f)。LazyForza 使用内置快照和本地缓存识别车辆名称，启动时检查上游修订，确认后独立下载更新，无需升级或重启程序。可选择稍后更新或忽略该修订，也可在「设置 → 维护 → 车辆名称库」手动检查。离线或更新失败时继续使用已有名称；未手动命名的车辆配置随名称库刷新，手动名称保留。

应用升级保留较新的名称缓存；配置与车辆备份附带名称库，恢复时也保留较新版本。设置中更换数据目录会携带名称库。新预览目录首次启动可选择原数据目录继续使用已有数据。

## License

[MIT](LICENSE)。LazyForza 是非官方社区项目，与 Microsoft、Xbox 或 Playground Games 无隶属关系；相关商标属于其各自权利人。

## English

Current stable release is [`1.6.3`](https://github.com/Laz22y/LazyForza/releases/tag/v1.6.3) ([GitCode mirror](https://gitcode.com/Laz22y/LazyForza/releases/tag/v1.6.3)). RaceServer `0.6.0` is recommended for estate racing, using protocol v2.

LazyForza is a local telemetry, driving-analysis and estate-racing tool for Forza Horizon 6. It uses only official FH6 UDP Data Out: no game-memory access, DLL injection or game-process modification. Settings, laps, vehicle learning and recordings stay on your PC by default.

Enable race summaries in **Settings → HUD → Notifications** to see your best lap or finish time when you return to free roam. HUD tips guide you through manual track recording. Festival Playlist events now have individual cards.

### Features

| Area | What it provides |
| --- | --- |
| Live HUD | Speed, gear, RPM, pedals, steering, tires, power and shift guidance with independent layout, scale and opacity |
| Lap analysis | Saved laps and sectors, corner comparisons, speed and driving inputs, racing lines and a linked distance cursor |
| Map | Download the Japan map or road map on demand; record road and off-road footprints, generate summaries by day, week, month or year, filter tracks and open lap analysis |
| Festival Playlist | Browse activities, routes, restrictions and rewards, manage local completion and points, and get championship finish prompts |
| Vehicle learning | Shift targets by vehicle, performance class and observable tune traits, with offline vehicle-name mapping |
| Recording and replay | Optional automatic recording, storage limits, `.lfztelemetry` exchange and linked replay |
| Estate racing | Pausable circuit capture, component-level revision, pit-route checks, shortcut evidence, race HUD and network warnings |
| Data and updates | Local database, backup and diagnostics, plus verified GitCode/GitHub update fallback |

The experimental drift HUD is disabled by default and uses local UDP telemetry to show slip angle, control trends and spin-risk guidance.

### Festival Playlist

Open Festival Playlist from the sidebar to see the active season. Select the cover in the upper right to browse series dates and locally recorded points. Past series open in Summer. Use the season tabs to browse the other weeks and choose metric or imperial units for PR stunt targets. The catalog is available in Simplified Chinese and English. The app can load newer catalog data and covers from GitCode or GitHub. Offline, it can display cached covers and use the saved catalog or the bundled S01–S09 data.

Championships, The Trial and EventLab have separate cards. Browse the Weekly Challenge by chapter and see the full requirements, timing and completion status of all seven dailies together. Mark EventLab events complete manually.

Check for track catalog updates under **Settings → Maintenance → Official track catalog**. Restart after downloading to use new tracks in the map and lap analysis.

Mark activities complete individually or in a batch. Choose completed items to undo and confirm each removal. The progress bar shows completed activities and earned points against each season's totals, including locked daily challenges. Each completed Monthly Rivals event counts toward all four seasons.

Enable the finish prompt in Settings → HUD → Notifications. It appears after a supported active championship ends. The app recognizes three solo races or two or three consecutive co-op races before returning to free driving. Press F8 to record completion or F9 to dismiss. Set the size, opacity and confirmation duration in HUD settings, and move the prompt with the layout editor.

Track recording guidance is on by default. Brief prompts help with manual track recording, estate circuit validation, start/finish line changes and pit lane recording. Background capture of unmatched routes stays silent. You can turn guidance off separately in Notifications.

Race summaries are off by default. Enable them in Notifications to see your best lap, valid lap count and up to three recent valid lap times for circuits, or your finish time for sprints. The summary uses your Current Race Delta comparison. New records appear in purple. Complete sector data can reveal a theoretical best lap and the largest sector loss. After back-to-back races, the regular summary covers the final race. Festival Playlist confirmations list two or three races in the order you drove them. Enable race summaries to see each best lap or finish time. A dash indicates a missing time.

### Maps, footprints and summaries

Map is always available in the sidebar. On first use, download or import the full map (about 113.50 MiB) or Roads (about 12.91 MiB). Confirm footprint recording to save live driving, including races alongside lap analysis; pause or turn it off at any time. Scroll through locally computed summaries with driving calendars, rhythm and frequent cars, without calling an AI model.

Each tab remembers its base map. Hover region labels are off by default, and map controls follow all six accent colors. Remove base maps from Map settings or Settings → Maintenance while keeping driving records. See the [map guide](docs/MAPS.en.md) for use and data migration.

### Driving analysis and race engineer

Track identification accommodates rear grid positions and waits for route divergence when events such as Goliath and Legend Island share an opening corridor. A newly reset race clock and a low vehicle speed at a different known grid far from the previous event can open a new competition session even without a saved result. Ordinary menu pauses and rewinds preserve the current session.

Lap comparison, post-race review and the replay workbench support manually marked corner intervals. Click the start and end points on the racing-line preview, fine-tune the distances if needed, and choose another recorded valid reference lap. Zoom with the wheel, drag to pan and double-click to reset. Compare interval time, brake onset, minimum speed and throttle recovery position on the same distance axis. Up to three localized observations link to the curves. Up to 32 intervals are saved locally per track revision; split intervals that cross the finish line.

Lap analysis groups saved laps into sessions by default. Estate practice, qualifying, races and solo timing are kept separate; ordinary maps use locally detected game sessions. Select a session to review recorded time, typical pace, variation and lap-by-lap progress, then inspect an individual lap. In Lap comparison, expand “Choose laps to compare” to compare up to four. Set a per-track retention target from 1 to 10,000 laps in Settings → Telemetry and recording → Lap record storage. The default is 500. Favorites, pinned references, representative best laps and their full sessions are protected. Older records use their existing session IDs; missing laps are not reconstructed, and recorded time excludes missing laps and server penalties. Charts, racing lines and corners share a consistent tab layout, with import, export and record management near the top. Live sectors are shown in Current race. Replay groups playback controls, the timeline and readouts together. Collapsing the corner editor preserves its draft, and switching views keeps the distance cursor linked.

Recording unmatched game-event routes is off by default. Enable Record unmatched tracks at the top of Lap analysis; its pin adds a sidebar shortcut. Turning it off stops capture and discards the unfinished fragment while keeping saved laps. Select an unnamed route to analyze its laps, charts and racing line without adding a preset. Complete routes are matched across sessions and grouped together. After a race, delete route records or assign them to an existing track with a geometry preview; a severe mismatch requires explicit force and cannot contribute a best lap. A complete lap can also be added to the personal track library. Incomplete records remain viewable but are excluded from best laps and enrollment. Fragments under 10 seconds, 100 meters of continuous travel or 40 samples are discarded. Recording checkpoints are saved every five seconds for recovery, and lap exports and backups include the analysis route.

Corner comparisons require compatible route revisions, directions, sector versions and vehicle conditions. Older laps remain viewable and replayable. Intervals with sufficient samples provide observations; other intervals explain the missing evidence. Observations describe recorded inputs and time differences; interpreting causes also requires considering tune, weather and other conditions.

The Estate racing page includes an optional race engineer, disabled by default. Its settings sit below the race information and are collapsed by default; click the heading to expand all speech controls. It announces flag changes, new penalties, personal bests and important pit predictions, with priority, deduplication and cooldowns. Red flags interrupt routine speech. Volume and immediate mute controls apply to speech and the locally synthesized radio cues before and after each complete transmission. Mute clears pending messages; unmuting does not replay them. Pit advice explicitly remains an estimate.

Speech defaults to an installed Windows SAPI voice for the selected language, without a network service. Original radio connect/disconnect cues combine short pulses, subtle frequency sweeps and brief squelch tails. The radio opens only once speech is ready; muting or interrupting stops the transmission. Missing voices or audio failures disable speech without affecting the race. After installing a compatible voice, disable and enable the engineer to retry. Synthesis and playback have separate interfaces; Windows speech remains the default, with ElevenLabs, Azure Speech, Tencent Cloud, Alibaba Cloud NLS, Qianwen AI and MiniMax as optional providers. See the [speech integration guide](docs/RACE_ENGINEER_SPEECH.md).

Speech starts 180 ms after the connect cue; the disconnect cue follows speech after 220 ms. Expand “Custom connect/disconnect sounds” to import WAV, MP3, M4A or FLAC clips (up to 5 seconds and 10 MB each, subject to installed Windows codecs), or reset either cue. An audio copy is saved independently of the source file. “Preview” plays a random race sample with the current volume and cues, even offline with automatic speech disabled. Mute and zero volume block previews; live race messages take priority. Click again to stop.

Radio cues support independent connect/disconnect switches. Disabling a cue skips its adjacent pause and keeps the imported clip. “Windows voice” lists installed Chinese/English SAPI voices; the default follows the interface language, while an English voice uses English race messages. Switching stops the old output and clears pending speech. Voice and cue settings survive restarts; unavailable saved voices fall back to the default with a notice. Preview uses the current selection.

Open “Speech service…” next to the engineer to configure an ElevenLabs API key, voice, model and language, an Azure Speech resource key, global resource region and Chinese/English voice, or a Windows voice. ElevenLabs defaults to Flash v2.5; Multilingual v2 and Eleven v3 are also available. Azure defaults to the voice's language. The same window also supports Tencent Cloud signing credentials, Alibaba NLS AppKey and automatic token renewal, Qianwen Qwen-TTS API keys, and MiniMax China or International accounts. Alibaba NLS and Qianwen model services use separate credentials and voices. Provider settings are saved separately, with credentials encrypted for the current Windows user. Online synthesis sends speech text and uses account credits; optional Windows fallback keeps speech available during service failures. Preview uses the selected service.

### Quick start

1. Download the Windows installer from [Releases](https://github.com/Laz22y/LazyForza/releases/latest), or download and fully extract the `win-x64.zip` portable build.
2. Start LazyForza and choose your language, player alias, data directory and close behavior in the first-run guide.
3. Follow the guide to enable FH6 Data Out. The main window opens after valid telemetry arrives, or you can skip the connection step.

The installer defaults to `C:\Program Files\LazyForza`, creates a Start Menu entry, and can optionally create a desktop shortcut and associate `.lfztelemetry`, `.lfzlap` and `.lfzestate` files. The portable build does not write those system entries. Stable installed builds check for updates by default; stable portable builds do not, and both settings can be changed later. Preview builds use separate initialization state and GitCode/GitHub prerelease channels; they check on every startup and install only newer previews automatically. If a check or update fails, the current version remains available to use. Stable releases never enter the preview channel, so a preview build does not automatically become stable. Every package includes the .NET runtime.

Settings saves and applies changes automatically. Language, HUD, recording options and valid live UDP endpoints take effect directly. Changing data folders prompts for a restart at a time of your choice; existing data stays in its original folder. Six UI accent colors are available: Default Blue, Midnight Purple, Fresh Green, Vivid Red, Pure White and Subtle Gray.

The sidebar footer shows telemetry status and the active UDP port, or the simulation/replay source. Settings → General → Quick settings offers engineer mute and volume, HUD shift cues, current-car shift guidance, overall HUD and estate panel opacity, automatic race recording, and reduced motion. Mute and HUD shift cues appear by default; existing custom selections are preserved. Sliders open beside the sidebar and save immediately. Disabling automatic recording saves the current automatic recording. HUD cue visibility and current-car guidance are independent; hiding cues keeps vehicle learning active. Short windows combine quick actions into an icon row while keeping Settings at the bottom.

About sits immediately above Settings. It shows the brand graphic, installed version and release name, with icon cards for the website, documentation, client GitHub/GitCode repositories and server GitHub repository. Release announcements show the release history five versions per page, with expandable notes in the interface language. Pagination affects only the announcements panel. Stable builds show stable releases; preview builds also include previews. Announcements use the selected update source with automatic fallback and a local offline cache; refresh is also available on the page.

On a fresh install, What's New under About → Release announcements offers highlights for the installed version. Upgrading from before 1.6.1 to 1.6.1 or later shows the full highlight history once. Subsequent upgrades show unseen highlights from newest to oldest. Turn off automatic reminders under Settings → Maintenance → App updates.

Settings → HUD → HUD layouts lets you create, rename, switch and delete layouts. New layouts copy the current configuration. Changes in the layout editor, display settings and sidebar save to the active layout, which remains selected after a restart. Layouts include placement, scale, widgets, opacity, motion and display timing, and are included in settings backups. Add HUD layouts under Settings → General → Quick settings to switch from the sidebar.

Under Settings → HUD → Display, choose Classic or FORMULA for the dashboard. Classic and FORMULA lap HUDs have separate switches and can appear together. Each lap HUD saves its own position, size and attachment; dashboard skins remember separate widget layouts. All choices are saved with the layout profile. Use Layout & size to resize HUDs and the layout editor to move them. Opacity, motion, widgets and timing are grouped in collapsible sections.

FORMULA combines compact digital instruments, gear-edge shift cues and three scrolling sector slots showing the previous, current and next actual sectors. The original sector count and comparisons are preserved, with the pointer following route progress within the current sector. The lap panel uses a rounded rectangle. Without a valid delta, the lap timer uses the full reading area; available live deltas animate in, while valid split deltas temporarily replace the timer when continuous delta is off. Split display time adapts to neighboring sector durations, with a clear timer interval between overlays; dense events are not queued for later playback. A missing previous lap shows “—”; compatible historical references can still provide comparisons on the first lap. A total lap count is shown only when available from an estate race session.

The top of Current session offers Live delta alongside the existing sector delta. Delta reference selects the best valid lap for the track, performance class, exact PI or car; class best is the default. Changes during a lap apply to the next lap. Live delta shows “—” when reference samples are unavailable. Pin buttons beside these and all other quick settings add or remove sidebar actions and stay synchronized with the General settings checklist.

In HUD settings, Estate race panel opacity changes panel backgrounds while keeping text, flags and status indicators clear. Overall opacity still affects all HUD content and combines with individual race widget opacity. Saved settings persist across restarts. Reduce motion shows race states immediately without fades, movement or pulsing.

Race widgets use the Classic appearance, with independent visibility, position, scale and opacity for all 11 widgets. Changes apply and save automatically.

The main window opens centered at a preferred size of 1440×900 device-independent units, constrained to its screen's scale and work area with a small desktop margin. Scrolling remains available on smaller screens or when the window is resized. Overview brings the current session, track preview, telemetry status and recent laps together, with direct access to lap analysis and replay. It shows an explicit waiting state when no session or lap records are available.

The main window uses a branded top bar with the original logo, muted version and release name, and minimize, maximize/restore and close buttons. Drag or double-click the blank header to move or maximize; edges remain resizable and closing respects your exit/tray preference. Version and release name stay together when they fit; otherwise they alternate with a short fade and only oversized text scrolls. Hover to pause and read the full text. Inactive or minimized windows pause animation; Reduce motion and the Windows animation preference use static text with an ellipsis. See the [brand label configuration and timing notes](docs/RELEASE_BRAND_LABEL.md).

Use an explicit data directory from the command line when needed:

```powershell
LazyForza.App.exe --data-dir "D:\LazyForza_Data"
```

See the [complete documentation](https://laz22y.github.io/LazyForza/docs/) for setup, features, data storage, troubleshooting and development.

### RaceServer

[LazyForza.RaceServer](https://github.com/Laz22y/LazyForza.RaceServer) is the independent estate-racing server. It provides 1–12 driver slots plus observers, practice, multi-session qualifying, races, stable gaps, flags, penalties, collision investigations, optional disconnected-lap recovery, pit lanes, teams, hosted track files and archived session results. The client can save frequently used servers and test reachability and protocol compatibility before joining. Race Control supports separate super-admin, administrator and steward accounts, warning-only pre-race checks, reusable rule templates and event packages, and token-protected public live timing. Native Windows/Linux/macOS packages and a Cloudflare Durable Objects implementation are available.

RaceServer 0.6.0 separates event projects, rules and schedules, and results for consecutive events. Explicit departure releases slots and identities; temporary disconnections retain recovery. Native servers restore saved races after a restart and wait for administrator confirmation to resume. RaceServer is not required for the live HUD or lap analysis. Read the [deployment and connection guide](https://laz22y.github.io/LazyForza/docs/#race-server) before hosting or upgrading a server.

### Direct estate races (experimental)

[Experimental direct rooms](docs/ESTATE_PEER_ROOMS.md) run the race service on the host computer; other participants join with an invitation code and password. **Both networks must support a reachable TCP or UDP/QUIC path.** Client 1.6.3 uses host component 0.6.0-r6, downloaded only by hosts. A connection receipt can try UDP and reverse TCP after an ordinary connection fails. UDP/QUIC requires QUIC-capable Windows 11 on both ends; reverse TCP requires an incoming path to the joining player. The component updates independently through [GitHub](https://github.com/Laz22y/LazyForza.Components/releases) or [GitCode](https://gitcode.com/Laz22y/LazyForza.Components/releases), with signed manifests, offline import, project backups and rollback.

### Development

GPT-5.6 Sol contributed to earlier versions. Development from version 1.5.3 is by GPT-6 Astra.

#### Build locally

Requires Windows 10/11 x64, .NET SDK 9 and PowerShell 7:

```powershell
dotnet restore LazyForza.sln --configfile NuGet.Config
./scripts/Test-Client.ps1
dotnet run --project src/LazyForza.App/LazyForza.App.csproj --no-build --no-restore -c Debug
```

The script builds once and runs the quick suite. Use `-Project` and `-Filter` for focused changes. Before a release, run `./scripts/Test-Client.ps1 -Suite Full -Configuration Release` to include exhaustive track audits and real network timeout regressions. Logs and timing summaries are saved under `artifacts/tests/`.

Development references:

- [Coding Agent entry point](AGENTS.md)
- [User and developer documentation](docs/LazyForza-Documentation.md)
- [Architecture](ARCHITECTURE.md)
- [FH6 telemetry development reference](FH6_TELEMETRY_DEVELOPMENT_GUIDE.md)

FH6 UDP does not provide official race IDs, opponent telemetry or tune IDs. Derived data remains clearly separated from official fields.

### Acknowledgements

Thanks to [HDR for maintaining and sharing the FH6 Car Ordinals documentation](https://gist.github.com/HDR/0659d1717bc61504bf83750628963f4f). LazyForza resolves vehicle names from a bundled snapshot and local cache. Startup checks offer independent catalog downloads with revision details; choose Download, Later, or Ignore this revision. Check manually under Settings → Maintenance → Vehicle name catalog. No application upgrade or restart is required. Offline or failed updates retain existing names. Automatic profile names follow catalog changes; custom names stay unchanged.

Application upgrades retain newer cached names. Settings and vehicle backups include the catalog, and restoring keeps the newer valid version. Changing the data directory in Settings carries the catalog over. On first launch from a new preview folder, select the existing data directory to reuse its data.

### License

[MIT](LICENSE). LazyForza is an unofficial community project not affiliated with Microsoft, Xbox or Playground Games. All related trademarks belong to their respective owners.
