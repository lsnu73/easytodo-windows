# WinForms 混用与 Toolkit 包的编译期怪癖

- 首次出现：2026-11-18
- 影响范围：easyTodo.App（同时启用 `<UseWPF>` 与 `<UseWindowsForms>`）的编译与 NuGet 包选型
- 复现条件：App csproj 启用 UseWindowsForms；或引用 Microsoft.Toolkit.Uwp.Notifications 7.1.3

## 表象（两条独立怪癖）

1. 启用 `UseWindowsForms` 后：`Application`/`TextBox`/`Timer` 等类型在 WPF 代码里报 CS0104 二义性；同时 **WindowsDesktop SDK 会静默移除 `System.IO` / `System.Net.Http` 的隐式 using**——`File`/`Path`/`HttpClient` 报 CS0103「不存在」，即使其他项目同样写法正常。
2. `Microsoft.Toolkit.Uwp.Notifications 7.1.3` 在 `net10.0-windows` 下：`ToastContentBuilder.Show()`、`ToastNotificationManagerCompat` 等成员不可用（该包按 `net5.0-windows10.0.17763` 目标筛选资产，.NET 10 未命中），编译报 CS0246/CS1061。

## 根因

1. WindowsDesktop SDK 在 `UseWindowsForms=true` 时改写全局隐式 using 集合（移除 System.IO/System.Net.Http），属 SDK 文档化但极反直觉的行为。
2. Toolkit 7.1.3（2021 年）资产目标框架不覆盖 .NET 10 的 windows TFM 解析路径。

## 已采用的修复

1. csproj 显式补回：`<Using Remove="System.Windows.Forms" />`、`<Using Remove="System.Drawing" />`、`<Using Include="System.IO" />`、`<Using Include="System.Net.Http" />`（见 `src/easyTodo.App/easyTodo.App.csproj`）。
2. Toast 整体降级为 stub（应用内弹窗兜底），包引用移除；按钮激活协议（action=complete&id=…）在开发文档定案，待 Velopack 应用身份后重估（? atlas tech-debt ?10）。

## 复发防护

- 在 App 层新增使用 `File/HttpClient` 的文件报 CS0103 时，先查 csproj 的 Using 补丁是否覆盖该命名空间，再怀疑代码。
- 引入任何 UWP/WinRT 系包装包前，先确认其 TFM 资产覆盖 net10.0-windows10.x，必要时用 `dotnet nuget` 检查包内 lib 目录。

## 相关功能代码

- 功能文档：[atlas/features/提醒调度与托盘常驻.md](../../atlas/features/提醒调度与托盘常驻.md)
- 触发位置：`src/easyTodo.App/easyTodo.App.csproj`（ItemGroup Using 补丁）
