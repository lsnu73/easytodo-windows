# 输入法批量提交触发 WPF FailFast 闪退

- 首次出现：2026-12-06
- 影响范围：添加代办输入区标题框；使用会把整段语音整理后一次提交的第三方语音输入法时触发
- 复现条件：标题框已接近或达到 20 字上限，语音输入法在输入法组合结束阶段一次性提交超过 20 字的整段文本，触发 `TextChanged`

## 表象

应用直接退出，没有写入应用日志；Windows 事件查看器记录：

- `.NET Runtime` 事件 1025/1026：`The application requested process termination through System.Environment.FailFast`
- 堆栈：`MS.Internal.Invariant.FailFast` ← `System.Windows.Documents.TextStore.SetFinalDocumentState` / `HandleCompositionEvents` / `OnEndComposition`
- WER：`APPCRASH`，故障模块 `WindowsBase.dll`，异常代码 `0x80131623`

Windows 自带 Win+H 逐字提交时几乎不会单次超过 20 字，因此不触发。

## 根因

标题超过 20 字时，`TextChanged` 处理器在输入法/文本存储的处理栈内同步改写 `TitleInput.Text`，随后把焦点切到细节框。此时 WPF `TextStore` 仍在处理输入法组合，同步改写与焦点变化破坏了其内部不变量，`Invariant.FailFast` 直接终止进程。

`Environment.FailFast` 不会触发 `DispatcherUnhandledException` 或 `AppDomain.UnhandledException`，也不会执行 `finally`，所以应用日志没有记录，`OnExit` 也没有机会运行。

## 已采用的修复

- 使用 `TextCompositionManager` 的 `PreviewTextInputStart` / `PreviewTextInput` 记录输入法组合状态；
- 组合期间只记录超长，不修改 `TextBox.Text`、不切换焦点；
- 组合结束后把拆分延迟到 `DispatcherPriority.Background`，避免在当前输入事件栈内重入文本存储；
- `CreateDraft` 提交前用纯函数 `SplitOverflow` 再计算一次，避免拆分尚未执行时标题超长或细节丢字；
- 输入法组合开始/结束、准备拆分与拆分完成写入 Debug 面包屑日志，仅记录长度，不记录标题内容。

## 复发防护

- INV-025：禁止在 `TextChanged` 或输入法组合事件处理栈内同步改写 `TextBox.Text` 或切换焦点。
- `tests/easyTodo.App.Tests/TaskComposerTitleLimitTests.cs` 覆盖标题边界与溢出拆分纯函数；`TaskComposerTests` 覆盖延迟拆分后的标题/细节与解析结果。
- 应用启动时通过会话标记发现异常退出，并在下次启动导入 Windows 事件日志中的崩溃堆栈，见 [../decisions/2026-12-06-异常退出检测与系统崩溃记录导入.md](../decisions/2026-12-06-异常退出检测与系统崩溃记录导入.md)。

## 相关功能代码

- 功能文档：[atlas/features/添加代办.md](../../atlas/features/添加代办.md)、[atlas/features/运行日志.md](../../atlas/features/运行日志.md)
- 触发位置：`src/easyTodo.App/Views/TaskComposerOverlay.xaml.cs:137`（`OnTitleTextChanged`）