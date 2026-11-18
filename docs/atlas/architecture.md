# 技术架构

最后校验：2026-11-18

## 技术栈

- .NET 10（net10.0-windows），WPF，无 WindowsAppSDK（禁用）
- CommunityToolkit.Mvvm（`[ObservableProperty]` / `[RelayCommand]` / `WeakReferenceMessenger`）
- Microsoft.Extensions.Hosting（DI 容器 + IHostedService 生命周期）
- P2 起按需引入：Microsoft.Extensions.AI(.OpenAI)、Microsoft.Toolkit.Uwp.Notifications、Makaretu.Dns、Velopack

## 分层与依赖方向（硬约束）

```
easyTodo.App ──→ easyTodo.Client
      │                │
      └──→ easyTodo.SyncServer
                  │
                  ▼
            easyTodo.Core   （纯净层：零 UI / 零 Windows 包）
```

- Core 不引用任何 UI/Windows 专属包；SyncServer 与 Client 互不引用，经 Core 的 SyncContracts 通信
- App 只通过接口消费下层能力；禁止绕过 `ITodoService` 直接读写存储或调用同步

## 目录职责

| 目录 | 职责 |
|---|---|
| `src/easyTodo.Core/Models` | TodoTask 权威模型 |
| `src/easyTodo.Core/Abstractions` | ITodoStore / ITodoService / IConflictResolver |
| `src/easyTodo.Core/TimeParsing` | 中文时间解析（纯函数） |
| `src/easyTodo.Core/Scheduling` | 提醒推导 / 重复推进 / 节假日（纯函数） |
| `src/easyTodo.Core/Relations` | 父子关系校验：单父、禁环、级联推导 |
| `src/easyTodo.Core/Sync` | 同步契约 + LWW 裁决（纯函数） |
| `src/easyTodo.Core/Storage` | JsonFileStore 全量原子写 + 收敛加载 |
| `src/easyTodo.SyncServer/` | 进程内 Kestrel 承载同步 API |
| `src/easyTodo.Client/` | 心跳/对账/notify 监听/防抖触发/mDNS |
| `src/easyTodo.App/Views` | 纸堆主窗、日历、画布、设置、桌面组件、分步时间线/图形 |
| `src/easyTodo.App/ViewModels` | CommunityToolkit MVVM |
| `src/easyTodo.App/Infrastructure` | 缓动曲线（CubicBezierEase）+ 程序化纹理画刷（ArtBrushes） |
| `src/easyTodo.App/Services` | ReminderScheduler / Toast / TrayIcon / Sound / CanvasLayoutStore / Settings / Update / ForegroundWatcher |
| `src/easyTodo.App/Ai` | providers.json 收敛 / 请求体合并 / 凭据 / 提示词 |
| `tests/` | xunit + Shouldly，全部纯函数单测 |

## 编码约定

- 时间一律注入 `TimeProvider`（.NET 10 内置），禁用 `DateTime.Now` 直取（单测可控时钟）`?`（骨架期尚未强制，接入时统一改造）
- 写路径统一走 `TodoService`：改字段 → 校验 → 重算 ReminderAt → 刷 UpdatedAt/DeviceId → Save → TasksChangedMessage
- 存储与配置加载一律"收敛式"：只丢弃、不抛错、逐条 warning，坏文件永不崩溃
- 主资源色板/字体复刻交互模型：木纹 `#6b4a2f` 系、纸 `#f7f1e1`、墨 `#33291f`、红 `#b03a3a`、绿 `#3e7a5e`、蓝 `#2f5d8a`、黄铜 `#c9a227`；标题手写体（楷体系）、正文宋体系
- 纸面装饰全部程序化生成（`ArtBrushes`：噪点/桌纹/横线纸/装订环），不依赖图片资源
- 纸张/详情纸阴影用 `ArtBrushes.PaperShadow` 烘焙成冻结位图（按尺寸+形态缓存）；**禁止在会动画的元素上挂实时 `DropShadowEffect`**——BitmapEffect 逐帧重算整面模糊，是切纸卡顿的根源
- 布局动画统一走 `Choreograph`（MainWindow）：纸张 400ms、详情纸 550/400ms、纸条 300ms；首次布局前 NaN 起点直接落位；目标值未变时不重启动画时钟
- 音效统一走 `SoundService`：启动时合成 WAV，调用点只传语义（PlayPaper/PlayTick/PlayDone），静音为会话级

## 配置项

见开发文档 §14 配置与数据文件总表（tasks.json / settings.json / holidays.json / providers.json / reminder-state.json / canvas-layout.json / 凭据管理器主密钥）。
