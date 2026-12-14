# 连线松手不成立：ReleaseMouseCapture 同步触发 LostMouseCapture 清空手势状态

- 影响范围：全局画布铜点连线（FinishCanvasConnect）；任何「收尾时先释放捕获、再读手势状态」的写法
- 复现条件：铜点按下拖出临时线 → 移到子卡上松手 → 临时线消失但父子关系不建立、无提示纸条

## 表象

- 拖线过程临时虚线正常跟手（说明按下与 Move 路径都好），松手后线消失、无「已连线」纸条、卡片状态行不变。
- 看起来像「命中判定失效」或「校验拒绝」，实际两者都没执行到。

## 根因

WPF `ReleaseMouseCapture()` **同步** raised `LostMouseCapture`。画板级兜底 `OnCanvasLostCapture`（MainWindow.xaml.cs）职责是「捕获丢了就取消所有手势」，会把 `_connectingFrom` 置 null、移除临时线。

旧 `FinishCanvasConnect` 顺序：

1. `_canvasBoard.ReleaseMouseCapture()` → 同步进兜底 → `_connectingFrom = null`、临时线被移除；
2. 回到收尾函数读 `_connectingFrom` 取起点 → 必 null → 早退；
3. 命中判定 / ConnectAsync / 纸条全部跳过。

即「兜底清理」与「正常收尾」共用同一份状态，而释放捕获这个动作本身会触发兜底——正常收尾必须先把自己的状态摘干净，再释放捕获，让兜底无事可做。框选收尾（FinishCanvasMarquee ）一开始就是「先移除 _marquee 再 Release」所以没病；连线收尾写反了顺序。

## 已采用的修复

- `FinishCanvasConnect`（`src/easyTodo.App/MainWindow.xaml.cs`）：先 `var fromId = _connectingFrom; _connectingFrom = null;` + 移除临时线，**再** `ReleaseMouseCapture()`，之后用局部 `fromId` 做命中与 ConnectAsync。
- 用户实测连线恢复（拖铜点到子卡松手即建立父子 + 纸条）。

## 复发防护

- 手势收尾统一顺序：**清自身状态 → 释放捕获 → 用局部变量继续业务**；禁止释放捕获后再读共享手势字段。
- [map.md](../../../map.md)「画布双层坐标」手势坐标空间条目已补该顺序约束；architecture 编码约定「按住手势 CaptureMouse + LostMouseCapture 统一清理」同补。
- 新增手势种类时照抄框选/连线的收尾顺序；LostMouseCapture 兜底只负责「异常丢捕获」的取消，正常收尾不应依赖它清理。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/画布视图/README.md](../README.md)
- 触发位置：`src/easyTodo.App/MainWindow.xaml.cs:FinishCanvasConnect`（FinishCanvasConnect）、`src/easyTodo.App/MainWindow.xaml.cs:OnCanvasLostCapture`（OnCanvasLostCapture 兜底）
- 同族坑点：[画布手势坐标与捕获四根因.md](./画布手势坐标与捕获四根因.md)
