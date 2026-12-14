# 设置资料卷

- 最后校验：2026-12-13
- 状态：已上线

## 1. 业务需求

- 使用角色：要改同步、桌面组件、AI、快捷键或版本信息的用户。
- 使用场景：点标题栏设置图标或 `Ctrl+Alt+S`，主窗内摊开五张资料卷；AI 模型需更多空间时从 AI 卷右侧再叠一张。
- 解决的问题：独立设置弹窗会遮住纸堆语境；若背景不处理，设置页与纸堆抢视线；若正文不滚动，小窗口下内容被裁。
- 成功标准：五卷可点预览/数字直达；卷一摊开背景整体模糊且不压暗；正文可滚（滚动条隐藏）；新增项重建正文后滚动位置不丢。

分卷：**同步连接 / 桌面组件 / AI 任务生成 / 快捷键 / 关于**。

## 2. 入口与调用链

- 入口：标题栏设置图标 / `Ctrl+Alt+S` → `MainWindow.ToggleSettings` → `SettingsDocumentsOverlay.Toggle`（`Open` / `Close` 统一用 `PaperMotion.CurrentDuration`；`Opened` 在飞行动画开始前触发）。
- 背景链：`Opened` → `MainWindow.OnSettingsOpened` → `ShowSettingsBackdropBlur`（`RenderTargetBitmap` 截 `DeskScene` → 隐藏真实桌面 → 静态 `Image` 加模糊）；`Closed` → `HideSettingsBackdropBlur` 恢复真实桌面。
- 布局链：`SettingsDocumentsOverlay.ApplyLayout` 双模式固定槽位（中央纸最大 620×可用高；宽窗 ScatterSlots、窄窗 SideSlots；z：中央 60 / 预览 10+卷号 / 模型级联 65）。
- 切换链：点预览 / 搜索结果 / 页面数字 → `ShowCategory` → `BringToFront`；`BuildFrontBody` 按卷建正文，`ApplyModeTo` 给中央卷完整表单、给预览卷打孔带 + 「资料 · 0X」编号 + 静态骨架条。
- 设备刷新链：`SyncUiService.PairedDevicesChanged` → `OnPairedDevicesChanged`（同步页居中时重建 `PairedDevicesPanel`，只替换设备列表节点）。
- 存档链：`ScheduleSave`（文本 500ms 防抖）→ `ShowSaved`（页眉存档注记）→ `FlushSave`（离开前落盘）。
- AI 级联：`OpenAiModelDetail` / `BeginAddModel` / `BeginEditModel` → `BuildAiDetailBody`；`CloseAiCascade` 先保存草稿再播反向动画；`RefreshFrontContent` / `RefreshAiDetailContent` → `SetBodyContent` 重建前记 `VerticalOffset`，`Loaded` 时恢复并夹到可滚动范围。
- 关键数据转换点：`CheckPort` = `SyncHostPort.TryParse` + `PortOccupancyProbe.Check` + `PortOccupancyText.Describe`；校验失败禁用确定并显示原因。

- 代码锚点：`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:Categories`、`src/easyTodo.App/Views/PaperInputDialog.cs:PaperInputDialog`、`src/easyTodo.App/Infrastructure/Sync/PortOccupancy.cs:PortOccupancyProbe.Check`、`src/easyTodo.App/Infrastructure/Sync/SyncUiService.cs:ConnectedDevices`

## 3. 涉及文件

| 文件 | 角色 | 关键符号 | 依赖与备注 |
|---|---|---|---|
| `src/easyTodo.App/Views/SettingsDocumentsOverlay.cs` | 资料卷本体 | `Categories`、`ApplyLayout`、`ShowCategory`、`BuildFrontBody`、`ApplyModeTo`、`FieldRow`、`ToggleRow` | 五卷分类、槽位、档案纸、纸片按钮、滚动恢复 |
| `src/easyTodo.App/Views/PaperInputDialog.cs` | 纸面输入弹窗 | `PaperInputDialog` | 设备名与端口共用；实时校验、回车确定、Esc 取消 |
| `src/easyTodo.App/Infrastructure/Sync/PortOccupancy.cs` | 端口占用检测 | `PortOccupancyProbe.Check`、`PortOccupancyText.Describe` | 先查 TCP 属主表，再独占绑定兜底 |
| `src/easyTodo.App/Infrastructure/Sync/SyncUiService.cs` | 同步界面门面 | `ConnectedDevices`、`PairedDevicesChanged` | 只转发设置与请求，不含协议逻辑 |
| `src/easyTodo.App/ViewModels/SettingsViewModel.cs` | 设置状态 | `SaveWidget`、AI 草稿 | 同步、AI、组件、通知、更新、开机自启动 |
| `src/easyTodo.App/Services/SettingsStore.cs` | 持久化 | `WidgetEnabled`、`WidgetShowInOtherApps`、`AutoStartEnabled` | 旧配置迁移、快捷键与页面数字 |
| `src/easyTodo.App/Services/PageNavigationService.cs` | 页面数字 | Targets | 五卷设置目标与七张待办纸 |
| `src/easyTodo.App/MainWindow.xaml` | 桌面场景容器 | `DeskScene` | 设置背景快照的唯一截取范围 |
| `tests/easyTodo.App.Tests/SettingsDocumentStyleTests.cs` | 视觉回归 | `SettingsDocumentStyleTests` | 五卷分类、不透明纸面、四孔、骨架宽度、开关行、滚动 |
| `tests/easyTodo.App.Tests/AiSettingsEditingTests.cs` | AI 编辑回归 | `AiSettingsEditingTests` | 滚动偏移保持、二次删除、参数与档位编辑 |

## 4. 数据流 / 关键流程

1. 打开：先截 `DeskScene` 静态位图 → 隐藏真实桌面 → 显示性能优先的模糊 `Image` → 播放纸张飞行（背景全程不重绘）。
2. 布局：中央纸 620×可用高，三张预览散落（左右空档不足时压到上下条带）；z 序按卷号固定。
3. 编辑：文本 500ms 防抖存档，页眉显示存档注记；正文可重建（换卷、AI 参数/档位变化），重建后恢复滚动偏移。
4. 同步页：角色两段式（主机/客户端各配按钮、右对齐）；本机设备改名走 `PaperInputDialog`；本机 IP 只读 `IP:端口` + 复制 + 修改端口弹窗（1–65535、占用检测、占用时显示程序名并阻止提交）；已连接设备只含 SSE 活跃会话，断开即移除。
5. 关于页：更新按钮自述状态（检查更新 / 正在检查 / 已是最新（3 秒后退回）/ 更新 vX.Y.Z / 下载中 N% / 点击安装 / 检查失败，重试 / 当前不是安装版）；程序目录与数据目录各带复制。
6. 快捷键页：`BuildHotkeyBody` 两列装箱（≥400px 双列），恢复默认固定在页眉，结果注记固定在页脚，整页纵向滚动。

删除需确认：厂商、模型、参数与思考档位首次显示「删除」，二次点击显示「再点删除」并执行。

## 5. 对外接口

- 事件：`Opened`、`Closed`、`PairedDevicesChanged`。
- 服务：`SettingsViewModel`（读写设置）、`SettingsStore`（落盘）、`PageNavigationService`（数字直达）、`HotkeyService`。
- HTTP / 定时任务：无。

## 6. 配置与依赖

- settings.json：`WidgetEnabled`、`WidgetShowInOtherApps`、`WidgetPinned`、`AutoStartEnabled`、`Hotkeys`、`PageHotkeys`、`SyncHostPort` 等。
- 注册表：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `easyTodo` 值（无需管理员）。
- 第三方：ZposDesktop、Kestrel 见对应功能；无新增。

## 7. 已知限制与注意事项

- 新增设置节需同步 `Categories`、`BuildXxxBody` 与 `SettingsStore`；旧 `SettingsWindow` / `SettingsView` 已删除，不再保留。
- 散落与条带槽位按五卷手工调优；极端小窗下被中央纸遮住的预览不可点击。
- 背景快照在开卷期间冻结：后台任务变化或窗口缩放不重截，缩放由位图拉伸承担。
- 「已连接设备」只显示当前 SSE 会话，离线设备无法在设置页撤销。
- 端口修改只写 settings.json，需重启后 Kestrel 与发现广告才用新端口；端口被占用时应用仍启动，主机保持未监听并提示。
- 端口占用检测读本机 IPv4 TCP 连接表；读取失败退回独占绑定，只能判「不可用」，给不出程序名。
- 滚动条固定隐藏，长内容只能靠滚轮/触控板/键盘翻页。
- 开机自启动写 Run 键；Windows「启动应用」中手动禁用后，应用不会强行覆盖。

## 8. 业务规则

- [INV-008](../../invariants.md) —— 烘焙阴影白底必须与纸面轮廓同形（档案纸轮廓）。
- [INV-019](../../invariants.md) —— 开合、换位、AI 级联统一读 `PaperMotion`，完全档 300ms。
- [INV-017](../../invariants.md) —— 界面不得使用手写字体，设置页统一常规字体。

## 9. 设计理由

- [设置资料卷取代档案袋与内联编辑](../../decisions/设置资料卷取代档案袋与内联编辑.md) —— 开合只认设置入口，内联编辑改为摊开的资料卷。
- [设置资料卷档案纸视觉](decisions/设置资料卷档案纸视觉.md) —— 档案纸 + 打孔 + 档号承载「资料」隐喻。
- [设置背景模糊](decisions/设置背景模糊.md) —— 实时模糊卡顿，改静态快照 + 隐藏真实桌面。
- [页面数字直达取代左右键循环](../../decisions/页面数字直达取代左右键循环.md) —— 设置层与待办层各自数字命名空间。
- [快捷键页紧凑索引与自适应分页](../../decisions/快捷键页紧凑索引与自适应分页.md) —— 索引按功能分块装箱（分页部分已被整页滚动取代）。

## 10. 已知坑点

- [设置正文重建后滚动位置回到顶部](../../pitfalls/设置正文重建后滚动位置回到顶部.md) —— 重建正文不记偏移，用户编辑时被弹回顶部。
- [设置正文缺少滚动容器导致内容被裁切](../../pitfalls/设置正文缺少滚动容器导致内容被裁切.md) —— 窗口缩小后正文直接裁掉。
- [设置层左右键穿透切背景待办纸](../../pitfalls/设置层左右键穿透切背景待办纸.md) —— 按键穿透到背后的待办纸。
- [Alt 组合键实体键报成 KeySystem](../快捷键/pitfalls/Alt组合键实体键报成KeySystem.md) —— 录制快捷键时 Alt 组合永远录不到。
