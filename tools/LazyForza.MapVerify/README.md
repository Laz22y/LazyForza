# 地图验证工具

独立的 Windows 10/11 x64 / .NET 9 工具，可浏览地图、显示实时车辆位置、查看区域与官方赛道，并制作地图资源。主程序地图使用方法见[地图说明](../../docs/MAPS.md)。

## 启动与打开

在仓库根目录使用 PowerShell 7：

```powershell
./scripts/Start-MapVerify.ps1
# 已完成对应构建时：
./scripts/Start-MapVerify.ps1 -NoBuild
```

工具恢复上次使用的地图和显示方案。「选择地图」支持：

| 文件 | 用途 |
| --- | --- |
| `.lfzmap` | 浏览地图与显示覆盖层；包内已包含图片和坐标 |
| `map.json` 与同目录的 `map.png` | 浏览原图，制作道路图或压缩地图包 |

## 浏览与图层

顶部「显示方案」切换可用底图，保留视野与选择。地图北向上；滚轮缩放，按住左键拖动，「整图」恢复总览。「跟随车辆」与定位按钮用于实时位置，「显示标定点」用于核对地图坐标。

左侧可独立开关区域和官方赛道。日本地图提供 10 个近似区域及 88 条官方赛事，赛道按公路、街头、泥地、越野、山道和直线分类显示。

点击区域或选择下拉项可高亮对应范围；选择赛道可查看其路线。选择不自动移动地图，使用「定位区域」或「定位赛道」调整视野。区域与赛道独立选择并自动保存。浏览已有地图与路线无需实时遥测。

## 实时位置

开启 FH6 Data Out，将目标端口设为工具使用的端口。若同时运行主客户端，可让主客户端监听游戏，再将原始遥测转发至工具；每个端口只由一个程序监听。

地图使用世界 X/Z 定位，Y 显示为高度。不同底图共用同一映射。菜单、暂停或断流时保留最后有效位置；「冻结位置」固定标记，取消后继续更新。

工具提供独立的地图 Overlay，可按需开启鼠标穿透。该窗口属于 MapVerify，不是主客户端地图功能。设置保存在工具的 `settings.json`；「保存当前位置」将检查结果写入 `coordinate-checks.jsonl`。

## 地图资源制作

打开带原图的 `map.json` 后，在「画质与体积」页制作压缩对比包或道路图。可并排查看原图与选定方案，切换样本位置与显示比例。制作保留原图和坐标；取消操作会保留已完成资源。

地图包包含缩放层级及坐标。道路图使用透明背景，保留原图道路的位置；它用于地图显示，不包含导航路网。源图片的编码和地图配色需符合工具要求。

主客户端当前使用日本夏季完整地图和透明道路图，资源大小见[地图说明](../../docs/MAPS.md)。地图组件边界及格式见 [ARCHITECTURE.md](../../ARCHITECTURE.md#地图组件)。

## 数据来源与检查

- 标准地图：FH6 日本游戏内地图，夏季外观。
- 道路图：从标准地图提取道路线条，沿用原图坐标。
- 区域：依据 [Gamereactor](https://www.gamereactor.eu/forza-horizon-6-guide-the-complete-region-by-region-map-of-japan-1720853/) 与 [Windows Central](https://www.windowscentral.com/gaming/forza/heres-a-closer-look-at-the-gigantic-forza-horizon-6-japan-map-easily-the-greatest-in-the-series-history) 的游戏分区图整理，边界为近似值。
- 官方赛事：内置赛道目录，轨迹由玩家通过官方 UDP 录入。
- 车辆位置：FH6 官方 Data Out。

```powershell
./scripts/Test-Client.ps1 -Project MapVerify -Configuration Release
```

实机结论与验证范围见 [VALIDATION_WITH_FH6.md](../../VALIDATION_WITH_FH6.md)。
