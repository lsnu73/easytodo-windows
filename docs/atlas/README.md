# easyTodo · 项目地图（atlas）

> 记录「代码做什么、在哪、为什么」：功能正文 + 规则 + 理由 + 坑点 + 隐性依赖。开发依据：各功能正文（`features/<功能名>/<功能名>.md`）的「入口与调用链」与顶层 [invariants.md](invariants.md)。

## 一句话

easyTodo 是 Windows 桌面待办应用，视觉与交互为「纸堆原型」：木纹桌面上摊着七张纸（今天 / 明天 / 近 7 天 / 日历 / 画布 / 未定时 / 已删除），点击纸张换到中央，点任务从右侧抽出详情纸。

## 解决什么问题

单用户个人效率工具：用自然语言快速记待办（「明天下午3点开会 提前5分钟」），支持 AI 拆解、分步任务、重复任务、提醒、桌面组件与局域网多设备同步。

## 使用方

- 单用户在 Windows 桌面使用；局域网同步为单主机星型拓扑（一台设备当主机，其余为客户端）。
- 开发与维护者通过本目录定位功能、规则与历史取舍。

## 业务边界（明确不做什么）

- 不做跨平台 UI（MAUI/WinUI）；移动端远期。
- 不做 CRDT 或字段级合并——同步为记录级 LWW。
- 不做任意网状依赖——父子关系是一棵树（单父、禁环）；前置边是另一层 DAG。
- 不做云端多租户账号（远期，接口预留）。

## 核心术语

- 纸张 / 纸堆 / 中央态 / 详情纸 / 级联：界面层的纸页与布局概念，与任务数据不是一回事。
- 任务（TodoTask）：可完成、可定时、可提醒、可重复、可软删除的本地记录；删除为墓碑，30 天内可恢复。
- 分步任务：Kind=Step 的任务，经父子边归属主任务；前置边表达「先做 A 才能做 B」。

完整术语与代码锚点见 [glossary.md](glossary.md)。

## 怎么读

1. 本文「一句话」「业务边界」「核心术语」——业务背景。
2. [getting-started.md](getting-started.md)——环境搭建、跑起来、测试与发布。
3. [architecture.md](architecture.md)——分层、目录职责、编码约定。
4. [features/_index.md](features/_index.md)——功能清单；各功能正文文件与目录同名（`features/<功能名>/<功能名>.md`），目录内另有 `decisions/`、`pitfalls/` 与 `map.md`。
5. [glossary.md](glossary.md)——术语（含用户说法别名）。
6. [file-map.md](file-map.md)——文件 → 功能反查。
7. 按需查 [interfaces.md](interfaces.md)（第三方契约）、[system-resources.md](system-resources.md)（C 端资源与清理）、[invariants.md](invariants.md)（跨功能硬约束）、[map.md](map.md)（模块拓扑）、[playbook/playbook.md](playbook/playbook.md)（可复用经验）。
8. [features/局域网同步/局域网同步.md](features/局域网同步/局域网同步.md)——同步实现、协议与桌面端接入说明。

## 我要改 X，该看哪里（task-router）

| 我的意图 | 先看 |
|---|---|
| 改任务数据模型 / 存储 / 加载收敛 | [features/任务模型与存储/任务模型与存储.md](features/任务模型与存储/任务模型与存储.md) |
| 改任务增删改查 / 视图过滤 / 未定时当前步骤折叠 | [features/任务服务与视图/任务服务与视图.md](features/任务服务与视图/任务服务与视图.md)、[features/分步任务与父子关系/分步任务与父子关系.md](features/分步任务与父子关系/分步任务与父子关系.md) |
| 改主窗纸堆布局 / 标题栏 / 搜索框 / 级联关闭 / 快捷键路由 | [features/纸堆主界面/纸堆主界面.md](features/纸堆主界面/纸堆主界面.md) |
| 改添加待办中央输入区 / 标题与细节 / 手动时间 | [features/添加待办/添加待办.md](features/添加待办/添加待办.md) |
| 改中文时间解析与词高亮 | [features/中文时间解析/中文时间解析.md](features/中文时间解析/中文时间解析.md) |
| 改任务详情纸（字段弹层 / 时间选择器 / 完成打分 / 删除划线 / DAG rail） | [features/任务详情/任务详情.md](features/任务详情/任务详情.md) |
| 改分步任务 / 父子关系 / 前置要求 / 链式顺序 | [features/分步任务与父子关系/分步任务与父子关系.md](features/分步任务与父子关系/分步任务与父子关系.md) |
| 改画布视图 / 连线 / 放置面板 / 展开折叠 | [features/画布视图/画布视图.md](features/画布视图/画布视图.md) |
| 改日历视图 / 当日纸 / 节假日数据 | [features/日历视图/日历视图.md](features/日历视图/日历视图.md) |
| 改提醒调度 / 重复规则 / 托盘常驻 / 图标资源 | [features/提醒调度与托盘常驻/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻/提醒调度与托盘常驻.md) |
| 改通知中心 / 信封堆叠 / 通知动作 | [features/通知中心/通知中心.md](features/通知中心/通知中心.md) |
| 改设置资料卷（五卷 / 内联编辑 / 滚动 / 输入弹窗） | [features/设置资料卷/设置资料卷.md](features/设置资料卷/设置资料卷.md) |
| 改快捷键（可改绑 / 系统级热键 / 页面数字直达） | [features/快捷键/快捷键.md](features/快捷键/快捷键.md) |
| 改 AI 任务生成（提示词 / 请求 / 降级） | [features/AI任务生成/AI任务生成.md](features/AI任务生成/AI任务生成.md) |
| 改 AI 厂商 / 模型 / Key / 思考档位 | [features/AI模型配置/AI模型配置.md](features/AI模型配置/AI模型配置.md) |
| 改局域网同步（协议 / 配对 / SSE / 发件箱）/ 主机端口 | [features/局域网同步/局域网同步.md](features/局域网同步/局域网同步.md) |
| 改桌面组件 | [features/桌面组件/桌面组件.md](features/桌面组件/桌面组件.md) |
| 改运行日志 / 退出原因 / 崩溃记录导入 | [features/运行日志/运行日志.md](features/运行日志/运行日志.md) |
| 改应用内更新 / GitHub Actions 发布 / 版本号与 Tag | [features/自动更新/自动更新.md](features/自动更新/自动更新.md)、[getting-started.md](getting-started.md) |
| 改开机自启动 / 启动项注册表 | [features/设置资料卷/设置资料卷.md](features/设置资料卷/设置资料卷.md)、[system-resources.md](system-resources.md) |
| 遇到编译 / 运行问题 | [getting-started.md](getting-started.md) 排障节 |
| 不知道某文件干嘛的 | [file-map.md](file-map.md) |

## 读完还卡住怎么办

- 结构问题先查 [file-map.md](file-map.md) 与 [map.md](map.md)，仍不能定位时在 [tech-debt.md](tech-debt.md) 记录文件与预期行为。
- 理由类先看功能正文「设计理由 / 已知坑点」与同目录 `decisions/`、`pitfalls/`，共用条目在顶层，仍无再问。
- 同步协议以 [interfaces.md](interfaces.md) 与 [features/局域网同步/局域网同步.md](features/局域网同步/局域网同步.md) 为准，改动需双端同时更新。

## 规则、理由与坑点在哪里

硬约束见 [invariants.md](invariants.md)；取舍见各功能目录下的 `decisions/`（跨功能条目在顶层 `decisions/`），坑见 `pitfalls/`，隐性依赖见 [map.md](map.md)。功能正文的「业务规则 / 设计理由 / 已知坑点」三节只放链接 + 一句话结论。约束编号 INV-00x 全局唯一、只增不复用。

## 协作约定

- 开发流程：一个功能一个分支（`feat/<阶段>-<功能>`），测试用例随功能编写；未决问题以 `?` 标记进 [features/_index.md](features/_index.md) 与 [tech-debt.md](tech-debt.md)，等用户决策。
- 提交信息使用 Conventional Commits，格式 `<type>(<scope>): <中文说明>`；文档与对应代码一起提交。
- 修改任务 DTO、同步端点、发件箱确认或配对流程时，必须同时更新双端契约与 [interfaces.md](interfaces.md)。
