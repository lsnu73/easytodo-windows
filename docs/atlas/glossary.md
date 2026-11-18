# 术语表

最后校验：2026-11-18

| 标准术语 | 用户说法（别名） | 代码锚点 | 一句话含义 | 易混淆项 |
|---|---|---|---|---|
| 纸张（sheet） | 「纸堆中的纸」「页面」「视图」 | `src/easyTodo.App/Views/SheetView.xaml.cs` | 七选一的分类视图纸页（今天/明天/近7天/日历/画布/已完成/已删除） | 主窗、Tab |
| 纸堆态（pile） | 「只露预览」「散着的纸」 | `src/easyTodo.App/MainWindow.xaml.cs` 的 `ApplyLayout` | 非当前视图的纸张，缩放旋转堆在桌边 | 中央态 |
| 中央态（center） | 「换到中央」「当前纸」 | `src/easyTodo.App/Views/SheetView.xaml.cs` 的 `IsCenter` | 当前激活视图的纸张，居中放大 | 纸堆态 |
| 详情纸（detail） | 「右侧那张纸」「任务详情」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs` | 点任务后右侧抽出的编辑纸（字段/时间线/步骤四形态） | 弹窗 |
| 撤销纸条（snack） | 「底部提示条」 | `src/easyTodo.App/ViewModels/TaskListViewModel.cs` 的 `ShowSnack` | 操作后底部弹出 4.2s 的提示与撤销入口 | Toast |
| 连线（link） | 「画布上的线」「父子线」 | `src/easyTodo.App/ViewModels/CanvasViewModel.cs` 的 `ConnectAsync` | 画布上用铜点拖出的父子关系，落到 ParentTaskId | 分步时间线 |
| 墓碑（tombstone） | 「已删除」「回收站里的」 | `src/easyTodo.Core/Models/TodoTask.cs` | DeletedAt 非 null 的软删除标记，参与同步，30 天后物理清理 | 物理删除 |
| LWW（Last-Write-Wins） | 「冲突裁决」「谁后改听谁的」 | `src/easyTodo.Core/Sync/LastWriteWinsResolver.cs` | 记录级裁决：UpdatedAt 新者胜，平局 DeviceId 字典序 | 字段级合并 |
| revision 游标 | 「同步进度」「增量位置」 | `src/easyTodo.Core/Sync/SyncContracts.cs` | 主机单调递增版本号，客户端据此拉增量 | 时间戳 |
| 思考阶梯（ladder） | 「AI 强度」「推理档位」 | `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 同一参数名按档位取值（关闭=整键不发） | 静态参数 |
| 收敛加载 | 「坏文件不崩」「容错加载」 | `src/easyTodo.Core/Storage/LoadConvergence.cs` | 只丢弃、不抛错、逐条 warning 的加载策略 | 严格解析 |

> 锚点行号随开发推进更新；符号改名时同步改本表。
