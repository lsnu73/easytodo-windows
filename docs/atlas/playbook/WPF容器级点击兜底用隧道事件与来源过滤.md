# WPF 容器级点击兜底用隧道事件与来源过滤

- 首次记录：2026-11-19
- 适用场景：任何「点击容器空白处触发全局动作」的 WPF 界面——焦点收回侧栏、点空白取消选择、点外部关弹层、多面板层级回退
- 关键词：隧道事件、PreviewMouseLeftButtonDown、ScrollViewer 吞事件、e.Handled、来源过滤、路由事件
- 解决什么问题：容器上挂的「空白点击」处理器只在头部/边缘生效，点内容区毫无反应；或子元素刚打开的面板被兜底在同一帧关掉
- 前置知识：WPF 路由事件三阶段（隧道 Preview* 从根向下 → 目标 → 冒泡从目标向上）；ScrollViewer/ButtonBase/TextBoxBase 会在类处理器中把鼠标按下标记为已处理

## 1. 问题与目标

容器（一张卡片、一个面板）需要「点我任意空白处 = 聚焦我，触发全局回退/收起动作」，但容器内容区往往被 ScrollViewer、列表、按钮、输入框占满。成功标准：

1. 点容器**任何非交互区域**（含滚动区空白、标题、边距）都触发兜底，一次且仅一次；
2. 点交互子元素（行、按钮、输入框、滚动条）走子元素自己的逻辑，兜底不介入；
3. 子元素「打开新面板」后，新面板不被兜底立刻收回；
4. 不改子控件模板、不侵入子控件代码。

## 2. 规则定义

| 输入情形 | 结果 | 理由 |
|---|---|---|
| 兜底挂冒泡 `MouseLeftButtonDown`，点击落在 ScrollViewer 内容区 | 兜底**不触发** | ScrollViewer 类处理器已把事件标记 Handled，冒泡到容器前就终止 |
| 兜底挂冒泡，点击落在 Button/TextBox 上 | 兜底不触发（但这是巧合不是保证） | ButtonBase/TextBoxBase 同样吞事件；换个不吞事件的子控件就会误触发 |
| 兜底挂隧道 `PreviewMouseLeftButtonDown` | 任何位置的点击都先到达容器 | 隧道从根向下，先于一切子控件类处理器 |
| 隧道兜底 + 点击源是交互子元素 | 跳过兜底，放行给子元素 | 隧道会收到**所有**点击，必须按来源过滤，否则行点击/按钮全被兜底抢走 |
| 隧道兜底自身设 `e.Handled=true` | 子控件全部失灵 | 隧道阶段标记 Handled 后，目标与冒泡阶段不再执行 |
| 子元素处理器打开新面板但不设 `e.Handled` | 新面板可能被父级兜底同帧收回 | 事件继续路由到父级「空白点击」逻辑 |
| 点击源判定用 `sender` | 判定失效 | sender 是挂处理器的容器，必须用 `e.OriginalSource`（实际命中的最深层元素） |
| 容器背景为 null（非透明刷） | 空白区点击穿透到下层 | null 背景不参与命中测试；要 `Background="Transparent"` |

判定流程（每次鼠标按下）：

```
隧道到达容器兜底
  ├─ 前置状态不满足（如没有可收起的面板）→ return
  ├─ 从 e.OriginalSource 沿可视树向上走到容器：
  │     命中交互类型/交互标记 → return（放行，子元素自己处理）
  │     走到容器仍未命中 → 视为空白点击
  └─ 执行兜底动作；不设 e.Handled
冒泡阶段：子元素处理器照常执行；打开新面板的处理器设 e.Handled=true
```

## 3. 实现思路

数据结构：无新增状态。判定算法：从 `OriginalSource` 用 `VisualTreeHelper.GetParent` 逐层上溯，命中两类信号即判为交互——① 控件类型（ButtonBase/TextBoxBase/ScrollBar/ListBoxItem 等自带点击语义的基类）；② 业务标记（行/卡片元素的 `Tag` 或 `DataContext` 是业务 VM）。用「类型 + 标记」双通道而不是枚举每个具体控件，新增子元素只要带标记就自动被放行。

```csharp
// 中性示例：面板空白点击 = 收起右侧从属面板
panel.PreviewMouseLeftButtonDown += (sender, e) =>
{
    if (!HasOpenDependentPanel) return;
    if (IsInteractiveSource(e.OriginalSource as DependencyObject, panel)) return;
    CloseDependentPanels();
    // 不设 e.Handled：放行给子控件
};

static bool IsInteractiveSource(DependencyObject? source, DependencyObject root)
{
    for (var d = source; d is not null && d != root; d = VisualTreeHelper.GetParent(d))
    {
        if (d is ButtonBase or TextBoxBase or ScrollBar or ListBoxItem)
            return true;
        if (d is FrameworkElement fe && fe.Tag is ItemViewModel)
            return true; // 业务行/卡片的统一标记
    }
    return false;
}

// 子元素：打开新面板必须掐断路由，防止父级兜底同帧收回
row.MouseLeftButtonDown += (sender, e) =>
{
    OpenDetailPanel(((FrameworkElement)sender).Tag);
    e.Handled = true;
};
```

边界：上溯以容器为终点（不含容器自身的标记）；`OriginalSource` 可能是 Run/TextBlock 等无标记深层元素，靠上溯覆盖；弹出层（Popup）不在容器可视树内，其点击天然不会进兜底。

## 4. 逐步示例

设容器 = 面板 P（含标题栏 + ScrollViewer 列表，列表行 Tag=ItemViewModel），右侧已开从属面板 D。

| 步骤 | 操作 | 结果 | 依据规则 |
|---|---|---|---|
| 1 | 点 P 标题栏文字 | 隧道到 P → 上溯无交互命中 → 收 D | 隧道任何位置都到达 |
| 2 | 点 P 列表滚动区空白 | 隧道到 P → 上溯经 ScrollViewer（非交互基类）→ 收 D | ScrollViewer 不在放行名单，空白语义保留 |
| 3 | 点 P 某任务行 | 隧道到 P → 上溯命中 Tag=ItemViewModel → 放行；冒泡进行处理器开 D' 并 Handled | 来源过滤 + 子元素 Handled |
| 4 | 点 P 内按钮 | 隧道命中 ButtonBase → 放行；按钮 Click 正常 | 类型通道 |
| 5 | 点滚动条拖动 | 隧道命中 ScrollBar → 放行 | 类型通道 |
| 6 | 对比：兜底改挂冒泡重做步骤 2 | 收 D **不发生**（ScrollViewer 已吞事件） | 规则表第 1 行 |

## 5. 为什么有效

WPF 路由事件的隧道阶段先于目标元素的类处理器执行，因此容器能在任何子控件「吞事件」之前看到点击；来源过滤把「看到所有点击」收窄回「只处理空白点击」。前提有二：① 框架存在先于子控件处理的阶段（WPF 隧道 / Web 捕获阶段）；② 交互子元素可被类型或标记识别。换掉任一前提方案失效——例如子控件在隧道阶段就抢注 Handler 并标记 Handled（罕见），或业务元素完全无标记可识别（需先补标记）。

## 6. 常见误区

| 误区 | 后果 | 正确做法 |
|---|---|---|
| 兜底挂冒泡 MouseLeftButtonDown | 内容区（ScrollViewer/按钮/输入框）点击全部失效，只剩标题栏好使；症状像「偶尔失灵」极难定位 | 挂 PreviewMouseLeftButtonDown |
| 隧道兜底里设 e.Handled=true | 所有子控件点击失灵 | 兜底只读不拦，Handled 留给子元素 |
| 子元素开面板不设 Handled | 面板刚开就被父级兜底收回，表现为「闪一下就没了」 | 开面板/切状态类处理器末尾 e.Handled=true |
| 用 sender 判定点击源 | sender 恒为容器，过滤永远失效 | 用 e.OriginalSource 上溯 |
| 给每个子控件单独挂「别触发兜底」逻辑 | 散落各处、新增控件必漏 | 集中一个来源过滤函数，类型+标记双通道 |
| 容器 Background=null | 空白区命中测试穿透，兜底收不到点击 | Background=Transparent |
| 断点打在事件注册行（+=） | 只在启动命中一次，误判「事件没挂上」 | 断点打在处理器体内第一行 |

## 7. 迁移到其他产品形态

- **WPF 内换场景**（取消选择/点外部关弹层/焦点回退）：规则表与过滤函数原样可用，只换兜底动作与业务标记类型。
- **Web（DOM）**：隧道对应捕获阶段 `addEventListener('click', fn, true)`；来源过滤对应 `event.target.closest('[data-interactive]')`；子元素 `stopPropagation()` 对应 e.Handled。规则表逐行同构。
- **WinUI 3 / UWP**：无隧道鼠标事件，本方案不适用——改用 `AddHandler(..., handledEventsToo: true)` 挂冒泡并保留来源过滤（能收到已处理事件，但执行顺序在子控件之后，「开面板被同帧收回」需靠子元素 Handled 防）。
- **Avalonia**：有 Preview 隧道与 Handled 语义，方案基本原样迁移，可视树上溯 API 名不同。

## 8. 验证清单

1. 正例：开从属面板后点容器标题/滚动区空白/边距 → 面板收回，各一次。
2. 反例：点容器内按钮/输入框/滚动条 → 兜底不触发，子控件行为正常。
3. 反例：点业务行 → 打开对应面板且**保持打开**（不闪退）。
4. 边界：容器背景透明但无内容区（空列表）→ 点任意处触发兜底。
5. 边界：连续快速点击空白 10 次 → 无重复收起动画/无异常。
6. 回归：断点打处理器体内，确认内容区点击命中（而不是只在启动命中注册行）。

## 9. 变更记录

- 2026-11-19 首版：源自一次四轮修复才定位的容器兜底失效（冒泡被 ScrollViewer 吞 + 子元素未 Handled 双根因）。