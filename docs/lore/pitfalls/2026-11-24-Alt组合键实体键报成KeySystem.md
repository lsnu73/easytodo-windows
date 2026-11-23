# Alt 组合键的实体键被 WPF 报成 `Key.System`，自定义快捷键全线失效

- 首次出现：2026-11-24
- 影响范围：`MainWindow.OnPreviewKeyDown` 里所有快捷键命中判定 + 资料卷「快捷键」录入器——表现为 `Ctrl+F` 能用、`Ctrl+Alt+S`/`Ctrl+Alt+A` 永远不触发；录入时按 `Ctrl+Alt+S` 存下来的键位显示成「Ctrl+Alt+System」
- 复现条件：只要组合键里含 **Alt**，`e.Key` 就不再是实体键

## 表象

用户报「Ctrl+Alt+S 打不开设置」。排查链：

- `HotkeyService.Matches` 单看逻辑没问题（`Ctrl+Alt+S` 与表里默认值字面一致）；
- 打印命中现场发现 `Keyboard.Modifiers == Control|Alt` 正确，但 `e.Key == Key.System`，`e.SystemKey == Key.S`；
- 同一批缺陷还有另一处：早期 `HotkeyHit` 里为「避免打断打字」写的守卫 `if ((mods & (Control|Alt)) != None) return false;` —— 它把**所有** Ctrl/Alt 组合直接判负，所以 `Ctrl+F` 也一起哑掉。两个缺陷叠在一起，看起来像「自定义快捷键根本没接上」。

## 根因

WPF 对 Alt 的处理走系统菜单通道：按住 Alt 时按下的键，`KeyEventArgs.Key` 统一给出 `Key.System`，真实按键挪到 `KeyEventArgs.SystemKey`。这是 Win32 `WM_SYSKEYDOWN` 语义的映射，不是 easyTodo 的 bug。因此任何以 Alt 为成员的快捷键，判定与录入都必须显式还原实体键，否则比较的是 `System` 这个占位枚举。

而 `Key.System` 的陷阱在于**它是个合法枚举值**：`Format(mods, Key.System)` 会正常产出字符串「Alt+System」，录入器不会报错，用户看到的是「我按 Ctrl+Alt+S 录进去了，但键位标签写着 Alt+System，而且不管按什么都不触发」——静默错位，比抛异常难查。

## 已采用的修复

1. 分发侧统一走一个入口做还原（`src/easyTodo.App/MainWindow.xaml.cs:3666`）：
   ```csharp
   var key = e.Key == Key.System ? e.SystemKey : e.Key;
   ```
   `HotkeyHit` 改为接 `KeyEventArgs`（原来接 `Key`），调用点全部跟着改，避免新代码又传裸 `e.Key`。
2. 录入侧同样还原（`SettingsDocumentsOverlay.OnCaptureKey :783`），并且**修饰键判定也要用还原后的键**——否则 `IsModifierKey(Key.System)` 判假，纯 Alt 组合会被当成实体键存下来。
3. 删掉 `HotkeyHit` 的 Ctrl/Alt 拦截守卫，改成把 `IsTextInputFocused()` 传给 `Matches` 的 `textInputFocused` 参数：**只在文本输入态**忽略裸键，组合键一律照判。

## 复发防护

- **编码约定**（已写进 [atlas/architecture.md](../../atlas/architecture.md) 键盘条）：本项目凡读 `KeyEventArgs` 做键位比较，必须先 `e.Key == Key.System ? e.SystemKey : e.Key`；新增键位判定一律经 `HotkeyHit` / `HotkeyService.Matches`，不要在调用点自己比 `e.Key`。
- 录入与命中是**两处独立代码**，改一处必须同步另一处，否则会出现「录得到但触发不了」或「触发得了但显示成 System」。
- Core 单测覆盖不到（这是 WPF 输入层行为）；回归验证方式：在资料卷里把某动作改绑成 `Ctrl+Alt+Q`，保存后看标签是否显示 `Q` 而不是 `System`，再按一次看是否触发。

## 相关功能代码

- 功能文档：[atlas/features/快捷键.md](../../atlas/features/快捷键.md)
- 触发位置：`src/easyTodo.App/MainWindow.xaml.cs:3666`（HotkeyHit）、`src/easyTodo.App/Views/SettingsDocumentsOverlay.cs:783`（OnCaptureKey）
- 决策背景：[decisions/2026-11-24-快捷键固定链与可改绑动作分层.md](../decisions/2026-11-24-快捷键固定链与可改绑动作分层.md)
