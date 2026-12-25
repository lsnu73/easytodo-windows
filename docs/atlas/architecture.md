# 技术架构

最后校验：2026-12-26

## 技术栈

- .NET 10（net10.0-windows），WPF，无 WindowsAppSDK（禁用）
- CommunityToolkit.Mvvm（`[ObservableProperty]` / `[RelayCommand]` / `WeakReferenceMessenger`）
- Microsoft.Extensions.Hosting（DI 容器 + IHostedService 生命周期）
- Serilog（统一运行日志、按天滚动、保留 30 天）
- 同步：单一 `easyTodo.Sync` 模块（进程内 Kestrel、Makaretu.Dns mDNS、UDP 发现、客户端主动 SSE），Core 为平台中立 `net10.0`
- Velopack（Windows 安装、增量包与应用内更新）
- ZposDesktop 1.1.0（原生库 `ZposDesktop.dll`，只引用原生资产，提供显示桌面状态判定与窗口 Z 序托管），契约见 [interfaces.md](interfaces.md)
- AI 请求使用 `HttpClient` 直连 OpenAI 兼容端点，不引用 `Microsoft.Extensions.AI`

## 分层与依赖方向（硬约束）

```
easyTodo.App ──┐
               ├──→ easyTodo.Sync ──→ easyTodo.Core
未来 CloudHost ┘
```

- `easyTodo.Sync` 承载全部同步协议、配对、发现、SSE、防抖、LWW、游标与会话；不得引用 WPF、WinForms、App 或具体存储
- `easyTodo.Core` 为平台中立 `net10.0`：零 UI / 零 Windows 包，也不得反向引用 Sync
- App 只通过接口消费下层能力：同步经 `SyncOptions` / `ISyncTaskStore` / `SyncStatus` 接入；禁止绕过 `ITodoService` 直接读写存储或调用同步
- 同步模块边界见 [INV-024](invariants.md#inv-024)；当前代码已按该约束收口

## 目录职责

| 目录 | 职责 |
|---|---|
| `src/easyTodo.Core/Models` | TodoTask 权威模型 |
| `src/easyTodo.Core/Abstractions` | ITodoStore / ITodoService / IConflictResolver |
| `src/easyTodo.Core/TimeParsing` | 中文时间解析（纯函数） |
| `src/easyTodo.Core/Scheduling` | 提醒推导 / 重复推进 / 节假日（纯函数） |
| `src/easyTodo.Core/Relations` | 父子关系校验：单父、禁环、级联推导 |
| `src/easyTodo.Core/Sync` | 仅保留 `TasksChangedMessage` 业务变更广播 |
| `src/easyTodo.Core/Updates` | 固定 GitHub 更新源校验与自动检查策略（纯函数） |
| `src/easyTodo.Core/Storage` | JsonFileStore 全量原子写 + 收敛加载 + 保存失败事件与只读快照 |
| `src/easyTodo.Sync/` | 单一同步模块：Contracts / Protocol / Server / Client / Discovery / Composition |
| `src/easyTodo.App/Views` | 纸堆主窗、日历、画布、设置、桌面组件、分步时间线/图形、通知中心与信封 |
| `src/easyTodo.App/ViewModels` | CommunityToolkit MVVM |
| `src/easyTodo.App/Infrastructure` | 缓动曲线（CubicBezierEase）+ 程序化纹理画刷（ArtBrushes）+ 纸张阴影延迟刷新（PaperShadowUpdater）+ 桌面组件任务范围与可见性判定纯函数（WidgetTaskFilter / WidgetVisibilityPolicy）+ 全局界面缩放策略与窗口最小尺寸策略（UiScalePolicy / WindowMinSizePolicy）+ 表盘滚轮步进纯函数（DialWheel）+ 同步事务存储与适配器（Sync/：发件箱、远端写锁、缓存刷新） |
| `src/easyTodo.App/Update` | Velopack 启动钩子与更新入口接线 |
| `src/easyTodo.App/Services` | ReminderScheduler / ReminderScanPolicy / ReminderNotifications / NotificationService / TaskReminderCleanup / TrayIcon / TrayMenuText / AppRestart / WidgetVisibility / DesktopZOrder / AppLogging / CrashLogRecovery / ExitReason / AutoStart / WidgetLog / CanvasLayoutStore / Settings / UpdateService / ForegroundWatcher / Hotkey / PageNavigation / TaskExport |
| `src/easyTodo.App/Ai` | 多厂商配置收敛 / API Key 密文与凭据主密钥 / 模型列表 / 请求体分层合并 / 提示词与任务生成 |
| `tests/` | xunit + Shouldly；Core/AI/Sync 纯函数与集成测试，App 测试在 STA 线程创建真实 WPF Window/资料卷验证布局与键盘行为 |
| `scripts/` | 发布辅助脚本；`scripts/release-version.mjs` 统一更新 App 版本并创建发布提交/Tag（`--help` 打印用法，--major/--minor/--patch 累加大/中/小版本），`scripts/package-windows.mjs` 本地生成 Windows 安装包，`scripts/select_latest_tag.py` 选择最高语义版本 Tag；`.config/dotnet-tools.json` 固定 `vpk` 版本；`scripts/tests/` 使用 Python unittest 与 Node `node:test` 验证纯函数 |

## 编码约定

- 时间一律注入 `TimeProvider`（.NET 10 内置），禁用 `DateTime.Now` 直取（单测可控时钟）——App 注册 `TimeProvider` 单例，VM/服务/窗口全量注入（诊断日志行除外，2026-11-19 起已强制）
- 写路径统一走 `TodoService`：普通字段更新 → 校验 → 重算 ReminderAt → 刷 UpdatedAt/DeviceId → Save → TasksChangedMessage；提醒延期走 `SnoozeReminderAsync`，直接增加当前 `ReminderAt`，不再按规则重算
- 存储与配置加载一律"收敛式"：只丢弃、不抛错、逐条 warning，坏文件永不崩溃
- 主资源色板/字体复刻交互模型：木纹 `#6b4a2f` 系、纸 `#f7f1e1`、墨 `#33291f`、红 `#b03a3a`、绿 `#3e7a5e`、蓝 `#2f5d8a`、黄铜 `#c9a227`；标题和任务内容使用 Microsoft YaHei UI 等常规字体，正文说明可用宋体系
- 音效边界：软件内部交互保持静音；只有桌面右下角的待办提醒在实际显示时播放系统提示音，排队或重复提醒不发声
- 纸面装饰全部程序化生成（`ArtBrushes`：噪点/桌纹/横线纸/装订环），不依赖图片资源
- 纸张/详情纸阴影用 `ArtBrushes.PaperShadow` 烘焙成冻结位图（按尺寸+形态缓存）；**禁止在会动画的元素上挂实时 `DropShadowEffect`**——BitmapEffect 逐帧重算整面模糊，是切纸卡顿的根源
- 纸张过渡统一走 Choreograph（MainWindow）与 `PaperMotion`：`StandardDuration` 固定为 300ms，`CurrentDuration` 只保留关闭/完全两档并返回 0/300ms，`Scale` 用于其他全局动画；首次布局前 NaN 起点直接落位，目标值未变时不重启动画时钟。设计取舍见 [全局动画关闭与完全两档.md](features/纸堆主界面/decisions/全局动画关闭与完全两档.md)，原三档决策已废弃。
- 主窗全局缩放必须经 `UiScalePolicy.Compute` 与 `MainWindow.ApplyUiScale` 写入 `CurrentUiScale` 和 `RootGrid.LayoutTransform`，布局计算使用 `LayoutWidth`/`LayoutHeight`，独立 HWND 弹层按 `CurrentUiScale` 同步缩放与定位（INV-027）；窗口最小尺寸经 `WindowMinSizePolicy.Compute(SystemParameters.WorkArea)` 设置并要求不超过屏幕工作区（INV-028）。新增主窗元素或弹层时不得直接拿窗口外层 `ActualWidth`/`ActualHeight` 当布局坐标，见 [高分屏全局等比缩放.md](features/纸堆主界面/decisions/高分屏全局等比缩放.md)。
- 完成任务或任务提醒/截止时刻变化后的通知清理统一由 `MainWindow` 订阅 `TasksChangedMessage` 调用 `NotificationService.DeleteStaleTaskReminders`，判定收敛在纯函数 `TaskReminderCleanup.IsStale`（INV-020）；不得只在通知完成动作里删记录，否则手机同步回电脑后通知会残留。
- WPF 数值动画完成或控件卸载时必须释放动画时钟；布局动画不得长期使用 `HoldEnd`，带延迟的披露动画使用关键帧保留等待段。否则已完成的高度/位移动画会继续参与后续布局，导致滚动偏移等跨控件回归，见 [/WPF布局动画完成后残留致滚动偏移.md](features/通知中心/pitfalls/WPF布局动画完成后残留致滚动偏移.md)
- 纸面动画期间挂 `BitmapCache`（`MainWindow.CacheDuringAnimation`，PlaceSheet/PlaceDetail/StartUnfold/StartFold 入口），动画结束即移除——WPF 对旋转/缩放默认逐帧重栅格化整纸矢量内容（换纸风扇狂转的根因）；**不要改成常驻缓存**（画布拖卡/光标闪烁会变成每次失效整纸重栅格化），决策见 [切纸动画改动画期BitmapCache动态缓存.md](./features/纸堆主界面/decisions/切纸动画改动画期BitmapCache动态缓存.md)
- 任务保存失败统一由 `ITodoStore.SaveFailed` 通知 App，事件必须携带失败阶段、路径、原始异常和故障时只读 JSON 快照；应用显示原因并提供导出，导出成功前不得关闭软件。保存失败不回滚内存修改，也不发送 `TasksChangedMessage`
- **WinForms 物理像素与 WPF DIP 必须显式换算**（缩放 ≠100% 时 1 DIP = 物理/缩放系数）：WinForms `Screen` 返回物理像素，WPF `Left/Top/Width/Height` 是 DIP——跨这两套坐标赋值/比较必须经 `CompositionTarget.TransformToDevice/FromDevice`（桌面组件 `CurrentWorkArea`/`IsOnAnyScreen` 是样板）；**拖拽窗口时的位移增量禁止用窗口相对坐标**（窗口自己每帧在动，形成反馈环——半速跟随+振荡），一律用屏幕坐标。见 [/桌面组件胶囊飞出屏幕与拖拽半速晃动.md](pitfalls/桌面组件胶囊飞出屏幕与拖拽半速晃动.md)
- 桌面组件可见性由 `ForegroundWatcher`（前台窗口类名名单 `IsDesktopShellClass` + 隐藏去抖 2s）与 `DesktopZOrderService`（显示桌面状态）两路输入共同决定，判定收敛在 `WidgetVisibilityPolicy` 纯函数；设置可关闭组件或改为所有应用前台都显示，图钉只控制置顶。**显示桌面状态必须来自原生库的桌面状态回调**——Win+D 是最小化/还原切换，不产生前台切换事件，前台监听判不出来，也不要为它加 IsIconic/状态翻转去重等机制；原生回调委托必须由服务实例长期持有，被 GC 回收后原生侧回调会直接终止进程；库在非显示桌面状态下会把注册窗口压到 Z 序最底层并剥离置顶，调用方需在状态变化与系统事件后按设置抬回。设计缘由见 [/显示桌面时组件保持可见.md](features/桌面组件/decisions/显示桌面时组件保持可见.md) 与 [/桌面组件启用与显示范围设置.md](decisions/桌面组件启用与显示范围设置.md)，功能细节见 [features/桌面组件/桌面组件.md](features/桌面组件/桌面组件.md)
- 高频 UI 事件（MouseMove/Wheel/Drag/SizeChanged）处理器内**禁止同步写盘或其它重 IO**——逐帧写 JSON 会把拖动卡成幻灯片；落盘走防抖（300ms 静默后写）或交互结束时一次性写，见 [高频交互事件同步写盘卡顿.md](./features/画布视图/pitfalls/高频交互事件同步写盘卡顿.md)
- 窗口 resize 布局必须合并到 `DispatcherPriority.Render` 并调用 `ApplyLayout(animate: false)`，不得在每个 `SizeChanged` 重启动画或挂 `BitmapCache`；纸张阴影尺寸变化统一经 `PaperShadowUpdater` 延迟 120ms 刷新，缩放期间沿用旧位图，见 [窗口缩放同步重烘阴影并重启动画缓存.md](./features/纸堆主界面/pitfalls/窗口缩放同步重烘阴影并重启动画缓存.md)
- 静态缓存键绝不用 WPF Freezable/Visual 实例（Geometry/Brush 等）——它们每次重建都是新引用，同参数也永远 miss；用「决定该对象的参数组合」做指纹键，见 [/阴影缓存以Geometry实例为键内存泄漏.md](pitfalls/阴影缓存以Geometry实例为键内存泄漏.md)
- 容器级「空白点击」兜底（如纸面级联关闭）一律挂**隧道事件** `PreviewMouseLeftButtonDown` + 点击源过滤（`MainWindow.ClickRoutesItself`），禁止用冒泡 `MouseLeftButtonDown`——纸身 ScrollViewer/ButtonBase/TextBoxBase 会吞掉冒泡事件，兜底只剩头部生效（INV-010）；子控件打开新纸的处理器须 `e.Handled=true`，见 [/纸身ScrollViewer吞冒泡事件级联只在头部生效.md](pitfalls/纸身ScrollViewer吞冒泡事件级联只在头部生效.md)
- 容器内「弹层外点击自收」处理器必须放行弹层子树来源：**Popup 内容虽宿于独立 HWND，其输入事件会被 WPF 拼回宿主逻辑树路由**（PopupRoot 经 GetUIParentCore 挂回 PlacementTarget 侧），容器/纸面的 PreviewMouseDown 同样会收到弹层内的点击——按「点击来源沿可视树上溯的根是否为 Window」判定（弹层子树根是 PopupRoot 而非 Window，嵌套下拉同理），放行弹层内、只收真外部点击，否则弹层一交互即被关闭（2026-11-20 时间弹层消失根因，插桩实证；判定实现在 `DetailSheet.IsPopupSubtreeClick`，INV-012），见 [/弹层内点击被容器级外部自收误关弹层.md](features/任务详情/pitfalls/弹层内点击被容器级外部自收误关弹层.md)
- DI 注册集中在 `App.OnStartup` 的 ConfigureServices 块：**构造函数依赖声明为接口时必须有对应注册行**（如 `ITodoService → TodoService` 映射），否则 Host.StartAsync 即崩，见 [/DI接口未映射启动即崩.md](features/局域网同步/pitfalls/DI接口未映射启动即崩.md)
- code-behind `FindResource` 与新 XAML 的 `StaticResource` 只允许引用 App.xaml 应用级键；视图私有键不出其宿主 XAML（跨作用域引用运行期才崩），见 [/StaticResource跨XAML作用域启动崩溃.md](pitfalls/StaticResource跨XAML作用域启动崩溃.md)
- 画布坐标空间分离：卡片摆位/持久化用**世界坐标** `GetPosition(_canvasBoard)`（WPF 自动反变换 RenderTransform）；视口平移增量、拖拽阈值判定用**宿主屏幕坐标** `GetPosition(_canvasBoardHost)`——混用即平移反馈环漂移或按下瞬移，见 [画布手势坐标与捕获四根因.md](./features/画布视图/pitfalls/画布手势坐标与捕获四根因.md)
- 画布「按住持续移动」手势（拖卡/平移/框选/连线）一律 `CaptureMouse` 并在 `LostMouseCapture` 统一清理状态；板级用 `PreviewMouseDown/Up + e.ChangedButton` 分发左/中键（WPF 无 MouseMiddleButtonDown/Up CLR 事件）；组移统一 dx/dy 只 clamp leader；**收尾顺序=先清自身手势状态再 ReleaseMouseCapture**（释放同步触发 LostMouseCapture 兜底，先释放会把起点清掉致业务早退），见 [释放捕获同步触发LostCapture清空连线起点.md](./features/画布视图/pitfalls/释放捕获同步触发LostCapture清空连线起点.md)
- 设置资料卷摊开时的背景模糊统一以 `DeskScene` 为截取范围：`OnSettingsOpened` 用 `RenderTargetBitmap` 截一张静态快照，隐藏真实 `DeskScene`，把快照作为 `Image`（`RenderingBias.Performance` + `BitmapCache`）放在其上方；收卷移除快照并恢复真实桌面。禁止给木纹、装饰与纸堆逐个兄弟元素各挂一份效果，也不得在会动画的元素上挂实时 `BlurEffect`；设置摊开期间背景静止，快照只生成一次。设计缘由见 [/设置背景模糊.md](features/设置资料卷/decisions/设置背景模糊.md)
- 纸面展开/折叠动画用 **Clip 矩形 RectAnimation、ScaleTransform 恒 1**（render-only 不触发布局）；禁止非均匀 ScaleX/ScaleY 承载内容形变（压扁文字+收尾跳变），见 [折叠非均匀缩放压扁文字.md](./features/画布视图/pitfalls/折叠非均匀缩放压扁文字.md)
- 主窗自绘标题栏用 **WindowChrome**（普通状态 CaptionHeight=38 / 最大化 44 / GlassFrameThickness=0 / UseAeroCaptionButtons=false），禁用 `WindowStyle=None`（最大化盖任务栏）；最大化时 `UpdateExpandedChrome` 增加 6px 顶部安全内边距，避免搜索框上边框被屏幕裁切。标题带内交互元素必须设 `WindowChrome.IsHitTestVisibleInChrome="True"` 否则点击被 caption 拖拽带吞掉；任何收起标题栏的路径必须同步把 `WindowChrome.CaptionHeight` 置 0，复位时按窗口状态恢复。全局 UI 动画由 `MainWindow.AnimationMode` 分为关闭/完全两档，`AnimationsEnabled` 为关闭档的兼容判定；新增主窗级动画一律走统一入口（Choreograph、`PaperMotion.Scale` 等）并判断开关，禁止绕过入口各写各的 BeginAnimation
- Velopack 启动钩子必须在 `Program.Main` 的 WPF 启动逻辑前执行；应用更新源只读取构建时注入的 `AssemblyMetadata("RepositoryUrl")`，不提供用户可配置更新源。发布流程见 [features/自动更新/自动更新.md](features/自动更新/自动更新.md)
- 版本号只通过 `scripts/release-version.mjs` 修改；发布 Tag 必须与 `src/easyTodo.App/easyTodo.App.csproj` 的 `<Version>` 一致，发布工作流会在构建前校验。禁止只手工打 Tag 而不更新源码版本。
- 「内存缓存+落盘」存储写路径同一步更新内存投影与磁盘（INV-011，`CanvasLayoutStore.Save`）；只写盘不改内存 = UI 静默读旧数据
- 活页纸列表行距对齐（任务6，2026-11-21 实测增距）：列表行（BuildItemRow）一行恒 **42px** = `ArtBrushes.LooseLeafPitch`（单行标题省略号，芯片右移），分组头/chainhide 同取 42px（原 28px，用户口径「行高增加 1/2」，行数增减只动该常量）；横格画在**滚动内容背景**（`StackPanel.Background = LooseLeafRuling`）随内容走，行恒坐线——新增列表类纸面照此办理，禁止再叠静态横格层（双层画重）；列表内容左缘 ≥66 让开 46px 朱红装订线、右缘 26（原型 .pc）
- 对「刚被同步重建、尚未完成 Loaded」的元素禁做坐标计算（`TransformToVisual` 等）：数据广播（TasksChangedMessage）会在记下/更新瞬间同步重建控件树，新元素未挂入呈现树时与主窗「不共享共同的上级」直接抛 InvalidOperationException——此类坐标动画一律延迟 `DispatcherPriority.Loaded` 执行并判 `IsLoaded`，见 [/同步重建未Loaded元素TransformToVisual崩溃.md](features/纸堆主界面/pitfalls/同步重建未Loaded元素TransformToVisual崩溃.md)
- 任务变化广播（`TasksChangedMessage`）可能在后台线程发出（详情纸防抖保存、同步回拉刷新缓存）。任何修改 `ObservableCollection` 或 UI 绑定属性的消费方必须先把回调切回 UI 线程（`Application.Current?.Dispatcher` 判 `CheckAccess` 后 `BeginInvoke`），禁止在处理器里直接重建集合；见 [features/纸堆主界面/pitfalls/后台任务广播刷新界面集合需切回UI线程.md](features/纸堆主界面/pitfalls/后台任务广播刷新界面集合需切回UI线程.md)
- 运行日志统一使用 Serilog，禁止在业务代码中直接调用 `Console.WriteLine`。调试、操作信息、警告和错误分别使用 `Log.Debug/Information/Warning/Error`，异常必须传入对应 Log 方法以保留堆栈。日志写入 `%APPDATA%\easyTodo\logs\easyTodo-.log`，按天滚动、单文件 10 MB、保留 30 天；不得记录 API Key、Bearer Token、配对码或任务标题。日志文案一律使用中文完整句，技术参数写在句内，不写 `key=value` 式英文诊断串；Microsoft Hosting/Kestrel 的英文 Info 由 `MinimumLevel.Override("Microsoft", Warning)` 收敛，详见 [features/运行日志/运行日志.md](features/运行日志/运行日志.md)
- 异常捕获必须覆盖三类托管入口：`DispatcherUnhandledException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`；`UnobservedTaskException` 除记录日志外还必须发布系统错误通知，禁止只写日志。禁止丢弃可能失败的后台任务：fire-and-forget 的 `Task.Run`/`RunAsync` 必须自带 try/catch 或挂 fault 续接；启动阶段需要确认结果的后台服务（如 Kestrel 绑定端口）必须 `await` 启动结果并可上报失败，不得用 `_ = RunAsync` 吞掉。底层严重异常由 `FirstChanceException` 过滤记录。`Environment.FailFast`、原生崩溃和强制结束不会触发托管事件，也不执行 `finally`，不得假设 `OnExit` 一定运行；异常退出信息必须依靠会话标记在下次启动时从 Windows 事件日志导入，见 [features/运行日志/运行日志.md](features/运行日志/运行日志.md)。端口绑定被未观察任务吞掉的案例见 [/Kestrel绑定失败被未观察任务吞掉.md](pitfalls/Kestrel绑定失败被未观察任务吞掉.md)
- TextBox 文本改写必须与输入法组合解耦：禁止在 `TextChanged` 或输入法组合事件处理栈内同步改写 `TextBox.Text` 或切换焦点；批量文本输入后的截断、拆分必须延迟到当前输入事件结束后执行，并在提交前用纯函数再计算一次。违反时 WPF `TextStore` 会触发 `Invariant.FailFast` 直接终止进程，见 [pitfalls/2026-12-06-输入法批量提交触发WPF-FailFast闪退.md](pitfalls/输入法批量提交触发WPF-FailFast闪退.md)
- 全局异常日志安全网：App.OnStartup 挂 `DispatcherUnhandledException` + `AppDomain.UnhandledException`，分别写 Error/Fatal 并保活；诊断日志使用 Serilog 时间戳，豁免 TimeProvider 约定
- 纯代码控件（`SettingsDocumentsOverlay` / `TitleSearchBox` / `EnvelopeOverlay`(已删)，无 XAML）跨宿主搬移必须 INV-009 先断旧宿主再挂新宿主（2026-11-23 起搜索框常驻标题栏、不再与档案袋封口移宿，该场景随资料卷改版终结，规则仍适用于新浮层）；它们引用的资源只允许 App.xaml 应用级键（StaticResource 跨作用域坑同前）
- 键盘链路硬规则（2026-11-27，见 [features/快捷键/快捷键.md](features/快捷键/快捷键.md)）：① 修饰键与实体键必须完全相等才命中，额外 Shift 或其他修饰键不触发；② 带 Alt 的组合 WPF 把实体键报成 `Key.System`，判定与录入都必须 `e.Key == Key.System ? e.SystemKey : e.Key` 还原；③ `Popup` 是独立 HWND，窗级 `PreviewKeyDown` 隧道够不到弹层内部——需要在弹层打开时可键盘操作的控件，必须同时挂窗级隧道与弹层根元素隧道（`TitleSearchBox.HandleNavKey` 双入口模式）；④ 页面数字直达同时接受顶部数字行 `D0–D9` 与小键盘 `NumPad0–NumPad9`，文本框聚焦时输入优先，裸数字不得绑定给自定义动作；上层浮层要吞背景交互时用透明命中遮罩（`Background=Transparent`，非 `null`）
- 前置要求 DAG（任务3）：2026-11-21 起前置边放宽为任意两任务（画布跨树连线可建，禁自引用/重复/缺失/墓碑/环），读写路径经 `PrerequisiteGraph.ValidateSetPrerequisites` / `TodoService.SetPrerequisitesAsync`（INV-013）；解锁计数口径「直接前置 ∪ 父祖先链」被测试钉死（PrerequisiteGraphTests 截图用例），改口径先改测试
- 同步实现只允许存在于 `easyTodo.Sync`（INV-024）：App 侧只允许设置映射、事务型任务存储与同步适配、`TasksChangedMessage`/网络恢复转发和界面展示；不得在 App 重写配对、SSE、LWW 或游标
- 同步协议字段命名固定：HTTP JSON 一律 camelCase（手机端严格解析），UDP 发现报文一律 snake_case；改字段名必须同时改两端并补契约测试（`Protocol_json_uses_camel_case_field_names`）。当前协议版本为 3
- 同步数据端点保持 fail-closed：`/sync`、/events、`/heartbeat`、`/disconnect` 必须 Bearer 鉴权；主机只存 Token 哈希并绑定设备；PIN、Token、证明与任务标题不得进入日志
- 本地任务变化先写入发件箱再写任务表，客户端只上传发件箱并在主机响应后确认；禁止再用“任务表与上次快照的差异”推断哪些变更已同步。主机消费本地发件箱与 `/sync` 合并必须在同一任务写锁内读取、修改和保存
- 同步应用远端结果时通过事务型存储远端写入口保存，不得产生新的发件箱操作；刷新界面使用带 FromSync 标记的 `TasksChangedMessage`，同步桥不得把它识别为本地编辑
- 本地变更统一 30 秒防抖（`SyncProtocol.LocalChangeDebounceSeconds`）：客户端上传发件箱、主机消费发件箱共用该窗口；手动同步、网络恢复、收到新 revision、首次连接不等防抖
- 主机操作日志只用于启动时重放并压实到任务表，任务表是检查点；日志清空后不承担长期审计。新增同步写路径必须先写任务表检查点，再补齐日志尾部
- 记录级 LWW 合并可能产生「引用已删除前置」的悬空边：任务视图、画布背纸与详情时间线消费前置闭包时必须跳过缺失节点，不得用 `First` 直接取，见 [pitfalls/2026-12-02-同步回拉悬空前置导致列表刷新崩溃.md](pitfalls/同步回拉悬空前置导致列表刷新崩溃.md)
- Style/DataTrigger 会改写的依赖属性禁止再在元素上写本地属性值：本地值优先级最高，会静默压过触发器 Setter（时间线圆点时 `StrokeDashArray` 写成 XML 属性导致 DataTrigger 的 `{x:Null}` 永不生效、已完成节点仍显示虚线——2026-11-21 实测）；这类属性一律只放 Style 默认 Setter，见 [/WPF本地值压过样式触发器.md](features/任务详情/pitfalls/WPF本地值压过样式触发器.md)

## 配置项

见 [system-resources.md](system-resources.md)（实际写入路径、凭据、端口与清理）与开发文档 §14（配置语义总表）。AI 端点、认证、模型与思考档位由 %APPDATA%\easyTodo\config\providers.json 驱动，第三方契约见 [interfaces.md](interfaces.md)。自动更新设置保存在 settings.json 的 `AutoCheckUpdates` / `LastUpdateCheckAt`；GitHub 仓库地址由构建元数据 `RepositoryUrl` 提供。同步设置字段（`Role` / `SyncDeviceId` / `SyncStoreId` / `SyncHostUrl` / `SyncHostPort` / `SyncToken` / `SyncManualDisconnect`）与三个同步状态文件见 [features/局域网同步/局域网同步.md](features/局域网同步/局域网同步.md)。
