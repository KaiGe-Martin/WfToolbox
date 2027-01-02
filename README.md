# WfToolbox · 星际战甲一体化桌面工作台（国际服简中）

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6.svg)](#安装与使用)
[![.NET 8 WPF](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4.svg)](#从源码构建)

**WfToolbox** 是一款专为《星际战甲（Warframe）》国际服简体中文玩家打造的开源桌面辅助工作台。全程**零游戏内存读取、零自动化按键宏**，仅依托游戏只读日志（`EE.log`）、本地屏幕 OCR 及公开接口，提供开核桃估价、市场查价与挂单管理、紫卡洗卡评级、个人库存与精通追踪、世界状态与任务总览等一站式体验。

---

## 核心功能

- **开核桃选奖浮层 & 屏幕框选查价（`Ctrl+Alt+Q`）**
  - 自动监听裂隙选奖界面，实时标注每项奖励的白金低价、杜卡德性价比、入库/出库状态及个人持有量。
  - 定格当前画面后框选物品或紫卡，查看库存、遗物和内置 Wiki 详情，结合本地离线 OCR（PP-OCRv6 + Windows OCR 双引擎）秒出报价与出处。
- **交易市场与价格关注**
  - 内置 `warframe.market` 实时买卖挂单查询、我的在售/求购管理与在线状态切换。可选开启库存成交联动，仅在物品与白金变化唯一匹配时自动登记。
  - 支持「我的关注」双轨提醒：自定义心理目标价（想买 ≤ X / 想卖 ≥ X）+ 7 日均价对比与异常低价/高价捡漏提醒。
- **玄骸解密助手**
  - 打开赤毒玄骸或帕尔沃斯姐妹详情，停留约 3 秒，自动读取可见的安魂密语和刺杀记录，给出下一次排卡建议。支持查看武器收藏、推荐属性和 1999 终幕消杀进度。
- **紫卡分析与洗卡浮层**
  - 支持游戏内洗卡页自动识别与单卡/双卡对比浮层，也支持软件内手动录入或 `Ctrl+V` 贴图评级，提供倾向区间评分、毕业词条参考、侧栏挂单对比与紫卡上架。
- **段位精通、规划与我的仓库**
  - 对接官方公开个人档案追踪全装备精通进度，并提供部件缺口分析与 Prime 凑套计算。有有效 GID 时启动约 10 秒后静默同步，此后仅在游戏位于前台时每 30 分钟更新，遇到缓存或限流会延后。
  - 在「规划」中追踪装备、MOD、赋能和材料，对照库存查看缺口和获取途径。已有的装备收藏和制作进度会保留。
  - 完整遗物出库/重生图鉴与掉落节点速查。
- **百科出处速查（`Ctrl+Alt+G`）**
  - 离线收录全量星图、MOD、赋能、遗物、资源掉落表，支持全局快捷浮窗与跨词条溯源，一键跳转灰机 Wiki 或交易市场。
- **世界状态、任务总览与每周兑换**
  - 实时追踪平原昼夜/冷暖/双衍情绪、钢铁裂隙、开放世界赏金、执刑官猎杀、深层/时光科研、1999 日历、高价值仲裁与入侵进度（结合 `EE.log` 自动记账）。
- **配装库与配装广场**
  - 一套方案可按角色胶囊或平铺一览管理战甲、显赫、主/副/近战与同伴，独立配置 Helminth 移植、源力石、紫卡与灵化进化；支持「从游戏军械库同步」无损导入配置、截图自动识图与 2K 穿透槽位浮层对照，并可在云端「配装广场」浏览精选与社区投稿，缺失卡原地查看离线出处并一键加入规划或查价。

---

## 安装与使用

**[国内下载与安装说明（腾讯 CNB）](https://cnb.cool/kaige-wftoolbox/wftoolbox)**　如果自动更新或 GitHub 下载较慢，可以从这里获取同版本的正式包。

1. 前往 **[在线新手引导页](https://kaige-martin.github.io/WfToolbox/)** 或本仓库右侧 **[Releases](../../releases)** 页面，按需选择以下任一版本下载（**普通玩家无需安装 .NET SDK**）：
   - **`WfToolbox_v1.1.6_win-x64_standalone.zip`（推荐 · 绿色独立版，约 93 MB）**：已内置 `.NET 8.0` 运行库，解压即用、零环境依赖。
     - GitHub 直链：[点击下载](https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6_win-x64_standalone.zip)
     - 国内中转站 ①（`ghfast.top`）：[点击下载](https://ghfast.top/https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6_win-x64_standalone.zip)
     - 国内中转站 ②（`gh-proxy.com`）：[点击下载](https://gh-proxy.com/https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6_win-x64_standalone.zip)
     - 国内中转站 ③（`ghproxy.net`）：[点击下载](https://ghproxy.net/https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6_win-x64_standalone.zip)
   - **`WfToolbox_v1.1.6.zip`（轻量版，约 19 MB）**：体积更小，需本机已安装微软官方 [.NET 8.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0)。
     - GitHub 直链：[点击下载](https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6.zip)
     - 国内中转站 ①（`ghfast.top`）：[点击下载](https://ghfast.top/https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6.zip)
     - 国内中转站 ②（`gh-proxy.com`）：[点击下载](https://gh-proxy.com/https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6.zip)
     - 国内中转站 ③（`ghproxy.net`）：[点击下载](https://ghproxy.net/https://github.com/KaiGe-Martin/WfToolbox/releases/download/v1.1.6/WfToolbox_v1.1.6.zip)
2. 解压到任意目录，直接双击根目录下的 **`WfToolbox.exe`** 即可启动（绿色便携，配置与缓存均独立保存在同目录 `config/` 文件夹内）。
   - 从 v0.9.9 起，启动时会检查稳定版，也可在主设置检查更新。确认后下载对应版本，校验签名和 SHA-256，保留 config。新版启动成功后清理旧文件，替换或启动失败时回滚。旧版本请先备份 config 再手动升级。
3. **首次启动自动缓存说明**：
   - 首次启动时，程序会在后台自动下载并缓存离线高精度 OCR 模型（约 30 MB，优先直连国内 ModelScope 源，自动回退 HuggingFace 源）；下载期间自动无缝使用系统内置 Windows OCR。
   - 装备与部件贴图会在首次浏览时直接从 Digital Extremes 官方 Public Export 按需拉取并持久化缓存至本机 `config/thumb_cache/`，后续离线瞬开。
4. **个人库存与遗物同步（可选）**：
   - **实时自动同步（需 AlecaFrame）**：如需使用游戏内自动更新持仓，请在本机安装 **AlecaFrame**。点击「立即同步一次」会通过 Overwolf 启动 AlecaFrame（已运行时直接等待），启动完成后再进出地图即可自动只读监听本地库存文件，同步完成或取消时均不会关闭 AlecaFrame 或 Overwolf。
   - **离线手动导入（无需 AlecaFrame）**：未安装 AlecaFrame 或关闭实时同步开关时，仍可在「主设置 → 库存同步」中直接点击「导入快照 (.dat/.json)」导入标准 `inventory.json` 或已有缓存文件，完整使用我的库存、凑套计算、遗物筛选、规划对照与行情估价。

---

## 合规与安全声明

- **零内存读取 / 零游戏注入 / 零自动化宏**：本工具绝不读取或修改 Warframe 进程内存，不包含任何自动按键脚本或挂机宏，严格遵循 DE 对纯信息展示类第三方辅助工具的合规边界。
- **非官方同人工具声明（Fan Content Notice）**：WfToolbox 为玩家自制的免费开源辅助工具，与 Digital Extremes Ltd.、Overwolf 或 AlecaFrame 无任何隶属、授权或合作关系。*Warframe* 及所有相关游戏名称、图标与数据资产版权均归 **Digital Extremes Ltd.** 所有。

---

## 从源码构建

环境要求：Windows 10/11 (x64) + [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# 运行全量单元测试
dotnet test WfToolbox.sln -c Release

# 生成完整发布包（输出至 releases/current 与 releases/archive）
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

---

## 开源协议与致谢

- 本项目源码基于 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 开源。
- 第三方开源项目与公开数据源完整署名见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
