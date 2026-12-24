# 设计方案与调研文档

本目录存放各版本的专题设计方案与前期调研记录。后续新增的设计文档、需求评审与调研笔记统一放在本目录下，不要放在仓库根目录或 `docs/` 根目录。

| 文件 | 用途 |
| --- | --- |
| [`v1.15-方案.md`](v1.15-方案.md) | 首屏结构与默认交互方案 |
| [`插件计划.md`](插件计划.md) | 高风险扩展功能从本体剥离为插件的设计规划 |
| [`plugin-spec.md`](plugin-spec.md) | **插件开发规范**：zip 包格式、`manifest.json` 字段、`IMiyoushePlugin` 契约、三层闸门（SHA-256 → ed25519 → ALC）、最小示例与发布检查清单（插件化轮重写；加载器与安装器已落，发布私钥未到位） |
| [`第三批候选.md`](第三批候选.md) | 基于用户痛点整理的功能候选与筛选记录（收益账本、晨报补跑提示、MCP 等） |
| [`内存调研-计划.md`](内存调研-计划.md) | 主窗口隐藏与销毁的内存占用实测记录 |
| [`奇思妙想-计划.md`](奇思妙想-计划.md) | v1.20 前期的低打扰与可观测性方向调研 |
| [`v2-test-inventory.md`](v2-test-inventory.md) | v2 坑位地图：84 个探针入口 + S1–S15 签名 + v1 已知坑，按 M 轮次索引 |
| [`ui-reference-qq.md`](ui-reference-qq.md) | QQ 界面实测数值（320×672 长条、左栏 98、头像 48、圆角 2），UI01 的布局依据 |
| [`m1-criteria.md`](m1-criteria.md) | M1 判据清单：11/27 三故障（X-05 定时未触发 / X-06 崩溃未判定 / X-07 七小时盲区）逐条转成可机器判定的验收标准，M1 任务书的直接输入 |
| [`v2-rule-engine.md`](v2-rule-engine.md) | v2 M2 规则引擎一页设计：规则形态、并发策略、迁移边界与兼容 |
| [`v2-ui-spec.md`](v2-ui-spec.md) | v2 界面规范一页纸：深浅两套色值、字号层级、间距圆角、按钮开关样式、主题接线方式（U1 定稿） |
| [`v2-b1-miyoushe-signin.md`](v2-b1-miyoushe-signin.md) | B1 米游社签到方案（**已批准，路线 A**）：凭据加密存放、绝不出本机的边界，以及必须先拍的岔路口 |
| [`note-file-review-digest.md`](note-file-review-digest.md) | 上一段长会话（v1.41 → v2 U1-补，48 轮）的整理稿：时间线、实测数字与踩过的坑 |
| [`v2-p1-miyoushe-plugin-intake.md`](v2-p1-miyoushe-plugin-intake.md) | 第三方米游社插件（MihoyoBBSTools）勘察报告：规模、安全审查（第三方打码 / 日志明文凭证 / MIT）、与仓库已有 2164 行 C# 的重合度、接入方式对比与拍板项 |
| [`v2-p1-miyoushe-plugin-appendix.md`](v2-p1-miyoushe-plugin-appendix.md) | 上文的配套附录：8 项修缮清单（含补丁全文）、19.5 h 工作量分解、证据索引与可重跑命令 |
| [`miyoushe-core-removal.md`](miyoushe-core-removal.md) | Core 侧米游社协议副本摘除计划：逐文件处置、测试迁移去向、归零判据与真机验证；**计划，未开工** |
| [`mihoyo-token-exchange-research.md`](mihoyo-token-exchange-research.md) | 换票失败（-464）调研：三个 MIT 参考仓库的端点/盐/头比对、已排除项、三档最小验证实验提案与三条候选路线排序；**只调研，不改代码** |
| [`V2_UI_UX_AUDIT_2026-12-24.md`](V2_UI_UX_AUDIT_2026-12-24.md) | v2 前端审美与菜单层级真机审查：13 张带标注截图、对比度实测、组件库未接入根因、两套扁平化重做方案与拍板项 |
| [`V2_UI_REDESIGN_REPORT_2026-12-24.md`](V2_UI_REDESIGN_REPORT_2026-12-24.md) | 单窗扁平重做落地报告：五项拍板对照、内嵌扫码、电光紫品牌色、88 条 UIA 结果、DPI 实测与自我修复日志 |
