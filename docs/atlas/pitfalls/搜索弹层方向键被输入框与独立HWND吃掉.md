# 搜索弹层的 ↑/↓ 没反应：TextBox 吃掉导航键 + Popup 是独立 HWND 收不到窗级隧道

- 影响范围：`TitleSearchBox` 结果弹层——主窗唯一的「列表型浮层」，同类浮层以后都会踩
- 复现条件：输入搜索词出结果 → 按 ↑/↓，高亮不动；但鼠标悬停/点击是好的

## 表象

用户口径「搜索上下键并未生效，点击上/下按键不会选择结果项」。第一版实现里导航处理挂在 `_input.KeyDown`，看着没问题，实测却完全不动。

## 根因（两层，缺一不可）

1. **`TextBox` 自己先把 ↑/↓ 用掉了**。WPF 的 `TextBox` 在 **TextInput/KeyDown 内部处理**里消费光标移动键，冒泡 `KeyDown` 到宿主时事件常已被处理；挂 `_input.KeyDown` 判 `e.Key == Key.Up` 在很多情况下根本收不到，或收到时 `e.Handled` 已 true。正确做法是在**隧道阶段**（`PreviewKeyDown`）拦，或者干脆不依赖输入框的事件。
2. **`Popup` 是独立 HWND（PopupRoot）**。弹层一旦打开、焦点落进弹层里的行元素，主窗的 `Window.PreviewKeyDown` 隧道**到不了**——两个 HWND 各自有输入队列。于是「只在主窗挂一份隧道」的写法表现为：焦点还在输入框时方向键有效，鼠标移动过弹层之后就失效。这与本仓库提醒弹窗那条「弹层是独立 HWND，失焦即收要显式处理」是同一条物理事实的两个侧面。

## 已采用的修复

把导航逻辑收成一个纯函数，**两个入口都调它**（`src/easyTodo.App/Views/TitleSearchBox.cs`）：

```csharp
public bool HandleNavKey(Key key) // ↑/↓ 移动高亮 + Enter 激活；命中返回 true
```

- 入口一：主窗窗级隧道 `MainWindow.OnPreviewKeyDown ` → `if (TitleSearch.PopupOpen && TitleSearch.HandleNavKey(e.Key)) e.Handled = true;`
- 入口二：弹层根元素自挂隧道 `TitleSearchBox ` `popupBorder.PreviewKeyDown += (_, e) => { if (HandleNavKey(e.Key)) e.Handled = true; };`

配套：`SetResults` 时默认高亮第 0 条，鼠标 `MouseEnter` 同步写 `_selectedIndex`——这样键盘与鼠标看到的是同一个选中状态，不会出现「鼠标指着一行、回车打开了另一行」。`_input.KeyDown` 里只保留 Esc（先清字再收弹层），导航键不再重复处理。

## 复发防护

- **约定**：任何要在浮层里做键盘导航的控件，处理函数写成公开纯方法，**同时**挂宿主隧道与浮层根隧道两处；只挂一处必然在某个焦点状态下失效。测试用例是「先用鼠标划过结果行，再用 ↑/↓」——这一步专门打独立 HWND 那个坑。
- `PreviewKeyDown` 要能拿到已 Handled 的事件时用 `AddHandler(..., handledEventsToo: true)`（本仓库快捷键录入器 `BeginCapture ` 同款）。
- 这类失效 **Core 单测覆盖不到**（纯 WPF 输入路由），也很容易被「焦点在输入框」的手测误判为已修复；交给用户实机验证时在文档里写明这条检查动作。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/纸堆主界面/README.md](../features/纸堆主界面/README.md)（搜索框调用链）、[atlas/features/设置资料卷.md](../features/设置资料卷/README.md)（设置条目检索同一弹层）
- 触发位置：`src/easyTodo.App/Views/TitleSearchBox.cs:HandleNavKey`（HandleNavKey）、（弹层隧道）、`src/easyTodo.App/MainWindow.xaml.cs`（窗级隧道）
