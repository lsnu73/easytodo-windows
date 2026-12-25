# 桌面组件

- 最后校验：2026-12-13
- 状态：已上线

## 1. 业务需求

- 使用角色：想让待办常驻桌面、不想总开主窗的用户。
- 使用场景：无边框覆盖窗显示今天的任务，可拖动记忆位置、最小化成吸附胶囊，不抢焦点。
- 解决的问题：组件总在最上层会挡住别的应用；若「关闭组件」和「置顶」共用一个开关，用户无法表达自己的意图。
- 成功标准：可单独关闭组件（关闭后停止监听与轮询）；可单独控制「在其他应用中显示」；图钉只控制置顶；按 Win+D 显示桌面时组件仍可见。

## 2. 入口与调用链

- 入口：`App.OnStartup` → `WidgetVisibilityService.Start()`（UI 线程）→ `Refresh()` 读 `WidgetEnabled`。
- 关闭分支：`Stop()` 关闭窗口、注销窗口注册、退订系统事件、停止 `_reconcile` 与 `ForegroundWatcher`。
- 开启分支：创建 `DesktopWidgetWindow` + `Show` + `SubscribeShellEvents` + `RegisterWidget` + 监听 + 1 秒对账轮询 → `ApplyPinned(WidgetPinned)` → `ApplyVisibility()`。
- 层级链：`RegisterWidget` → `DesktopZOrderService.TryInitialize()`（幂等；失败或异常记 Warning 后整体降级为无操作）→ 挂桌面状态回调 → `Register(窗口句柄)`。
- 可见性链：`ApplyVisibility` → `WidgetVisibilityPolicy.ShouldShow` → `DesktopWidgetWindow.SetVisible`（150ms 淡入淡出，关闭档直接落位）→ `ReassertZOrder`（`ShouldRaise` 为真时 `RaiseToTop(WidgetPinned)`）。
- 桌面回调：`OnShowingDesktopChanged`（Dispatcher）——显示桌面时停隐藏延迟 + `EnsureRestored()` 还原最小化 → `ApplyVisibility`；退出时回到前台判定。
- 前台链：`ForegroundWatcher.Report` → `WidgetVisibilityService.OnForegroundChanged` → `ShouldDeferHide` 为真立即显示，为假 2 秒后重判，已回桌面或正在显示桌面则取消。
- 关键分支：系统事件（`DisplaySettingsChanged` / `UserPreferenceChanged` / `PowerModeChanged`）→ `OnShellLayoutChanged` 立即 `ReassertZOrder` 并置 `_reassertOnNextTick`。
- 关键数据转换点：`WidgetTaskFilter.TodayCandidates(TodoService.All(), 今天)` 只取未删除 + Active + 到期日 = 今天，按 `DueAt` 排序；分步折叠用 `StepCurrentSelector.Current`。

- 代码锚点：`src/easyTodo.App/Views/DesktopWidgetWindow.xaml:SetVisible`、`src/easyTodo.App/Infrastructure/WidgetTaskFilter.cs:TodayCandidates`、`src/easyTodo.App/Infrastructure/WidgetVisibilityPolicy.cs:ShouldShow`、`src/easyTodo.App/Services/DesktopZOrderService.cs:TryInitialize`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Views/DesktopWidgetWindow.xaml` | 覆盖窗 | `SetVisible`、`RaiseToTop`、`EnsureRestored`、`MinimizeToPill` | 图钉/主页/最小化三按钮、拖动贴边、单行任务、DIP 换算 |
| `src/easyTodo.App/Infrastructure/WidgetTaskFilter.cs` | 任务范围 | `TodayCandidates` | 未删除 + Active + 到期日 = 今天 |
| `src/easyTodo.App/Infrastructure/WidgetVisibilityPolicy.cs` | 可见性判定 | `ShouldShow`、`ShouldDeferHide`、`ShouldRaise` | 设置 + 前台 + 显示桌面 三输入 |
| `src/easyTodo.App/Services/DesktopZOrderService.cs` | Z 序原生库封装 | `TryInitialize`、`Register` | 失败或异常整体降级为无操作 |
| `src/easyTodo.App/Services/WidgetVisibilityService.cs` | 生命周期与策略 | Refresh、`ApplyVisibility`、`OnShowingDesktopChanged` | 2 秒隐藏去抖、1 秒对账 |
| `src/easyTodo.App/Services/ForegroundWatcher.cs` | 前台监听 | `Report`、`IsForegroundDesktop` | 桌面壳类名判定；不判定 Win+D |
| `src/easyTodo.App/Services/SettingsStore.cs` | 设置 | `WidgetEnabled`、`WidgetShowInOtherApps`、`WidgetPinned` | 位置持久化与旧字段迁移 |
| `src/easyTodo.App/ViewModels/SettingsViewModel.cs` | 设置读写 | `SaveWidget` | 保存后调 `WidgetVisibilityService.Refresh` |
| `tests/easyTodo.App.Tests/DesktopWidgetTests.cs` | 回归 | `DesktopWidgetTests` | 默认设置、旧配置迁移、置顶、按钮排列、启停生命周期 |
| `tests/easyTodo.App.Tests/WidgetVisibilityPolicyTests.cs` | 回归 | `WidgetVisibilityPolicyTests` | 三纯函数组合，含显示桌面期间保持可见 |

## 4. 数据流 / 关键流程

1. 启动按 `WidgetEnabled` 决定是否创建窗口与订阅监听；关闭时真正停止监听、轮询与窗口注册。
2. 每次可见性判定汇总三输入：设置（是否启用/是否在其他应用显示）、前台是否为桌面、是否正在显示桌面。
3. 需要显示则 150ms 淡入（关闭动画档直接落位），并按 `WidgetPinned` 抬回 Z 序；需要隐藏则 2 秒去抖后重判。
4. 显示桌面期间由桌面状态回调强制显示并还原最小化；退出后回到前台判定。
5. 任务刷新由 `TasksChangedMessage` 触发，范围固定为今天到期；圆圈点击走 `TodoService.CompleteAsync`（分步任务完成当前步骤）。

设置迁移：`WidgetShowInOtherApps = WidgetPinned || !WidgetHideWhenOtherAppActive`，旧 `WidgetHideWhenOtherAppActive` 缺省视为 `true`；新字段存在时以新值为准，`WidgetPinned` 独立控制置顶。

## 5. 对外接口

- 原生库：ZposDesktop 1.1.0（只引用原生资产，排除包内 C# 封装与 C++ targets），调用方式与降级见 [interfaces.md](../../interfaces.md)。
- 事件：`TasksChangedMessage`、桌面状态回调、系统设置/电源事件。
- HTTP / 定时任务：无（1 秒对账轮询为进程内 `Timer`）。

## 6. 配置与依赖

- settings.json：`WidgetEnabled`（默认 `true`）、`WidgetShowInOtherApps`（默认 `false`）、`WidgetPinned`（默认 `false`）、`WidgetX` / `WidgetY`（默认 `NaN`，无效时回落主屏右下）。
- 第三方：ZposDesktop 1.1.0 原生库。

## 7. 已知限制与注意事项

- 拖动结束按 20px 阈值贴边并留 8px 缝；位置失效回落主屏右下。
- 库在非显示桌面状态下会把注册窗口压到最底层并剥离置顶，因此状态变化、设置刷新、系统事件与下一拍对账时都要按 `WidgetPinned` 抬回。
- 库只能调整 Z 序，最小化窗口无法保持在桌面之上，故进入显示桌面时先还原窗口状态。
- 开启「在其他应用中显示」后，全屏应用与游戏前台也会显示组件。
- 胶囊状态不持久化，重启恢复完整卡片，胶囊回工作区右缘。
- 折叠行时间取当前步骤，不展示父任务自身时间；父任务不在候选集时步骤按普通行兜底。
- 组件仍是独立顶层窗口，没有嵌入桌面层（WorkerW）。

## 8. 业务规则

- [INV-005](../../invariants.md) —— 组件位置与状态只在本地，不进同步。

## 9. 设计理由

- [桌面组件启用与显示范围设置](../../decisions/桌面组件启用与显示范围设置.md) —— 一个开关表达不了「关闭/总显示/置顶」三种意图。
- [桌面组件只显示今日到期任务](decisions/桌面组件只显示今日到期任务.md) —— 组件定位是「今天要做什么」，未定时没有日期语义。
- [WinD 返回桌面组件可见性不再支持](decisions/WinD返回桌面组件可见性不再支持.md) —— 原定案不支持 Win+D，后由桌面状态回调推翻。
- [显示桌面时组件保持可见](decisions/显示桌面时组件保持可见.md) —— 用户按 Win+D 后组件消失，等于没有桌面组件。

## 10. 已知坑点

- [桌面组件胶囊飞出屏幕与拖拽半速晃动](../../pitfalls/桌面组件胶囊飞出屏幕与拖拽半速晃动.md) —— 坐标空间混用导致胶囊飞出屏幕与拖拽不跟手。
- [组件折叠展开逻辑子元素崩溃](pitfalls/组件折叠展开逻辑子元素崩溃.md) —— 折叠/展开搬移逻辑子元素时崩。
