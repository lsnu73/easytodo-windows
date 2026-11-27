# 引用详情纸里定义的样式键，主窗构造 / 设置窗打开时崩「未找到 PopSmallBtn 资源」

- 首次出现：2026-11-19
- 影响范围：MainWindow（BuildAddBar，启动即崩）与 SettingsWindow（点击「设置」即崩）
- 复现条件：code-behind `FindResource("键")` 或新 XAML `StaticResource 键` 引用了只在**某个 UserControl 资源字典**里定义的键

## 表象

```
System.Windows.ResourceReferenceKeyNotFoundException: 未找到"PopSmallBtn"资源。
   at easyTodo.App.MainWindow.BuildAddBar(...)          // code-behind FindResource，启动即崩
——以及——
System.Windows.Markup.XamlParseException: 在"StaticResourceExtension"上提供值时引发了异常
 ---> System.Exception: 无法找到名为"PopSmallBtn"的资源。资源名称区分大小写。
   at easyTodo.App.Views.SettingsWindow.InitializeComponent()  // XAML 加载，点击才崩
```

## 根因

`PopSmallBtn` / `PopOption` 定义在 `DetailSheet.xaml` 的 UserControl.Resources 里——**作用域仅 DetailSheet 内部**。应用级资源在 `App.xaml`（BrassBtn/GhostBtn 等）。新写的 code-behind / XAML 以为这些键全局可用；编译不报错（键是字符串），运行期才炸。两个变体症状不同：`FindResource` 在构造主窗时崩（启动即死），XAML `StaticResource` 在加载目标视图时崩（交互才死），后者更隐蔽。

## 已采用的修复

MainWindow.BuildAddBar 的 AI 按钮与旧 SettingsView.xaml 三处：`PopSmallBtn` → 应用级 `GhostBtn`。SettingsView 已于 2026-11-27 随旧设置窗一起删除，本条保留历史根因和通用防护规则。

## 复发防护

- 静态交叉核对脚本（已实测）：收集 `App.xaml` + `MainWindow.xaml` 的 `x:Key` 定义集合，扫描全部 code-behind `FindResource("...")` 与 XAML `{StaticResource/DynamicResource ...}` 引用集合，差集非空即隐患。新增视图/窗口时跑一遍。
- 经验：**code-behind 与新建 XAML 只允许引用 App.xaml 应用级键**；视图私有键（PopSmallBtn 等）不出其宿主 XAML。

## 相关功能代码

- 功能文档：[atlas/features/AI任务生成.md](../../atlas/features/AI任务生成.md)、[atlas/features/桌面组件.md](../../atlas/features/桌面组件.md)
- 触发位置：`src/easyTodo.App/MainWindow.xaml.cs:1406`、旧 `src/easyTodo.App/Views/SettingsView.xaml:46`（文件已删除）
