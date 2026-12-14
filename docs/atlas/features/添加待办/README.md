# 添加待办

- 最后校验：2026-12-13
- 状态：已上线

## 1. 业务需求

- 使用角色：记待办的用户。
- 使用场景：今天/明天/近 7 天/未定时四张列表纸均为空时，按下「添加待办」快捷键或在横线行点击键帽，在主窗中央打开输入区。
- 解决的问题：常驻底部输入栏挤占纸面；口语输入的时间/提醒/重复若留在标题里，标题会重复且字段对不上。
- 成功标准：一次输入即得标题、细节、时间、提醒、重复；标题超 20 字自动流入细节；解析命中的词在输入框内分色高亮。

## 2. 入口与调用链

- 入口：`MainWindow.BuildListBody` 读 `HotkeyService.GestureFor("task.create")`，在独立 42px 横线行显示「按下 / 键帽 / 添加待办」；点键帽调 `MainWindow.ShowTaskComposer`。
- 快捷键：`MainWindow.OnPreviewKeyDown` 命中 `task.create`——画布中央态打开放置面板，四张列表纸打开 `TaskComposerOverlay`，再次按下关闭已打开输入区。
- 调用链：`TaskComposerOverlay.Open`（重置状态、聚焦标题）→ `ParseComposerText`（`NaturalTimeParser.Parse`）→ ApplyTokenHighlights（`NaturalTextSegments.Build` 消解重叠，把位置换算到标题框与细节框，写入 `HighlightTextBox.Tokens`）。
- 提交链：`TaskComposerOverlay.AddRequested` → `MainWindow.AddFromComposerAsync` → `TaskListViewModel.AddFromDraftAsync` → `TodoService.AddAsync`（写入 `Note`）→ `UpdateAsync` 写提醒与重复 → `TasksChangedMessage`。
- AI 链：`TaskComposerOverlay.AiRequested` → `MainWindow.AddViaAiAsync` → 首次隐私确认 → `AiTaskGenerator.GenerateAsync`（`PromptBuilder.Build` 把标题与细节分别放入用户消息）。
- 越界动画：`TaskAddedOutOfRange` → `MainWindow.FlyStripToSheet` → `DispatcherPriority.Loaded` 执行 `FlyStripRun` → `SheetView.PlayFlip`。
- 关键分支：标题超 20 字时只在 `TextChanged` 里安排拆分（`ScheduleTitleOverflowSplit` → `ApplyTitleOverflowSplit`），`CreateDraft` 提交前用 `SplitOverflow` 再同步算一次；输入法组合期间不拆分。

- 代码锚点：`src/easyTodo.App/Views/TaskComposerOverlay.xaml:TaskComposerOverlay.Open`、`src/easyTodo.App/Views/HighlightTextBox.cs:HighlightTextBox`、`src/easyTodo.Core/TimeParsing/NaturalTokenSpan.cs:NaturalTextSegments.Build`、`src/easyTodo.App/Views/PaperDateTimePicker.xaml:PaperDateTimePicker`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Views/TaskComposerOverlay.xaml` | 中央输入区 | `TaskComposerOverlay.Open`、`ParseComposerText`、ApplyTokenHighlights、UpdatePlaceholders | 时间/提醒/重复、标题/细节、粘贴、AI 处理中状态 |
| `src/easyTodo.App/Views/HighlightTextBox.cs` | 解析高亮 | `HighlightTextBox`、`Tokens` | Adorner 层按行合并字符矩形画底色；不改写文本、不参与命中测试 |
| `src/easyTodo.Core/TimeParsing/NaturalTokenSpan.cs` | 命中词位置 | `NaturalTextSegments.Build` | 重叠消解、`PlainText` 去词标题 |
| `src/easyTodo.App/Views/PaperDateTimePicker.xaml` | 纸面时间选择器 | `PaperDateTimePicker` | 月历 + 小时/分钟表盘 + 快捷按钮 |
| `src/easyTodo.App/Views/PaperCalendar.xaml` | 纸面月历 | `PaperCalendar` | 月份切换、日期高亮 |
| `src/easyTodo.App/Views/PaperDial.xaml` | 纸面表盘 | `PaperDial` | 24 小时 / 60 分钟、键盘操作 |
| `src/easyTodo.App/ViewModels/NewTaskDraft.cs` | 输入数据 | `NewTaskDraft` | 标题、细节、截止时间、提醒、重复 |
| `src/easyTodo.App/MainWindow.xaml.cs` | 入口与编排 | `ShowTaskComposer`、`AddFromComposerAsync`、`FlyStripToSheet` | 快捷键、焦点、空列表提示、AI、飞纸条 |
| `src/easyTodo.App/ViewModels/TaskListViewModel.cs` | 本地添加 | `AddFromDraftAsync` | 越界纸张推导 |
| `src/easyTodo.App/Services/HotkeyService.cs` | 快捷键 | `HotkeyService.GestureFor` | `task.create` 默认空格，可改绑 |
| `src/easyTodo.App/Ai/AiTaskGenerator.cs` | AI 拆解 | `GenerateAsync` | 标题与细节共同发送，降级保留细节 |
| `src/easyTodo.App/Views/SheetView.xaml.cs` | 落点动画 | `PlayFlip` | 只变换纸张内部 `Root`，不影响整窗 |

## 4. 数据流 / 关键流程

1. 空列表展示动态快捷键键帽；按下快捷键或点键帽打开中央输入区。
2. 输入标题与细节时实时解析时间、提醒、重复；也可用纸面时间选择器覆盖时间。
3. 普通添加把 `NewTaskDraft` 转成 `TodoTask`，经 `TodoService` 写盘并广播刷新。
4. AI 拆解把标题与细节发给当前厂商；成功结果与本地降级都经 `TodoService` 写盘。
5. 截止时间不在当前纸范围时播放飞纸条 + 目标纸张翻转。
6. 标题框 Enter 添加、Shift+Enter 展开细节；细节框 Enter 添加、Shift+Enter 换行。

## 5. 对外接口

- HTTP：AI 拆解复用 OpenAI 兼容 `POST {baseUrl}/chat/completions`，契约见 [interfaces.md](../../interfaces.md)。
- 事件：`TaskAddedOutOfRange`（播放越界动画）、`TasksChangedMessage`（视图刷新）。
- 定时任务：无。

## 6. 配置与依赖

- settings.json：`Hotkeys["task.create"]` 保存添加待办快捷键，缺省为空格。
- 第三方：AI 拆解使用当前配置厂商，见 [AI任务生成](../AI任务生成/README.md)。
- 数据文件：tasks.json（见 [任务模型与存储](../任务模型与存储/README.md)）。

## 7. 已知限制与注意事项

- 时间解析只读标题与细节文本；时间显示区域不支持手输时钟。
- 只解析到日期而没有时刻时，添加前会先打开纸面时间选择器补全时分。
- 时间选择器五个快捷按钮统一 120px 宽、在 230px 列内居中，文字水平与垂直居中。
- AI 返回多条任务时细节只保存到第一条；本地降级始终存到单条任务。
- 飞纸条依赖输入区标题框布局坐标，保留 `Loaded` 延迟与 `IsLoaded` 检查。
- 解析高亮依赖 Adorner 层；未加载时只显示文字；命中位置超出当前文本按现有长度截断；一个词折行时每行各画一框。

## 8. 业务规则

- 空 —— 本功能暂无专属硬约束。

## 9. 设计理由

- [添加待办使用中央输入区](../../decisions/添加待办使用中央输入区.md) —— 四张纸不再常驻输入栏，统一走中央输入区。
- [输入框高亮层被模板背景遮挡且字符矩形为零宽](../../pitfalls/输入框高亮层被模板背景遮挡且字符矩形为零宽.md) —— 高亮必须在 Adorner 层，且按字符矩形而不是整行画。

## 10. 已知坑点

- [日期选择器使用 ContextMenu 导致位置错误](pitfalls/日期选择器使用ContextMenu导致位置错误.md) —— 用 `ContextMenu` 承载弹层会跑位，改用绑定 `PlacementTarget` 的弹层。
- [输入法批量提交触发 WPF-FailFast 闪退](../../pitfalls/输入法批量提交触发WPF-FailFast闪退.md) —— 在 `TextChanged` 内同步改写 `TextBox.Text` 会崩。
- [输入框高亮层被模板背景遮挡且字符矩形为零宽](../../pitfalls/输入框高亮层被模板背景遮挡且字符矩形为零宽.md) —— 高亮整层不可见。
- [同步重建未 Loaded 元素 TransformToVisual 崩溃](../纸堆主界面/pitfalls/同步重建未Loaded元素TransformToVisual崩溃.md) —— 飞纸条起点的坐标换算在元素未加载时抛错。
