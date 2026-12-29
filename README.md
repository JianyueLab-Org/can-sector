# CAN 扇区

CAN 雷达管制客户端（can-controller-client）的扇区配置包，十一个情报区：中国九个（ZBPE 北京、ZGZU 广州、ZHWH 武汉、ZJSA 三亚、ZLHW 兰州、ZPKM 昆明、ZSHA 上海、ZWUQ 乌鲁木齐、ZYSH 沈阳）、日本 RJJJ 福冈和 RCAA 台北，均为 AIRAC 2613。

## 安装

把 `Profiles` 下要用的情报区目录复制到客户端程序目录的 `Files\Profiles\`（如 `Files\Profiles\ZBPE\Profile.xml`），导航数据放在 `Files\NavData\`。启动客户端后在 设置 → 切换配置 中选择。

航路、航路点和程序图层只写名称，坐标由客户端从 NavData 解析。

## 内容

每个情报区一个目录：

| 文件 | 内容 |
|---|---|
| `Profile.xml` | 配置包名称和版本 |
| `Maps/` | 地图：ACC 区域、AD 机场、ENR 航路、TMA 终端，各机场目录（地面、塔台、进近、最低监视引导高度）和 `<机场> PROC` 程序目录 |
| `Airspace.xml`、`Sectors.xml`、`Volumes.xml` | 机场、跑道、程序，扇区和空域 |
| `Positions.xml` | 席位、默认视图、默认图层 |
| `Colours.xml` | 配色（经典灰）：本席持有的空域填青灰色，本席边界颜色最深 |
| `Labels.xml`、`Strips.xml`、`Tracks.xml` | 标牌、进程单、航迹符号 |
| `Units.txt` | 单位（RJJJ、RCAA：固定英尺、节，不能切换；没有这个文件时为米、公里每小时） |
| `OnlineSectors.txt` | `extend=on` 提供“窗口 → 扩展扇区”（RJJJ、RCAA）；`takeover=席位:依次接管的席位` 写明接管顺序，代替 Sectors.xml 的上级扇区（ZBPE、ZSHA） |
| 其余 | ATIS、告警参数、限制区、雷达、应答机编码分配等 |

RJJJ 覆盖整个福冈情报区：125 个机场，有区域、进近、塔台席位和进离场、进近程序；没有地面图、最低监视引导高度和限制区。

RCAA 覆盖台北情报区：20 个机场，有区域、进近、塔台席位，9 个机场的地面图，进离场、进近程序和限制区轮廓；桃园进近扇区按 05 方向划分，没有最低监视引导高度。

## ATIS

`ATIS/` 下除 RCAA 外每个情报区一个通波配置（`ATIS - <情报区>.json`），在 ATIS for CAN 客户端里导入，说明见 [ATIS/README.md](ATIS/README.md)。

## 插件

插件随配置包发布，在各情报区的 `CanPlugins\<插件>\` 下，客户端载入配置包后加载。标牌和进程单里的 `LEVELTOOLS_*`、`STRIPCALLSIGN_TELEPHONY` 等项由它们提供。源码在 `plugins/`：

| 插件 | 作用 |
|---|---|
| LevelTools（高度与单位） | 设置 → 单位（米 / 英尺、公里每小时 / 节；RJJJ、RCAA 固定英尺和节，没有此菜单），`LEVELTOOLS_*` 标牌和进程单项，许可高度菜单（可手输、块高度、CA），选落地跑道后自动选进场（中国大陆配置包），应答机重号，非管辖航迹缩略标牌 |
| SectorTheme（地图菜单与窗口） | 地图菜单按机场和类别分级，地面窗口“旋转”，恢复上次窗口 |
| DisplaySwitch（雷达 / 地面切换） | 菜单“显示”与 F8：主窗口在雷达和地面图之间切换 |
| OnlineSectors（在线扇区） | 连线后按在线管制员自动激活本席扇区；窗口 → 在线扇区；窗口 → 扩展扇区（RJJJ、RCAA：勾选要兼管的扇区）；连线后加入只收不发的 121.5 GUARD |
| RDF（测向） | 飞行员说话时在雷达上圈出该航空器（用 CAN 客户端自带语音）；在画面外时画方向线；按住中键再显示上一次发话的（设置 → RDF 测向） |

## 构建

需要 .NET 10 SDK，并先编译同级目录的 can-controller-client（插件引用它输出的 RadarClient.dll、vatSys.dll）。

```powershell
pwsh tools/build-plugins.ps1                     # 编译插件，放进 Profiles\<FIR>\CanPlugins\
pwsh tools/build-plugins.ps1 -ClientDir <目录>   # 指定客户端输出目录
pwsh tools/build-plugins.ps1 -Package 2612.1     # 另外打包 dist\can-sector-2612.1.zip
```

`Profiles\<FIR>\CanPlugins\` 是编译产物，不进仓库。

发布版本为 `<AIRAC 周期>.<序号>`（如 `2612.1`）：标签 `v2612.1`，附件 `can-sector-2612.1.zip`。
