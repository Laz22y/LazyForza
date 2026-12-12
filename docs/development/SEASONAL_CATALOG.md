# 季节赛目录维护

主窗口首次进入季节赛或首次处理赛后识别时调用 `ISeasonalCatalogSource.LoadAsync(CancellationToken)`，同一窗口复用结果。提供方返回一个完整的 `SeasonalCatalog`。读取字节流的统一入口是 `SeasonalCatalog.Read(Stream)`。[源码](../../src/LazyForza.App/Seasonal/SeasonalCatalogSource.cs)

有效的 `Seasonal/catalog.json` 本地覆盖优先，应用保留原文件。正常遥测模式依次尝试 GitCode 和 GitHub，验证通过后原子替换 `Seasonal/catalog-cache.json`。近六小时的有效缓存直接使用，刷新失败时沿用缓存，无缓存时使用内置快照。模拟和回放读取本地覆盖或内置快照。重启后重新选择数据源，单位偏好保存在 `seasonal.units`。

## 每期更新

1. 从官方表获取新系列四季的活动、车辆要求、路线、奖励和日期。逐项核对分值和奖励门槛。活动表缺失的分值使用官方积分表或可核对的游戏截图补齐。保留来源链接，等所需字段齐全后再发布。[Forza 官方季节赛表](https://forza.net/fh6playlists)
2. 在 `catalog.json` 末尾追加完整系列，保留旧系列、活动 ID 与用于识别的英文名称。用官方时区填写四周起止时间，按解锁顺序填七项每日挑战。逐条对齐简中路线名称，保留英文路线顺序和特技目标的原单位。[目录](../../src/LazyForza.App/Seasonal/catalog.json) · [官方赛道库](../PLAYGROUND_OFFICIAL_TRACK_CATALOG.md)
3. 按来源核对四周总分和系列总分，在 `SeasonalCatalogTests.BundledPointsMatchWeeklyAndSeriesTotals` 增加一行。运行 `./scripts/Test-Client.ps1 -Project Integration -Configuration Release -Filter 'FullyQualifiedName~SeasonalCatalogTests'`。有封面时按下文准备资源，运行 `./scripts/Sync-SeasonalCatalog.ps1 -ValidateOnly` 检查本地数据。在隔离数据目录检查新系列首日、最后一日、历史切换和每月劲敌分摊。
4. 获得数据发布授权后，在 PowerShell 7 使用有权限的 GitHub CLI 登录和 GitCode 写入凭据。通过进程环境变量 `LAZYFORZA_GITCODE_TOKEN` 安全传入 GitCode 凭据，运行 `./scripts/Sync-SeasonalCatalog.ps1 -Publish`。脚本先同步并验证两个镜像的封面，再更新 `seasonal/v1/catalog.json`。内容相同的文件会跳过写入。
5. 运行 `./scripts/Sync-SeasonalCatalog.ps1`，确认目录和封面在两个镜像的匿名读取结果均与本地文件 SHA-256 相同。若一个镜像失败，修复后重跑。回退修订时，合入当前完整目录以保留系列覆盖和既有活动 ID，保留旧封面文件供缓存中的旧目录继续使用，再同步两端。新版客户端发行时继续内置最新活动快照。

两端 Contents API 返回 Base64 内容和字节数。同步脚本将单份目录限制为 1 MiB，以保持 GitHub 内联响应和旧客户端兼容。客户端目录读取上限仍为 8 MiB，并拒绝缺少已知历史或缩短覆盖期的线上目录。用户完成记录留在本地数据库。[GitCode 接口](https://api.gitcode.com/api/v5/repos/Laz22y/LazyForza.Components/contents/seasonal/v1/catalog.json?ref=main) · [GitHub Contents API](https://docs.github.com/en/rest/repos/contents?apiVersion=2022-11-28#get-repository-content)

## 系列封面

从对应的官方系列公告取图，保存为 `datasets/seasonal/covers/Sxx.jpg`。使用 768 × 432 的 JPEG，单图上限为 256 KiB。用 `Get-FileHash -Algorithm SHA256` 计算文件散列，将其填入对应系列的 `coverSha256`。同步脚本根据系列编号和散列生成镜像路径 `seasonal/v1/covers/Sxx-<sha256>.jpg`。替换封面会生成新路径，已缓存的旧目录仍可读取它引用的版本。S01 使用 Furai 公告主图，S02–S08 使用各自的系列主视觉。[S01 官方公告](https://forza.net/news/forza-horizon-6-series-1) · [S07 官方公告](https://forza.net/news/forza-horizon-6-series-7)

新版客户端打开季节赛页或系列切换器时按需读取封面。Live 模式先读数据目录 `Seasonal/covers/Sxx.jpg`，再依次尝试 GitCode 和 GitHub。图片通过散列、格式和尺寸校验后原子写入缓存。离线、Simulator 和 Replay 使用与当前目录散列匹配的本地图片。缺图、无引用、镜像失败或校验失败时显示渐变占位，活动与本地积分继续可用。独立预览工具从数据集复制本地测试图片。客户端包体保留目录快照与封面引用，封面图片作为季节赛更新文件分发。

目录格式仍为 v1。正式 1.6.1 会忽略可选的 `coverSha256`，继续使用同一路径加载活动。支持封面显示需使用新版客户端。

## JSON v1

以[随程序分发的完整目录](../../src/LazyForza.App/Seasonal/catalog.json)作为可直接运行的样本。字段使用 camelCase。

| 层级 | 内容 |
| --- | --- |
| 根对象 | `schemaVersion` 当前为整数 1。`series` 至少包含一个系列。 |
| 系列 | `number` 为唯一正整数，可不连续。`name` 为名称，可选 `englishName` 和封面散列 `coverSha256`。`shared` 保存系列奖励、每月劲敌、徽章等。`seasons` 按夏、秋、冬、春排列。 |
| 季节 | `start`、`end` 为带明确时区偏移或 Z 的 ISO 8601 时间戳，生效区间包含开始、不含结束。系列内四季首尾相接，各系列之间可有空档。`events` 可为空数组。 |
| 活动 | 必填 `type`、`name`。`type` 沿用官方表格分类，如 `Championship`、`Daily Challenge`。`requirement`、`reward` 为显示文字。 |
| 数值与图标 | 计分活动必须提供正整数 `points`，赛季和系列奖励必须提供正整数 `threshold`。每月劲敌仅列在 `shared`，四季共用同一条完成记录。`points` 写整个系列的分值，由客户端均分到四季。徽章、社区赠礼和历史奖励无需活动积分。`rewardKind` 支持 `car`、`cr`、`shirt`、`emote`、`horn`、`badge`、`wheel` 和通用 `info`。 |
| 赛事与特技 | `raceType` 取公路、街头、泥地、越野、山道、直线，对应卡片配色。`routes` 保留来源表格的排列供页面展示。`restriction` 为限制条件。`target` 保留原始目标和单位，如 `128.0 mph`。 |
| 翻译与章节 | `sourceRequirement` 保留官方要求原文，供英文显示和单位换算使用。`englishName`、`englishReward`、`englishRestriction`、`englishRoutes`、`englishChapters` 保存对应英文。中英文限制条件相同时可省略 `englishRestriction`。路线及章节的双语数组应逐项对应。`chapters` 可只收录已知章节摘要。 |

锦标赛可提供 `worldId` 和 `routeIds`。缺少 `worldId` 时按日本处理。`routeIds` 必须与 `routes` 逐项对应，使用非空且不重复的赛道 GUID。提供 ID 后按 ID 匹配，缺少该字段的旧活动继续按同一世界内的路线名匹配。连续场次不能跨世界累计。

填写 `routes` 时使用相应世界 Playground 官方赛道库的简中名称，同一位置的 `englishRoutes` 保留英文原名。每日挑战按官方解锁顺序填写。页面从季节开始时间起逐日解锁，每项显示七天有效期，始终归属原季节。已知数据范围外，页面选取最近已开始的季节；早于首期时显示首季。

活动可提供长期稳定的 `activityId`。ID 在同一系列的同一季节或共享区内唯一。旧目录使用活动分类及英文名生成记录键，缺少英文名时使用主名称。更正译文时保留现有 ID 或用于识别的原有英文名。用户完成记录按系列保存在现有设置表的 `seasonal.progress.<number>` 键内，批量保存以一个系列为单位。

赛后识别使用 Live 圈速分析已结算的 Playground 官方路线。环道的有效过线与紧接的会话结束可共同提供完赛证据。点到点以及环道也可使用最后一圈的官方结果或经过终点轨迹验证的补记。比赛开始、结束和处理弹窗时都须落在同一生效季节，弹窗随季节结束关闭。

匹配使用实际完成的不同路线及场间状态，官网表格的排列用于展示。单人可在回到自由驾驶时换车，重复跑同一路线只计一次，集齐三条后询问。终极考验及合作锦标赛按连续开赛跟踪，车型编号与 PI 必须一致。仅在第一场直接接到第二场、第二场完赛后返回自由驾驶时允许两场询问。两条路线同时符合多个活动时，保留手动标记入口。连续打到第三场时，等第三场返回自由驾驶再询问。用户确认后保存，与季节赛页面共用记录。

官方路线完赛时保留该场的轻量计时，即使直接进入下一场也可供锦标赛确认使用。匹配成功后按实际完成顺序保存路线索引和对应计时，显示名称使用目录中的当前语言。独立摘要仍要求回到自由驾驶。关闭摘要时确认卡只列路线，缺少有效计时不影响原有匹配条件。

EventLab 玩家自制锦标赛沿用官方表的 `EventLab` 类型，保留积分和手动标记。活动描述可写蓝图名、作者和分享代码，活动的 `routes` 留空。正式版只将具备三条分站的 `Championship` 和 `Horizon Life - The Trial` 纳入赛后识别。

## S08 与 S09

2026 年 12 月 5 日的官方活动表提供 S08 的 90 条和 S09 的 88 条记录。S08 的夏、秋、冬、春分别为 58、53、55、53 分，与[游戏奖励卡](https://forza.labsgg.com/series/details#summer-2026-12-03)相符。12 月 12 日复核 [PG 活动表](https://forza.net/fh6playlists)后，S08 夏季第七项每日挑战更正为「劲敌 / Rivals」，要求为「击败 1 辆劲敌幽灵车 / Beat a Rival's Ghost」。保留已上线的 `daily-7-skill-chain`，以沿用原完成记录。

S09 起于北京时间 2026 年 12 月 31 日 22:30，计划覆盖至 2027 年 1 月 28 日 22:30。官方表未提供逐项分值，S09 按历期同类活动分值和每月劲敌规则暂计 55、53、55、55 分，逐周开放后可复核。

季节赛目录不收录常驻宝藏车（`Treasure Car`）。根据 [PG 系列公告](https://forza.net/news/forza-horizon-6-series-8)和[更新说明](https://support.forza.net/hc/en-us/articles/58083061190419-FH6-Release-Notes-November-30-2026)，1964 Datsun Baby 属于传奇岛常驻内容。S09 目录排除该车后共 87 条记录，保留秋季和冬季各 3 分的寻宝挑战（`Treasure Hunt`）。

官方表同时列出累计 1,600 分解锁的 1968 Renault 4L Export。它属于跨系列历史奖励，在线 S08 普通活动目录共收录 89 条记录。

## S01–S07 积分来源

内置目录覆盖 S01–S09，共 792 条记录。其中 S01–S07 占 616 条，S08 占 89 条，S09 占 87 条。活动、门槛、车型和路线以 Forza 官网为底稿。官网总表缺少的逐活动积分按照各周实机记录补齐，并核对每季和整个系列的可得总分。简中活动文本根据英文整理，原始量值有疑义时保留来源单位。[官方活动表](https://forza.net/fh6playlists) · [S07 春季官方积分表](https://cdn.forza.net/strapi-uploads/assets/FH_6_S07_Festival_Playlist_Spring_1920x1080_83c6c81cf4.png)

| 系列 | 夏季 | 秋季 | 冬季 | 春季 |
| --- | --- | --- | --- | --- |
| S01 | [夏](https://www.reddit.com/r/forza/comments/1tjpqfe/fh6_summer_information_thread_series_1/) | [秋](https://www.reddit.com/r/forza/comments/1tq82sn/fh6_autumn_information_thread_series_1/) | [冬](https://www.reddit.com/r/forza/comments/1twtlsa/fh6_winter_information_thread_series_1/) | [春](https://www.reddit.com/r/forza/comments/1u33h19/fh6_spring_information_thread_series_1/) |
| S02 | [夏](https://www.reddit.com/r/forza/comments/1u999zh/fh6_summer_information_thread_series_2/) | [秋](https://www.reddit.com/r/forza/comments/1ufexq5/fh6_autumn_information_thread_series_2/) | [冬](https://www.reddit.com/r/forza/comments/1uln8z3/fh6_winter_information_thread_series_2/) | [春](https://www.reddit.com/r/forza/comments/1urupdr/fh6_spring_information_thread_series_2/) |
| S03 | [夏](https://www.reddit.com/r/forza/comments/1uy8nse/fh6_summer_information_thread_series_3/) | [秋](https://www.reddit.com/r/forza/comments/1v4jg6w/fh6_autumn_information_thread_series_3/) | [冬](https://www.reddit.com/r/forza/comments/1vazkqv/fh6_winter_information_thread_series_3/) | [春](https://www.reddit.com/r/forza/comments/1vh9nn7/fh6_spring_information_thread_series_3/) |
| S04 | [夏](https://www.reddit.com/r/forza/comments/1vnfrtd/fh6_summer_information_thread_series_4/) | [秋](https://www.reddit.com/r/forza/comments/1vtmzy4/fh6_autumn_information_thread_series_4/) | [冬](https://www.reddit.com/r/forza/comments/1vzy764/fh6_winter_information_thread_series_4/) | [春](https://www.reddit.com/r/forza/comments/1w6a0c8/fh6_spring_information_thread_series_4/) |
| S05 | [夏](https://www.reddit.com/r/forza/comments/1wcqf8s/fh6_summer_information_thread_series_5/) | [秋](https://www.reddit.com/r/forza/comments/1wiwssd/fh6_autumn_information_thread_series_5/) | [冬](https://www.reddit.com/r/forza/comments/1wp7bpn/fh6_winter_information_thread_series_5/) | [春](https://www.reddit.com/r/forza/comments/1wv3l9z/fh6_spring_information_thread_series_5/) |
| S06 | [夏](https://www.reddit.com/r/forza/comments/1x0vf1q/fh6_summer_information_thread_series_6/) | [秋](https://www.reddit.com/r/forza/comments/1x6rf73/fh6_autumn_information_thread_series_6/) | [冬](https://www.reddit.com/r/forza/comments/1xcm2gy/fh6_winter_information_thread_series_6/) | [春](https://www.reddit.com/r/forza/comments/1xio2fd/fh6_spring_information_thread_series_6/) |
| S07 | [夏](https://www.reddit.com/r/forza/comments/1xonahi/fh6_summer_information_thread_series_7/) | [秋](https://www.reddit.com/r/forza/comments/1xugrps/fh6_autumn_information_thread_series_7/) | [冬](https://www.reddit.com/r/forza/comments/1y0dt7w/fh6_winter_information_thread_series_7/) | [春](https://www.reddit.com/r/forza/comments/1y651qt/fh6_spring_information_thread_series_7/) |

S01 秋季 Highway Jump 和 S02 秋季 Mt. Fuji View 均为 2 分，单项以实机攻略及周总分交叉核对。官网总表漏列的 S03 秋季第七项每日挑战按 7 月 29 日实机记录补入。[S01 秋季实机攻略](https://lights-to-flag.com/fh6-series1-autumn-20260528/) · [S02 秋季实机攻略](https://lights-to-flag.com/fh6-series-2-autumn-playlist-20260625/) · [7 月 29 日实机攻略](https://forzafactory.com/festival_playlists/forza-horizon-6-rushing-to-the-finish-rush-event-guide/) · [S03 秋季实机攻略](https://lights-to-flag.com/fh6-series-3-autumn-playlist-20260723/)

## 验证

`SeasonalCatalogTests` 通过主程序程序集验证内置资源、外部快照、日期边界及回退。独立项目 `tests/LazyForza.SeasonalPreview.Tests` 验证同一份 WPF 页面源码的跨周切换、历史浏览、单位切换及动效状态。
