# Playground 官方赛事目录

LazyForza 的官方赛事轨迹来自玩家通过 FH6 官方 UDP Data Out 实际录入。程序提供内置兜底目录，支持独立在线更新。收录范围为 Playground Games 的常规正式赛事。

## 日本内置目录

- 目录版本：`2026.12.03.1`
- 官方赛事：89 条
- 轨迹点：124,044 个
- 分段：1,158 个
- 类型：公路 25、街头 16、泥地 21、越野 19、山道 5、直线 3
- 内置资源：`src/LazyForza.Storage/Assets/PlaygroundOfficialTracks.json.gz`
- 资源 SHA-256：`518D352977FE786DA0D7D18A36DB7D0C251DF85A467EB4EFABB4672D0DC9DD17`

`2026.12.03.1` 新增雪见环道赛。Playground Games 在 [Horizon Holidays 官方公告](https://forza.net/news/forza-horizon-6-series-8)中将 Yukimi Circuit 列为永久公路赛事。轨迹来自 2026-12-03 的本机 Live UDP 录入，保留原始赛道 ID、335 个轨迹点和 5 个分段。

| 中文名 | 游戏内英文名 | 分类 / 布局 | 稳定 ID |
| --- | --- | --- | --- |
| 雪见环道赛 | Yukimi Circuit | 公路 / 环道 | `efb3b191-cc05-4c12-9fc7-e957ec25479b` |

此前 88 条赛事记录保持不变。

`2026.11.03.1` 新增以下赛事，名称和分类依据 [Playground Games 的 City Life 官方公告](https://forza.net/en-GB/news/forza-horizon-6-series-7)（2026-11-02）。轨迹来自 2026-11-03 的本机 Live UDP 录入，保留原始赛道 ID、几何和分段，不包含车辆、圈记录或个人设置。

| 中文名 | 游戏内英文名 | 分类 / 布局 | 稳定 ID |
| --- | --- | --- | --- |
| 江户环道赛 | Edo Circuit | 公路 / 环道 | `a93e1034-a926-4a38-a75e-a1d9550d7d6b` |
| 首都冲锋赛 | Shuto Charge | 街头 / 定点 | `42cdb456-a1f3-4125-9b08-f1e90b004e1f` |

前一目录 `2026.08.11.1` 的 86 条赛事几何及分段保持不变。已有这两个 ID 的个人赛道在导入目录时更新为官方分类，关联圈记录继续保留。

原始名称按 `类型 | 赛道名` 解析。类型存入 `Category`，界面只显示整理后的赛道名，避免重复前缀。

## 数据保护

- 内置赛事使用 `TrackCatalogKind.PlaygroundOfficial` 标记。
- 存储层拒绝重命名或删除官方赛事；界面也不提供这两个操作。
- 圈速记录仍属于用户数据，可以继续记录、筛选和清理。
- 启动时按稳定的原始赛道 ID 幂等导入，已有圈速记录不会被删除。
- 新学习的路线使用 `TrackCatalogKind.UserCustom`，只在“用户自定义赛道”区域显示。

## 可复现导出

目录由 `tools/LazyForza.TrackCatalogTool` 从离线数据库备份中筛选 `fh6_udp_live` 数据生成：

```powershell
dotnet run --project tools\LazyForza.TrackCatalogTool -- export <lazyforza.db> src\LazyForza.Storage\Assets\PlaygroundOfficialTracks.json.gz <YYYY.MM.DD.revision>
```

生成后应执行 `verify`，并在数据库副本上执行 `install`，确认导入前后的赛道数和圈速数保持一致。

追加明确选定的官方路线时使用 `append`，它保留已有内置目录，只读取给定 ID 对应的已收录 Live 普通赛道：

```powershell
dotnet run --project tools\LazyForza.TrackCatalogTool -- append <snapshot.db> <catalog.json.gz> <YYYY.MM.DD.revision> <track-id> [track-id...]
```

## 按世界维护

每份目录只包含同一世界的官方赛道。目录和赛道的 `WorldId` 必须一致，旧目录缺省为日本。三个世界的赛道 ID 全局唯一，名称可跨世界重复，分类继续使用 `Category`。新版目录导入时按赛道 ID 保存英文名，旧库继续使用该世界内唯一的中文名查表。后续修订须保留本世界已有的全部官方路线和分段。相同的版本号可在不同世界分别使用。

| 世界 ID | 清单路径 | 清单版本 | Release 标签 |
| --- | --- | --- | --- |
| `fh6-japan` | `track-catalog/v1/manifest.json` | 1 | `official-tracks-<版本>` |
| `fh6-dlc1` | `track-catalog/v2/dlc1/manifest.json` | 2 | `official-tracks-fh6-dlc1-<版本>` |
| `fh6-dlc2` | `track-catalog/v2/dlc2/manifest.json` | 2 | `official-tracks-fh6-dlc2-<版本>` |

日本沿用原清单及下载地址，v1 中只允许日本赛道。v2 清单必须带有明确的 `worldId`，上表列出客户端支持的路径，不表示各资源已上线。`export` 和 `append` 仅用于日本。首次生成扩展世界的目录时，从已有对应世界归属的 Live 赛道创建首份快照。

```powershell
dotnet run --project tools\LazyForza.TrackCatalogTool -- create-world <snapshot.db> <fh6-dlc1|fh6-dlc2> <output.json.gz> <YYYY.MM.DD.revision> <track-id> '<English name>'
```

## 独立发布

从对应世界上一份已验证的目录追加路线，提供核对过的英文名。日本首次发布可使用内置目录作为基础。校对使用者原始数据后运行 `CatalogAudit`。

```powershell
dotnet run --project tools\LazyForza.TrackCatalogTool -- append-online <snapshot.db> <published-base.json.gz> <next.json.gz> <YYYY.MM.DD.revision> <track-id> '<English name>'
dotnet run --project tools\LazyForza.TrackCatalogTool -- prepare-release <next.json.gz> <output-directory>
```

将生成的 `PlaygroundOfficialTracks.json.gz` 上传到配套仓库 `Laz22y/LazyForza.Components` 两端与上表对应的 Release。验证两端匿名下载的大小与 SHA-256 均匹配后，再把生成的 `manifest.json` 同步到两端 `main` 的对应清单路径。已发布版本的附件保持固定，修订另用新版本号。

客户端启动时只检查已启用世界的两端清单。每个世界独立选择较新的有效版本，分别保存已应用、已忽略和待重启的版本。用户确认一次即可下载多份更新。日本缓存为 `Cache/official-tracks.zip`，两个扩展世界分别为 `Cache/official-tracks.fh6-dlc1.zip` 和 `Cache/official-tracks.fh6-dlc2.zip`，新修订原子替换对应文件。下次启动在构造圈速模块前，按世界各用一个 SQLite 事务导入赛道和英文名称并记录目录版本。下载或导入失败可继续使用已安装目录。已安装的较新目录优先于内置快照，旧客户端随程序版本读取其内置目录。
