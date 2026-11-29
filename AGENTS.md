# LazyForza 开发入口

本文面向第一次接触仓库的 Coding Agent。它提供定位与验证路径，不替代当前代码、测试和专项文档。

## 事实来源与阅读顺序

发生冲突时，按以下顺序判断当前行为：代码和项目配置 → 自动测试 → 构建、CI 与发布脚本 → 本文和 README → ADR → 历史专项资料。不要用早期 Prompt 或设计稿覆盖已经落地的实现。

收到任务后按需阅读，不要无差别加载整个 `docs`：

1. 阅读本文和任务直接涉及的源码；
2. 查找同名功能的测试，先确认边界与兼容行为；
3. 涉及整体数据流时阅读 [`ARCHITECTURE.md`](ARCHITECTURE.md)；
4. 涉及 FH6 UDP 字段时阅读 [`FH6_TELEMETRY_DEVELOPMENT_GUIDE.md`](FH6_TELEMETRY_DEVELOPMENT_GUIDE.md) 并核对当前解析器；
5. 涉及真实游戏、Overlay 或多人联机结论时阅读 [`VALIDATION_WITH_FH6.md`](VALIDATION_WITH_FH6.md)；
6. 涉及地产赛事协议或服务端行为时，同时检查 `../LazyForza.RaceServer/AGENTS.md` 和对应实现。

## 系统概览

LazyForza 是 Windows 10/11 x64 的 .NET 9 WPF 应用。它接收 FH6 官方 324 字节 UDP Data Out，也可使用确定性 Simulator 或 `.lfztelemetry` Replay。数据经解析与标准化进入单一 `TelemetryHub`，再由仪表盘、圈速分析、地产赛事、录制和 Overlay 消费。SQLite 只保存设置、元数据和派生数据；高频原始包写入版本化文件。

地产赛事是跨仓库系统：本客户端负责本机遥测、赛道几何和赛事 HUD；LazyForza.RaceServer 负责房间权威状态，并有原生 ASP.NET 和 Cloudflare Durable Objects 两套等价实现。

当前工具链以 [`global.json`](global.json)、各 `.csproj` 和 [`Directory.Build.props`](Directory.Build.props) 为准：.NET SDK 9.0.316、C# latest、nullable、warnings-as-errors、MSTest。主 UI 与 Overlay 均为 WPF；不要依据历史资料改成 WinUI，也不要自行升级目标框架。

## 项目边界

| 项目/目录 | 当前职责 | 不应放入 |
| --- | --- | --- |
| `LazyForza.Domain` | 不可变领域记录和跨核心层的数据形状 | WPF、socket、SQLite |
| `LazyForza.Telemetry` | 官方包解析、UDP、Simulator、流状态、录制/回放、`TelemetryHub` | 赛事或 UI 业务规则 |
| `LazyForza.Analysis` | 换挡、路线投影、赛道识别、分段与纯算法 | 窗口、数据库访问 |
| `LazyForza.Storage` | `winsqlite3` 薄封装、迁移、仓储、备份和交换文件 | 高频逐帧写入、UI |
| `LazyForza.Modules.Abstractions` | 模块生命周期、遥测订阅和 HUD contribution 契约 | 具体模块行为 |
| `LazyForza.Modules.Dashboard` | 仪表盘状态与车辆学习编排 | WPF 窗口实现 |
| `LazyForza.Modules.LapAnalysis` | 普通赛道与圈状态、分析数据编排 | 第二套 UDP 接收器 |
| `LazyForza.Modules.EstateRace` | 地产几何、计时、维修区、赛事网络客户端和生成的协议模型 | 服务端权威排名/处罚 |
| `LazyForza.EstatePeer` | 无发现／中继服务的直连邀请和回执、证书固定、UDP／QUIC 通路、组件安装与本机管道 | ASP.NET 或权威赛事规则 |
| `LazyForza.EstatePeer.Host` | 可选房主进程、固定版本 RaceServer Core 与本机 Web 总控的适配、加密恢复状态 | 主客户端必需运行时依赖、第二份手写赛事规则 |
| `LazyForza.Overlay` | WPF HUD、布局持久化映射、Win32 无焦点/穿透行为 | UDP 解析、赛事计算 |
| `LazyForza.Update` | 更新检查、下载与包完整性验证 | 主窗口业务 |
| `LazyForza.Maps` | 地图坐标、区域多边形与选区、赛道轨迹投影、原生像素视野、分块地图包与位置状态 | WPF、socket、游戏进程访问 |
| `LazyForza.Maps.Wpf` | 分块地图、区域与赛道覆盖层渲染、共享解码缓存和地图 Overlay | 遥测接收、地图采集或压缩制作 |
| `LazyForza.App` | WPF 主壳、页面、设置、模块装配和进程生命周期 | 可复用纯算法 |
| `tests/*` | 按层测试与跨模块回归 | 真实 FH6 结论 |
| `tools/*` | 赛道目录、性能与地产诊断工具 | 运行时产品依赖 |
| `scripts/*` | 版本、预览、正式发行与发布自动化 | 用户运行时数据 |

依赖应由外向内：`App`/`Overlay`/具体模块可以依赖契约和核心层；`Domain`、`Telemetry`、`Analysis` 不得反向依赖 WPF。模块通过 `BuiltInModuleCatalog` 编译期注册，不执行未知插件 DLL。

## 不变量

- 只使用 FH6 官方 UDP 和用户主动导入的数据；禁止读取游戏内存、注入 DLL 或修改游戏进程。
- FH6 未提供的赛事 ID、对手遥测、轮胎位置、车辆尺寸、调校 ID 等不得伪造成官方字段。算法推导必须保持可辨识的 LazyForza 语义。
- 包长固定为 324 字节；命名字段只到偏移 322，字节 323 保留且没有业务语义。修改字段必须保留原始值、标准化值和来源边界。
- `TelemetryHub` 是运行时唯一遥测源。订阅通道有界并采用 latest-wins/`DropOldest`；慢 UI 或网络消费者不得反压 UDP 接收，也不要另建平行接收器。
- 模块启停必须幂等，停止时取消自身任务、释放订阅并移除 HUD contribution。主壳和诊断不依赖业务模块保持开启。
- 当前数据库 `SchemaVersion` 为 17。结构变更必须追加迁移并覆盖旧库升级、读写、事务、备份/恢复；禁止重建或静默丢弃用户数据库。
- `.lfztelemetry` 原始容器、单圈导出容器和圈速分析交换文件均有独立版本。读取旧文件的兼容路径不能因新增字段失效。
- HUD 是状态快照的渲染层。业务算法不读取平滑后的显示值，模块不直接控制 Overlay 窗口。
- 自动测试、Simulator、Replay、离屏截图和本地服务均不能写成“真实 FH6 已验证”。实机证据只在 `VALIDATION_WITH_FH6.md` 中记录。

## 修改影响地图

| 修改类型 | 至少检查 |
| --- | --- |
| FH6 UDP 字段或标准化 | `Telemetry/ForzaPacketParser*`、原始/标准化模型、录制/回放兼容、`PacketParserTests`、`StreamAndReplayTests`、遥测指南 |
| 遥测分发、断流或性能 | `TelemetryHub`、订阅者生命周期、录制和三类模块、流统计测试；确认慢消费者不反压接收 |
| 原始 UDP 转发与端口设置 | `TelemetryForwardingTests`、`TelemetryForwardingSettingsTests`、初始化与设置接线；用 TelemetryProbe 经实际 Live 客户端验证字节完整性。5200–5300 仅提示，可关闭；转发只允许 Live 原始包，本机监听端口回环仍拒绝 |
| 换挡或车辆识别 | `Analysis`、Dashboard 学习编排、车辆指纹与 Storage、相应 Analysis/Storage/Integration 测试 |
| 普通赛道、计圈或 Delta | `Analysis`、`Modules.LapAnalysis`、Storage 的路线/圈/分段、Lap HUD、赛道与圈速测试、Replay 回归 |
| 地产录入、几何、维修区或切弯 | `Modules.EstateRace` 的模型/状态机/几何、`App/MainWindow.EstateRace*`、Storage 迁移/导入导出、Estate 集成测试；改变赛事含义时再同步服务端 |
| 地产赛事网络协议 | RaceServer 的 `protocol/race-protocol.schema.json`、三端生成文件、客户端 `EstateRaceWireProtocol.cs` 辅助逻辑、双权威核心/路由和双端测试 |
| 数据库结构或持久化 | `LazyForzaStore.CurrentSchemaVersion`、顺序迁移、所有读写路径、备份/恢复、交换文件、`StorageTests` 和相关集成测试 |
| WPF 主界面或设置 | `App` 的 XAML/代码后置/本地化与设置持久化、Windows build、实际窗口尺寸和中英文切换人工检查 |
| Overlay 布局或动画 | `Overlay` 状态/布局/Win32 互操作、App 布局编辑器、持久化兼容、`ModuleAndOverlayTests`、多 DPI/焦点/穿透人工验证 |
| 自动更新或打包 | `LazyForza.Update`、App 更新接线、`UpdatePipelineTests`、`scripts`、包内相对路径和旧版升级路径 |
| 正式版本号或公开功能 | 项目版本、README、完整文档、官网、RaceServer 兼容说明；仅在用户明确要求时发行 |

先从测试定位行为：遥测看 `tests/LazyForza.Telemetry.Tests`；纯算法看 `LazyForza.Analysis.Tests`；迁移/备份看 `LazyForza.Storage.Tests`；模块接线、Overlay、更新和地产赛事看 `LazyForza.IntegrationTests`。修复回归时优先添加能在旧实现失败的最小测试。

## 跨仓库契约

地产赛事协议由 RaceServer 仓库中的单一 Schema 生成：

- 唯一源：`../LazyForza.RaceServer/protocol/race-protocol.schema.json`；
- 客户端产物：`src/LazyForza.Modules.EstateRace/EstateRaceProtocol.g.cs`；
- 原生服务端产物：`../LazyForza.RaceServer/src/LazyForza.RaceServer.Protocol/RaceProtocolModels.g.cs`；
- Cloudflare 产物：`../LazyForza.RaceServer/cloudflare/src/protocol.generated.ts`。

不要手工修改生成文件。协议辅助逻辑仍分别位于客户端 `EstateRaceWireProtocol.cs`、原生 `RaceProtocolJson.cs`/`RaceProtocolValidation.cs` 和 Cloudflare `protocol.ts`。在两个仓库并列存在的开发环境中，从 RaceServer 根目录运行 `node scripts/generate-protocol.mjs`，会同时更新三端产物；客户端独立构建使用已提交的生成文件，不依赖 RaceServer 或 Node.js。

它们使用协议 v2、camelCase JSON 和字符串枚举，单条消息上限为 64 KiB。新增或改变 message type、DTO 字段、枚举、默认值、可空性或错误语义时，必须：

1. 明确旧客户端/旧服务端读取新消息的行为；优先使用可选字段保持兼容；
2. 修改单一 Schema 并重新生成三端模型；
3. 同步 `.NET RaceCoordinator` 与 `cloudflare/src/race-core.ts` 的权威行为；
4. 同步 ASP.NET 路由/WebSocket 与 `cloudflare/src/index.ts`；
5. 补客户端网络流测试、RaceServer MSTest 和 Cloudflare Vitest；
6. 若 Web 总控暴露该能力，只修改原生 `wwwroot`，由 RaceServer 构建生成 `cloudflare/public`。

遥测位置是客户端报告，圈数、排名、旗语、处罚和阶段结果由服务端权威状态决定。圈完成和维修完成使用独立事件与确认，不能降级为 latest-wins 遥测字段。

## 构建与验证

在仓库根目录使用 PowerShell 7。首次或依赖变化时：

```powershell
dotnet restore LazyForza.sln --configfile NuGet.Config
```

日常先选择受影响的测试项目和用例；需要较广覆盖时使用快速检查：

```powershell
./scripts/Test-Client.ps1
./scripts/Test-Client.ps1 -Project Integration -Filter 'FullyQualifiedName~AboutPageTests|FullyQualifiedName~ReleaseHistoryTests'
```

脚本默认 `Quick`，构建一次后运行测试，仅排除标记 `Extended` 的全赛道穷举和真实网络超时回归。`-Project` 可选 `Analysis`、`Telemetry`、`Storage`、`Integration`、`EstatePeer`、`MapCapture`、`MapVerify`；`-NoBuild` 仅用于对应配置已完成构建的情况。每次运行的日志、TRX、用例数与最慢用例摘要保存在 `artifacts/tests/` 的独立目录。

完整检查与扩展检查：

```powershell
./scripts/Test-Client.ps1 -Suite Full -Configuration Release
./scripts/Test-Client.ps1 -Suite Extended -NoBuild -Configuration Release
```

修改赛道识别或官方目录时，必须包含 `CatalogAudit`；修改直连握手、回执或重试时，必须包含 `PeerRetryTests` 和 `PeerNatPathTests`，其中 NAT 映射切换需要真实等待的用例也归入 `Extended`，可使用 `-Suite Full` 配合项目和过滤器执行。发布前运行完整检查；现有发布脚本仍直接执行全套 `dotnet test`，不排除扩展用例。快速检查不能写成完整测试通过。

当前客户端仓库的 GitHub Actions 只部署 `website/**` Pages，不执行客户端 build/test；本地通过是客户端改动的必要证据，不能把 Pages 工作流成功当作应用验证。

纯逻辑小改运行对应测试项目或过滤器，交付前按影响面决定是否补全套。简单文案、间距和样式调整优先复用现有验证；新增测试应覆盖独立行为或回归风险，避免逐项复述实现。通过后不重复执行同一检查，除非有新修改、失败或尚未验证的风险。测试时优先推进模拟时间或使用已有的等待注入点；只在验证真实计时与系统网络行为时等待实际时间，不缩短产品超时来提速。Release/性能相关改动使用 Release 构建；热路径门禁为：

```powershell
dotnet run --project tools/LazyForza.Performance/LazyForza.Performance.csproj -c Release
```

验证层级：

| 改动 | 自动检查 | 仍需人工/实机 |
| --- | --- | --- |
| Domain/Analysis 纯逻辑 | 定向测试，必要时全套 build/test | 通常无 |
| Storage/格式 | 迁移、往返、旧文件、备份测试 | 对重要用户数据做非破坏性抽样 |
| WPF 页面 | Windows build + 相关集成测试 | 实际窗口尺寸、滚动、触控、中英文与主题 |
| Overlay | 状态/布局/互操作测试 + Windows build | FH6 叠加、混合 DPI、多屏、置顶、焦点、鼠标穿透 |
| UDP/计圈/地产算法 | Simulator/Replay 与回归测试 | 真实 FH6 数据流、暂停/倒带/重置和赛道场景 |
| 地产网络 | 客户端集成测试 + RaceServer 双实现测试 | 真实多机、弱网、公网 WebSocket、防火墙和长赛程 |

运行应用：

```powershell
dotnet run --project src/LazyForza.App/LazyForza.App.csproj --no-build --no-restore -c Debug
dotnet run --project src/LazyForza.App/LazyForza.App.csproj -- --demo
dotnet run --project src/LazyForza.App/LazyForza.App.csproj -- --replay "C:\path\session.lfztelemetry"
```

Demo、Replay 和 `docs/qa` 的截图只证明确定性数据下的界面，不证明实时 FH6 行为。需要实机的结果写入 `VALIDATION_WITH_FH6.md`，注明设备、游戏场景、数据来源和观察范围。

FH6 实机探测由用户操作并录屏提供，Agent 离线分析录屏和采集文件，不调用电脑控制代理。需要补充证据时，说明所需场景和录制范围。

## 数据、Git 与交付

- 数据目录由首次初始化选择；便携版的初始化状态随程序目录保存，安装版状态保存在当前用户目录。`--data-dir` 仅作为开发/QA 显式覆盖。不得把数据库、录制、日志、设置或备份打进源码提交/发行包。
- 保留工作树中不属于当前任务的修改。不要用重置、覆盖或大范围格式化处理它们。
- 普通开发不生成发行、不推送。开发预览使用 `scripts/New-DevPreview.ps1`；便携版必须通过首次初始化选择数据目录，不再附带强制隔离数据的启动脚本。预览包使用独立初始化状态和 GitCode/GitHub 预发布更新通道，每次启动强制检查并只自动安装更高预览版；正式版不参与预览通道，预览包不会自动转为正式版。正式版仍使用原有稳定版更新流和独立来源设置。
- 开发版变更版本号时，不得沿用上一版本的版本名称；用户未指定该版本名称时留空。名称必须按完整版本号绑定，检查中英文构建元数据以及标题栏、关于页的显示；该约定只记入 Agent 开发文档，不写入产品更新日志。
- 只有用户明确要求分发预览版时才运行 `scripts/Publish-Preview.ps1`。该脚本创建 GitHub Prerelease、GitCode 预发布和预览便携包，不更新正式版下载入口或稳定版版本号；源码和标签只推送 GitHub，GitCode 仅上传 Release 资产。
- 正式发行只在用户明确要求时执行，优先使用 `scripts/Publish-Release.ps1`。从 1.5.0 起，发布时分别提供中文与英文更新说明；发布页显示完整双语正文，新客户端按当前界面语言显示对应部分。版本更新同时核对 README、用户/开发文档、官网和 RaceServer 兼容说明。
- 发行说明以同一发布序列的上一已发行版本为基线：预览版对比上一预览版（如 `1.5.3-alpha-3` 对比 `1.5.3-alpha-2`），正式版对比上一正式版（如 `1.5.3` 对比 `1.5.2`）。核对标签间的最终代码差异和上一版说明，按功能归属组织新增、改进与修复；开发途中已撤回的方案不列为新功能。
- 每次准备正式版或预览版时，检查应用内「新功能」弹窗。当前版本有值得用户发现、开启或配置的功能时，按完整版本号补齐双语亮点和直达操作，检查同一版本序列的新增范围。无合适条目的版本可以留空。维护与验收步骤见[新功能弹窗维护](docs/development/WHATS_NEW.md)。
- 发行说明面向用户，直接写变化及使用效果；测试、构建、内部重构和交付过程放在开发记录中。文档与网页直接说明数据来源、支持范围和操作方法，保留必要的兼容与预测说明，避免反复辩解、空泛承诺或提前回应假想质疑。
- 开发流程优化、测试与打包流程调整、文档维护等内部改动，不写入面向用户的更新日志或产品介绍；可以记录在提交说明、开发记录和面向 Agent 的开发约定或交接文档中。用户文档仍应随实际产品行为更新。

## 文档状态

- 现行入口：本文、当前代码/测试、`ARCHITECTURE.md`、README。
- 季节赛数据由双语目录驱动。更新新系列、核对积分和路线、同步 GitCode／GitHub 以及验证回退的方法见[季节赛目录维护](docs/development/SEASONAL_CATALOG.md)。
- 领域事实：`FH6_TELEMETRY_DEVELOPMENT_GUIDE.md`；协议事实最终仍以官方 FH6 文档和当前解析器为准。
- 实机证据：`VALIDATION_WITH_FH6.md`。
- 专项现行说明：`docs/ESTATE_RACE_PIT_STRATEGY.md`、`docs/ESTATE_COORDINATE_VALIDATION.md`、Playground 赛道目录与 QA 说明；使用前仍需核对对应代码日期。
- 直连设计与交接：[地产赛事直连连通性改进计划](docs/development/ESTATE_PEER_CONNECTIVITY_PLAN.md)，包含本轮实现、自动验证和仍待多机实测的边界；以源码和测试为准。
- 遥测开发工具：[TelemetryProbe](tools/LazyForza.TelemetryProbe/README.md)，独立发包／收包／转发校验；自身回环不能作为客户端原始遥测转发的验收。
- 地图采集工具：[MapCapture](tools/LazyForza.MapCapture/README.md)，独立 WPF 工具与 `tests/LazyForza.MapCapture.Tests`。支持范围确认、采集续作、坐标标定和输出校验；主客户端不依赖它。保护已有任务与采样证据，模拟检查不能作为 FH6 实测结论。
- 历史资料：`LAZYFORZA_AGENT_PROMPT_PACK.md`、`prompts/*`、`docs/ESTATE_CIRCUIT_PHASE1.md` 和早期仪表盘设计/生成提示。它们解释设计来源，不是当前实施指令。
- 地图验证工具：[MapVerify](tools/LazyForza.MapVerify/README.md)，复用地图组件浏览地图、区域和官方赛道，支持实时定位。组件接口见 `ARCHITECTURE.md`，实机证据见 `VALIDATION_WITH_FH6.md`；定向检查为 `scripts/Test-Client.ps1 -Project MapVerify -Configuration Release`。主程序使用方法见 [地图说明](docs/MAPS.md)。
- ADR 记录当时决策背景；当前目标框架和依赖以项目文件为准。

文档与行为一起改变。不要在公共文档写入临时对话要求、内部推理或未落地计划；只记录当前可由仓库验证的事实、必要兼容规则和验证边界。

## 完成检查

交付具体改动前确认：修改位于正确层；协议 Schema、生成产物与跨仓库实现已同步；旧数据库/文件/协议兼容已处理；回归测试覆盖根因；执行了与风险匹配的 build/test；人工或实机未验证的部分已明确说明；相关现行文档没有继续描述旧行为。
