# 节假日数据源：API 落盘缓存 + 有效期判断 + 三级降级

- 状态：已采纳
- 关联约束：INV-002（收敛式加载，坏数据不崩溃）
- 关联坑点：无

## 背景

「只工作日 / 只节假日」重复规则与台历假/班角标都需要真实的法定节假日/调休数据，不能假设周一~五为工作日（调休会翻转）。用户明确要求通过官方 API（`https://api.apisbo.com/holidays/year/{年份}`，响应 `data[]` 含 `date/name/type(holiday|workday)`）获取真实数据，超时 10 秒。约束：应用必须离线可用、单次请求失败不能拖垮写路径（完成重复任务时就要用）。

用户进一步收紧网络请求口径（2026-11-20）：「通过API拉取一次后就存盘，记录最后一个放假日期。今天日期刚好是记录的最后一个放假日期，或者今天日期超过了最后一个放假日期，才重新通过API拉取新数据。」——即有效期判断取代「每会话每年拉一次」的内存去重。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用）：API 落盘缓存 + 有效期判断——拉取成功即存盘，按每年最后放假日期（LastHoliday）判断有效期，有效期内（含跨会话）不打网络；到期/无数据才重拉；失败三级降级（API/缓存 → 内置 2026/2027 + 用户 holidays.json → 周末判断） | 离线可用且长期零请求；数据新鲜度有明确判据（官方安排过完最后一天才需要新数据）；永不崩溃（INV-002） | 缓存文件多一份读写与坏文件收敛逻辑；API 与内置数据可能短暂不一致（以内置年份为准的窗口期） |
| A′（已演进弃用）：API 优先 + 每会话每年内存去重（`_apiFetched`），不落盘 | 实现简单 | 每次重启都要重新打一轮 API；官方数据明明没变也重复请求 |
| B：纯内置数据（现有 BuiltinJson 扩年） | 零网络依赖 | 国办通知每年末才发布次年安排，内置永远滞后且要人工维护 |
| C：纯 API，无兜底 | 数据源单一 | 离线时「只工作日」重复推进与角标全错；违背收敛式原则 |

## 结论与理由

采用 A，落地参数：

- **有效期判断（`EnsureYearAsync` 新策略）**：该年已有数据且今天 < 该年最后一个放假日期（`LastHoliday` = 该年 Holidays 集合最大日期，从数据推导不单独存；Holidays 为空视为过期）→ 有效期内直接用，不拉 API；今天 >= LastHoliday 或该年无数据 → 拉取 API，成功覆盖该年 + 存盘。`_apiFetched` 内存去重集合删除——跨会话有效期由磁盘缓存承担。
- **落盘缓存 holidays-cache.json**（`%APPDATA%\easyTodo\config\`）：与 holidays.json 同构（years → 每年 `holidays`/`workdays` 数组）+ 顶层可选 `"lastManualFetch": "yyyy-MM-dd"`；API 拉取成功（`EnsureYearAsync`/`ManualRefreshAsync`）后把 `_entries` 全部年份 + lastManualFetch 原子写盘（tmp → `File.Move` overwrite，同 `JsonFileStore` 套路）；加载收敛式（INV-002）——坏 JSON/坏结构/读失败丢弃该文件内容仅 warning 不崩，同年数据覆盖 json/内置（API 血统优先）；写失败仅 warning 不崩。
- **超时 10 秒**（用户指定）：`HolidayApiClient` 单请求 CancelAfter(10s)；`EnsureYearAsync`/`ManualRefreshAsync` 捕获全部异常绝不上抛。
- **失败 60 秒重试窗保留**（`_failedAt`，时刻取注入时钟）：API 失败/超时/空数据保留现有数据并冷却 60 秒，避免离线时反复白等超时；空数据（官方安排未发布）同样给冷却窗口。
- **手动刷新 `ManualRefreshAsync(year)`**：一天一次额度——缓存记录的 `lastManualFetch` == 今天 → `AlreadyFetchedToday`（不发请求）；否则先记录 lastManualFetch=今天（**失败也消耗当日额度**）→ 强制拉取（绕过有效期判断与失败重试窗）→ 成功覆盖该年数据 + 存盘 → `Success`；失败/空数据保留现有数据 → `Failed`。返回枚举 `ManualFetchResult { Success, Failed, AlreadyFetchedToday }`。
- **时间一律注入 TimeProvider**：ctor `clock` 参数（默认 `TimeProvider.System`），有效期判断与重试窗都取注入时钟（编码约定 TD-1）。
- **写路径预热克制**：`CompleteAsync`/`SkipOccurrenceAsync` 仅当该年**完全无兜底数据**（`GetYear(year) is null`）且规则为 WorkdaysOnly/HolidaysOnly 时才拉 API——有缓存/内置年份的推进离线也即时完成，不会白等 10 秒。
- **视图层预热**：日历构建某月时对该年 fire-and-forget 预热（`EnsureCalendarHolidaysAsync`），数据首次就位重建一次日历绘制假/班角标（_holidayBadgeYears 每年至多一次）。
- **单例共享**：`HolidayCalendar` 经 DI 单例注入 TodoService 与 MainWindow，App 工厂两分支都传 cachePath 与 `TimeProvider.System`，API 数据一侧拉取双侧可见（见 map「节假日日历单例共享」）。

**未来何时重新评估**：API 长期不可用/更换数据源时改 `HolidayApiClient.BaseUrl` 或换源；内置年份过期（2027 后）时优先依赖缓存/API 兜底，确需离线覆盖再补内置数据。

## 修订缘由

- 数据源策略由「API 优先（每会话每年内存去重拉一次，不落盘）」演进为「**落盘缓存 + 有效期判断**」——API 拉取一次即原子写盘 holidays-cache.json（与 holidays.json 同构 + 顶层可选 lastManualFetch），按每年最后放假日期（从 Holidays 推导，不单独存）判断有效期：今天 < LastHoliday 有效期内跨会话不拉，今天 >= LastHoliday（含刚好等于）或该年无数据才重新拉取；删除 `_apiFetched` 内存去重；新增 `ManualRefreshAsync` 手动刷新一天一次额度（lastManualFetch 判额度，失败也消耗当日额度，强制拉取绕过有效期）；坏缓存文件收敛丢弃仅 warning（INV-002）；时间注入 TimeProvider。三级降级（API/缓存 → 内置/用户 json → 周末判断）、10s 超时、60s 失败重试窗、预热克制与单例共享均保留。

## 相关功能代码

- 功能文档：[atlas/features/任务服务与视图.md](../features/任务服务与视图/README.md)（?3 条目）、[atlas/features/日历视图.md](../features/日历视图/README.md)（角标与预热）
- 核心文件：`src/easyTodo.Core/Scheduling/HolidayApiClient.cs`（FetchYearAsync）、`src/easyTodo.Core/Scheduling/HolidayCalendar.cs`（EnsureYearAsync/ManualRefreshAsync/GetKind/缓存读写）、`src/easyTodo.Core/TodoService.cs`（EnsureRecurrenceYearAsync）、`src/easyTodo.App/MainWindow.xaml.cs`（EnsureCalendarHolidaysAsync）、`src/easyTodo.App/App.xaml.cs`（DI 工厂接线 cachePath）

