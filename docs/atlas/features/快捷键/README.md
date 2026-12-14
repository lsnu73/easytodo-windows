# 快捷键

- 最后校验：2026-12-13
- 状态：已上线

## 1. 业务需求

- 使用角色：常用键盘操作的用户。
- 使用场景：窗口内打开搜索/添加待办/开关设置，或收进托盘后仍能切回软件；按数字在待办纸与设置页之间直达。
- 解决的问题：全部键位硬编码会让用户改不了手感；`←/→` 循环切页落点不可预期；裸数字若被动作占用，页面直达就不可用。
- 成功标准：六个动作可改绑并落盘；系统级热键在托盘状态下仍生效；同层页面数字唯一、冲突被拒；文本框聚焦时裸键归输入。

分两层：**可改绑动作**（用户会换成自己手感的组合）与**固定键位**（承担通用入口或多层关闭链，不可配置）。

## 2. 入口与调用链

- 入口：设置资料卷「快捷键」页（`SettingsDocumentsOverlay.BuildHotkeyBody`）；分组表 `HotkeyGroups` = 画布 / 入口 / 通用 / 待办纸直达 / 设置资料直达。
- 改绑链：点键位签 → `BeginCapture` 挂窗级 `PreviewKeyDown`（`handledEventsToo:true`）→ `OnCaptureKey`（还原 Alt 实体键、`IsModifierKey` 继续等）→ `HotkeyService.Bind`（`TryParse` 校验 → 裸数字拒绝 → Global 必须含 Ctrl|Alt → 冲突拒绝）→ 落 settings.json 的 `Hotkeys` → `RegisterGlobals` 重注册系统级。
- 页面数字链：`BeginPageCapture` → `OnCaptureKey` → `PageNavigationService.Bind`（只收 0–9 → 同层冲突拒绝 → 落 `PageHotkeys`）→ `EndCapture` 摘钩子 → `RefreshHotkeyTags`。
- 分发链①窗口内：`MainWindow.OnPreviewKeyDown`，优先级 = 录键位让路 → 搜索导航 → 可改绑热键（`HotkeyHit` → `HotkeyService.Matches`）→ 页面数字直达 → Esc。
- 分发链②系统级：HotkeyService.Attach → `HwndSource.AddHook` 收 `WM_HOTKEY` → `GlobalRaised` → `MainWindow` 订阅 → `App.ToggleMainWindow`。
- 关键分支：`app.show` 是状态切换——隐藏或最小化时恢复，可见时 `Close()` 由 `OnClosing` 取消并 `Hide()` 到托盘；`task.create` 在画布中央态打开放置面板，四张列表纸打开中央输入区，再次按下关闭。
- 关键数据转换点：`HotkeyHit` 先还原 Alt 实体键再 `Matches`；页面数字只在无修饰键且非文本输入态时 `PageNavigationService.FindByKey` 命中，且始终 `Handled`。

可改绑六动作（默认即交付口径）：`search.focus` = `Ctrl+F`、`task.create` = `空格`、`settings.toggle` = `Ctrl+Alt+S`、`app.show` = `Ctrl+Alt+A`（系统级）、`canvas.remove` = `Delete`、`canvas.delete` = `Shift+Delete`。

固定键位：`↑`/`↓` 搜索结果逐条高亮；`Enter` 记下任务/确认搜索结果；Esc 取消录入或按既有优先级逐层关闭（资料卷打开时只吞键）。

- 代码锚点：`src/easyTodo.App/Services/HotkeyService.cs:Actions`、`src/easyTodo.App/Services/PageNavigationService.cs:Targets`、`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:HotkeyGroups`、`src/easyTodo.App/MainWindow.xaml.cs:OnPreviewKeyDown`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Services/HotkeyService.cs` | 键位表 + 匹配 + 注册 | `Actions`、`Matches`、`Bind`、Attach、`RegisterGlobals` | `task.create` 默认空格；`GlobalRaised` 事件 |
| `src/easyTodo.App/Services/PageNavigationService.cs` | 页面数字直达 | Targets、`FindByKey`、`Bind`、`TryGetDigit` | 待办层与设置层各自命名空间 |
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | 索引与改绑 UI | `HotkeyGroups`、`BuildHotkeyBody`、`HotkeyRow`、`HotkeyBlock` | 单页纵向滚动、滚动条隐藏、恢复默认固定在页眉 |
| `src/easyTodo.App/MainWindow.xaml.cs` | 键盘分发 | `OnPreviewKeyDown`、`HotkeyHit` | `GlobalRaised` 订阅；`task.create` 分支 |
| `src/easyTodo.App/Services/SettingsStore.cs` | 持久化 | `Hotkeys`、`PageHotkeys` | settings.json |
| `src/easyTodo.App/App.xaml.cs` | DI + 主窗显隐 | `ToggleMainWindow`、`ShowMainWindow` | 托盘只负责显示 |
| `tests/easyTodo.App.Tests/PageNavigationTests.cs` | 回归 | PageNavigationTests | 五卷目标、默认空格、改绑、文本框焦点、额外修饰键 |

## 4. 数据流 / 关键流程

1. 资料页从 `HotkeyService.Actions` 与 PageNavigationService.Targets 取名与当前键位，两条真源各一份。
2. 正文宽 ≥400 双列装箱（列间距 22，中间竖线），否则单列；功能块先测高再放进当前最矮列，不拆块。
3. 录入：捕获到有效组合 → `Bind` 校验（裸数字拒绝、Global 必须含 Ctrl|Alt、冲突拒绝）→ 落盘 → 重注册系统级 → 刷新键位签。
4. 分发：先让路录键位，再按 搜索导航 → 可改绑热键 → 页面数字 → Esc 逐级判定，命中即 `Handled`。
5. 页面数字：`TryGetDigit` 把顶部数字行与小键盘映射为同一数字；裸数字保留给直达，动作不能占用。

页面数字默认值：待办纸 `1` 日历 / `2` 明天 / `3` 近7天 / `4` 今天 / `5` 画布 / `6` 未定时 / `7` 已删除；设置资料 `1` 同步与桌面组件 / `2` AI 任务生成 / `4` 关于 / `5` 快捷键。

## 5. 对外接口

- 服务：`HotkeyService`（`Actions`、`Matches`、`GestureFor`、`Bind`、`ResetAll`）、`PageNavigationService`（Targets、`Bind`、`FindByKey`）。
- 系统：`RegisterHotKey` P/Invoke（`MOD_CONTROL/ALT/SHIFT/WIN` | `ModNoRepeat`），失败记 `LastGlobalError`。
- HTTP / 定时任务：无。

## 6. 配置与依赖

- settings.json：`Hotkeys`、`PageHotkeys` 两个字典；清空即恢复默认。
- 第三方：无；系统级注册仅 Windows。

## 7. 已知限制与注意事项

- 修饰键**精确相等**匹配（用户定案）：多按一个 Shift 就不命中，不做子集匹配。
- 系统级热键仅 Windows；注册失败只提示，不阻断窗口内功能。
- `Ctrl+Alt+A` 常被微信截图占用，失败时该动作降级为「窗口内可切换、托盘可显示」。
- 画布两动作要求「画布中央态 + 有选中卡片」，否则按 Delete 走列表纸默认行为。
- 快捷键页单页滚动，查找靠后动作需滚动；滚动条固定隐藏，只能滚轮/触控板/键盘翻页。
- 快捷键导入导出暂不开发，冲突时不自动换键（后续用 Popconfirm 显示被哪个动作占用）。
- 新增动作需同步 `Actions`、主窗分发、分组与固定键位表；新增页面需同步 Targets 与 `HotkeyGroups`。

## 8. 业务规则

- 空 —— 本功能暂无专属硬约束（键位约束由 `Bind` 校验实现，见 §2）。

## 9. 设计理由

- [快捷键固定链与可改绑动作分层](decisions/快捷键固定链与可改绑动作分层.md) —— 通用入口与关闭链必须稳定，手感类键位才可改绑。
- [页面数字直达取代左右键循环](../../decisions/页面数字直达取代左右键循环.md) —— 循环切页落点不可预期，改按层内唯一数字直达。
- [快捷键修饰键精确匹配](decisions/快捷键修饰键精确匹配.md) —— 子集匹配会误触，故要求修饰键集合完全相等。
- [快捷键页紧凑索引与自适应分页](../../decisions/快捷键页紧凑索引与自适应分页.md) —— 索引按功能分块、双列装箱，避免长表扫读。

## 10. 已知坑点

- [Alt 组合键实体键报成 KeySystem](pitfalls/Alt组合键实体键报成KeySystem.md) —— 不还原 `e.SystemKey` 就永远匹配不到 Alt 组合。
- [快捷键页尾整块跳页造成空白](../../pitfalls/快捷键页尾整块跳页造成空白.md) —— 固定页尾与分页装箱叠加导致整块跳到下一页。
- [搜索弹层方向键被输入框与独立 HWND 吃掉](../../pitfalls/搜索弹层方向键被输入框与独立HWND吃掉.md) —— 上下键导航需两个入口共用同一纯函数。
