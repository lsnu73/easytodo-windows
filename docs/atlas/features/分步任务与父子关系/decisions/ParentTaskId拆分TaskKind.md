# ParentTaskId 拆分 TaskKind：画布链前置挡住，分步步骤正常显示

- 状态：已采纳
- 关联坑点：无
- 关联约束：无

## 背景

分步任务（详情纸添加步骤）与画布链（画布连线）共用 `ParentTaskId` 表达父子，导致分步步骤也会被列表前置过滤当作「被父任务挡住」而隐藏——步骤本身是独立可执行的小任务，被藏起来违反直觉。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：TodoTask 加 `TaskKind`（Link/Step），前置过滤只挡 Link | 语义干净；存量数据零迁移（默认 Link 保持原行为）；改动集中在模型+过滤+两个写入口 | 新增枚举字段，LWW 全量覆盖同步（Kind 随整条记录走，天然收敛） |
| B：保持共用，仅文档化现状 | 零改动 | 步骤隐藏的语义混乱长期存在 |
| C：拆两张表（Chain/Step 分模型） | 彻底隔离 | 大改存储/同步/关系校验，收益不成比例 |

## 结论与理由

1. `TodoTask.Kind: TaskKind { Link, Step }`，默认 Link——存量 ParentTaskId 数据行为不变（继续被前置挡住）。
2. 写入口语义绑定：详情纸加步骤与 AI 分步 → Step；画布连线 `SetParentAsync(id, parent, TaskKind.Link)` → Link。
3. `TaskListViewModel.IsFront`：`Kind == Step` 直接视为前台任务。
4. 详情入口分流 `TaskListViewModel.OpenDetail`：有子 → Timeline；画布链叶子（有父且 Kind==Link）→ Chain；分步步骤叶子 → TaskFields（顺序在父任务时间线里看）。

改 `TodoTask`、`ITodoService.AddAsync`/`SetParentAsync`、`TaskListViewModel.IsFront`/`OpenDetail` 时必须维持 Kind 语义。画布上手工把步骤重新连线 → 变 Link（前置语义），属于用户显式操作，符合预期。

**重新评估条件**：出现需要第三种父子语义（既非前置也不是步骤）时，或同步协议改增量字段（不再整条覆盖）时，重新评估 Kind 的建模方式。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[../分步任务与父子关系.md](../分步任务与父子关系.md)
- 核心文件：`src/easyTodo.Core/Models/TodoTask.cs:TaskKind`、`src/easyTodo.Core/TodoService.cs:SetParentAsync`、`src/easyTodo.App/ViewModels/TaskListViewModel.cs:IsFront`
