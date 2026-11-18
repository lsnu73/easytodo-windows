# 术语表

最后校验：2026-11-18

| 标准术语 | 用户说法（别名） | 代码锚点 | 一句话含义 | 易混淆项 |
|---|---|---|---|---|
| 纸张（sheet） | 「纸堆中的纸」「页面」「视图」 | `src/easyTodo.App/Views/SheetView.xaml.cs` | 七选一的分类视图纸页（今天/明天/近7天/日历/画布/已完成/已删除） | 主窗、Tab |
| 纸堆态（pile） | 「只露预览」「散着的纸」 | `src/easyTodo.App/MainWindow.xaml.cs` 的 `ApplyLayout` | 非当前视图的纸张，缩放旋转堆在桌边 | 中央态 |
| 中央态（center） | 「换到中央」「当前纸」 | `src/easyTodo.App/Views/SheetView.xaml.cs` 的 `IsCenter` | 当前激活视图的纸张，居中放大 | 纸堆态 |
| 详情纸（detail） | 「右侧那张纸」「任务详情」「时间线这张纸」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs` | 点任务后右侧抽出的编辑纸（字段/时间线/步骤四形态）；主窗实例 DetailPaper | 弹窗、节点详情纸 |
| 节点详情纸（NodePaper） | 「三纸时右边那张任务详情」「第三张纸」 | `src/easyTodo.App/MainWindow.xaml` 的 `NodePaper` | 点时间线节点后抽出的第二张 DetailSheet，不覆盖时间线纸 | 详情纸（DetailPaper） |
| 画布背纸（ChainCanvasSheet） | 「时间线背面的画布纸」「画布这张纸」 | `src/easyTodo.App/Views/ChainCanvasSheet.xaml.cs:80` 的 `SetData` | 垫在时间线纸背后的子树画布，露边点击/切换钮与时间线交换前后 | 全局画布页（SheetCanvas） |
| 三纸态（triple） | 「三张纸」「列表+时间线+任务详情」 | `src/easyTodo.App/MainWindow.xaml.cs:246` 的 `triple` | 桌面宽屏下列表纸左移、时间线纸居中、节点详情纸右缘的布局 | 窄屏降级（节点纸独占详情槽位） |
| 画布展开态（expanded） | 「放大画布」「展开画布」「画布铺满窗口」 | `src/easyTodo.App/MainWindow.xaml.cs:518` 的 `ToggleCanvasExpand` | 画布页/画布背纸改窗口尺寸 + 纸张展开/折叠动画（背纸入口 :543） | 画布缩放/平移（未做）、浏览器 zoom |
| 作文纸（compose） | 「图2风格」「作文式详情」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:107` 的 `ApplyMode` | 详情纸的作文纸形态：红题线 + 三格字段弹层 + 横格正文 + 撕纸孔落款 | 经典蓝头时间线形态 |
| 打分（grade） | 「图3」「100分」「完成打分」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:160` 的 `ApplyGrade` | 完成时红笔「100」+ 双波浪线过冲弹入，可撤销 | 列表完成印章 |
| 划掉态（struck） | 「图4」「删除划线」「划掉的纸」 | `src/easyTodo.App/Views/DetailSheet.xaml.cs:219` 的 `EnterStruck` | 删除后的会话级状态：4 红线划全文 + 文字褪灰，撤销复原 | 墓碑（数据层软删除） |
| 撤销纸条（snack） | 「底部提示条」 | `src/easyTodo.App/ViewModels/TaskListViewModel.cs` 的 `ShowSnack` | 操作后底部弹出 4.2s 的提示与撤销入口 | Toast |
| 连线（link） | 「画布上的线」「父子线」 | `src/easyTodo.App/ViewModels/CanvasViewModel.cs` 的 `ConnectAsync` | 画布上用铜点拖出的父子关系，落到 ParentTaskId | 分步时间线 |
| 墓碑（tombstone） | 「已删除」「回收站里的」 | `src/easyTodo.Core/Models/TodoTask.cs` | DeletedAt 非 null 的软删除标记，参与同步，30 天后物理清理 | 物理删除 |
| LWW（Last-Write-Wins） | 「冲突裁决」「谁后改听谁的」 | `src/easyTodo.Core/Sync/LastWriteWinsResolver.cs` | 记录级裁决：UpdatedAt 新者胜，平局 DeviceId 字典序 | 字段级合并 |
| revision 游标 | 「同步进度」「增量位置」 | `src/easyTodo.Core/Sync/SyncContracts.cs` | 主机单调递增版本号，客户端据此拉增量 | 时间戳 |
| 思考阶梯（ladder） | 「AI 强度」「推理档位」 | `src/easyTodo.App/Ai/RequestBodyComposer.cs` | 同一参数名按档位取值（关闭=整键不发） | 静态参数 |
| 收敛加载 | 「坏文件不崩」「容错加载」 | `src/easyTodo.Core/Storage/LoadConvergence.cs` | 只丢弃、不抛错、逐条 warning 的加载策略 | 严格解析 |

> 锚点行号随开发推进更新；符号改名时同步改本表。
