# easyTodo · 项目地图（atlas）

> WPF 桌面待办应用「纸堆原型」：木纹桌面上七张纸（今天/明天/近7天/日历/画布/未定时/已删除），点击换到中央，点任务右侧抽出详情纸。开发依据 [docs/开发文档.md](../开发文档.md)，UI 依据 [docs/交互模型.html](../交互模型.html)。

## 阅读顺序

1. [overview.md](overview.md) — 项目做什么、给谁用
2. [getting-started.md](getting-started.md) — 环境搭建、跑起来、测试
3. [architecture.md](architecture.md) — 分层、目录职责、编码约定
4. 按问题查 [README task-router](#task-router) 或 [features/_index.md](features/_index.md)
5. [glossary.md](glossary.md) — 术语（含用户说法别名）
6. [file-map.md](file-map.md) — 文件 → 功能反查
7. 按需查 [interfaces.md](interfaces.md)（第三方契约）、[system-resources.md](system-resources.md)（C 端资源与清理）、[playbook/playbook.md](playbook/playbook.md)（可跨项目复用的通用经验）、[开发文档.md](../开发文档.md)（业务与模块设计）、[局域网同步开发文档.md](../局域网同步开发文档.md)（v2 目标方案）

## task-router

| 我要… | 看哪里 |
|---|---|
| 改任务数据模型/存储 | [features/任务模型与存储.md](features/任务模型与存储.md) |
| 改任务增删改查/视图过滤（含未定时分步当前步骤折叠） | [features/任务服务与视图.md](features/任务服务与视图.md)、[features/分步任务与父子关系.md](features/分步任务与父子关系.md) |
| 改主窗纸堆 UI / 列表交互 | [features/纸堆主界面/README.md](./features/纸堆主界面/README.md) |
| 改添加待办输入区 / 快捷键 / 标题与细节 / 手动时间 / AI 拆解 / 解析词高亮 | [features/添加待办.md](features/添加待办.md) |
| 改标题栏搜索框（含 ↑/↓ 导航） | [features/纸堆主界面/README.md](./features/纸堆主界面/README.md) |
| 改标题栏图标、按钮布局或动画三档 | [features/纸堆主界面/README.md](./features/纸堆主界面/README.md) |
| 改应用内更新 / GitHub Actions 打包发布 / 多 Tag 版本选择 | [features/自动更新.md](features/自动更新.md) |
| 改软件版本号 / 发布 Tag / 本地生成安装包 | [getting-started.md](getting-started.md)（发布 Windows 安装包） |
| 改应用图标 / 托盘图标 / 安装包图标 | [features/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻.md)（图标资源与托盘加载）、[features/自动更新.md](features/自动更新.md)（安装包图标） |
| 改托盘菜单 / 重启软件 / 配对码显示 | [features/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻.md)（菜单与重启）、[features/局域网同步.md](features/局域网同步.md)（配对码） |
| 改通知中心、堆叠信封、通知类型或通知动作 | [features/通知中心.md](features/通知中心.md) |
| 改设置入口 / 设置资料卷五卷与内联编辑 / 正文滚动与滚动条 / 纸面输入弹窗 / 预览装饰与开卷背景快照 | [features/设置资料卷.md](features/设置资料卷.md) |
| 改关于页更新按钮文案与状态 / 程序目录与数据目录复制 | [features/自动更新.md](features/自动更新.md)、[features/设置资料卷.md](features/设置资料卷.md)（关于卷） |
| 改快捷键（可改绑动作 / 系统级热键 / 固定键位链 / 页面数字直达） | [features/快捷键.md](features/快捷键.md) |
| 改任务详情纸（字段弹层/时间选择器/完成打分/删除划线/DAG rail） | [features/任务详情.md](features/任务详情.md) |
| 改分步任务/父子关系/前置要求/链式顺序 | [features/分步任务与父子关系.md](features/分步任务与父子关系.md) |
| 改多纸级联布局 / 时间线⇄画布背纸切换 | [features/任务详情.md](features/任务详情.md)、[features/纸堆主界面/README.md](./features/纸堆主界面/README.md) |
| 改级联关闭 / 纸面空白点击行为 | [features/纸堆主界面/README.md](./features/纸堆主界面/README.md)（隧道兜底 + 来源过滤）、[features/日历视图.md](features/日历视图.md) |
| 改中文时间解析 | [features/中文时间解析.md](features/中文时间解析.md) |
| 改提醒/重复规则 | [features/提醒调度与托盘常驻.md](features/提醒调度与托盘常驻.md) |
| 改日历视图 / 当日纸 | [features/日历视图.md](features/日历视图.md) |
| 改画布视图/连线/展开态 | [features/画布视图/README.md](./features/画布视图/README.md) |
| 改画布放置面板的候选过滤/分组/最近放置 | [features/画布视图/README.md](./features/画布视图/README.md)（放置面板一节） |
| 改 AI 生成任务 | [features/AI任务生成.md](features/AI任务生成.md) |
| 改 AI 厂商/模型/Key/思考强度/模型列表 | [features/AI模型配置.md](features/AI模型配置.md) |
| 改局域网同步（协议/配对/发现/SSE/发件箱与操作日志）、主机端口、端口占用检测或同步状态显示 | [features/局域网同步.md](features/局域网同步.md) |
| 改桌面组件 | [features/桌面组件.md](features/桌面组件.md) |
| 改运行日志级别、文案、路径、滚动或保留期 | [features/运行日志.md](features/运行日志.md) |
| 改退出原因日志、异常退出检测、崩溃记录导入 | [features/运行日志.md](features/运行日志.md) |
| 改开机自启动 / 启动项注册表 | [features/设置资料卷.md](features/设置资料卷.md)（关于卷开机自启动）、[system-resources.md](system-resources.md) |
| 遇到编译/运行问题 | [getting-started.md](getting-started.md) 排障节 |

## 协作约定

- 开发流程：一个功能一个分支（`feat/<阶段>-<功能>`），测试用例随功能编写；未决问题统一以 `?` 标记进 [features/_index.md](features/_index.md) 与 [tech-debt.md](tech-debt.md)，等用户决策
- 提交信息使用 Conventional Commits，格式 `<type>(<scope>): <中文说明>`；文档与对应代码一起提交
