# 第三方开源组件与公开数据源声明 (Third-Party Notices)

本项目（**WfToolbox**）基于 GNU General Public License v3.0 开源，感谢并严格遵循以下上游开源项目与公开数据源的许可协议与署名要求：

---

## 1. WFCD / WFInfo (Apache License 2.0)

- **项目地址**：https://github.com/WFCD/WFInfo
- **用途说明**：裂隙选奖界面自动框体裁切、UI 主题色彩阈值过滤算法及遗物/装备基础字典结构参考并衍生自 `WFCD/WFInfo`。
- **许可证**：Apache License, Version 2.0（http://www.apache.org/licenses/LICENSE-2.0）

---

## 2. warframe-api-helper (The Unlicense)

- **项目地址**：https://github.com/hex-call/warframe-api-helper（原 Sainan/warframe-api-helper）
- **用途说明**：库存同步的默认组件。本仓库与发布包不分发其二进制文件，由客户端经用户确认后从官方 Release 下载并校验。
- **许可证**：The Unlicense

---

## 3. Digital Extremes Public Export & 社区公开数据源

- **Digital Extremes 官方接口**：世界状态接口、个人公开档案接口、官方公开掉落表与 [Warframe Public Export](https://origin.warframe.com/PublicExport/index_en.txt.lzma)（`content.warframe.com/PublicExport`）。
  - 装备、部件、遗物与赋能贴图由客户端运行时从官方 Public Export 按需拉取缓存；白金、杜卡德货币图标与 8 个极性符号均来自官方 `PublicExport` / `ExportTextIcons`。
- **社区数据与 API**：
  - [WFCD/warframe-items](https://github.com/WFCD/warframe-items) & [WFCD/warframe-drop-data](https://github.com/WFCD/warframe-drop-data)（MIT / Unlicense）
  - [calamity-inc/warframe-public-export-plus](https://github.com/calamity-inc/warframe-public-export-plus)（简中词条映射）
  - [warframe.market](https://warframe.market/) 公开 API（实时在线报价与裂罅拍卖）
  - [browse.wf](https://browse.wf/about) & [Arbitration Goons](https://arbi.guide/)（钢铁侵袭与仲裁排期参考）

*声明：WfToolbox 为非官方玩家自制工具，与 Digital Extremes Ltd. 无隶属关系；Warframe（星际战甲）及相关游戏资产版权均归 Digital Extremes Ltd. 所有。*

---

## 4. 离线文字识别引擎 (RapidOCR & ONNX Runtime)

- **PP-OCRv6 Small 模型**：由百度 PaddleOCR 研发并由 [RapidOCR](https://github.com/RapidAI/RapidOCR) 转换发布为 ONNX 格式，采用 **Apache License 2.0**（完整声明见 `src/WfToolbox.App/Assets/RivenOcr/MODEL_LICENSES.md`）。本仓库不直接分发模型二进制文件，由客户端首次启动时从官方 ModelScope / HuggingFace 镜像自动拉取缓存。
- **Microsoft ONNX Runtime**：采用 **MIT License**（https://github.com/microsoft/onnxruntime）。
