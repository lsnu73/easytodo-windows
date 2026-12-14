# 同步会话退出丢失 dirty 补发

- 影响范围：客户端局域网同步
- 复现条件：本地变更恰好发生在同步会话完成循环检查之后、`_syncing` 清零之前

## 表象

会话报告成功，但刚发生的本地变更没有立即补发，只能等待 60 秒心跳或下一次手动触发。

## 根因

`_syncing` 和 `_dirty` 是非原子布尔值。变更在循环退出后到达时，看到 `_syncing=true` 只设置 `_dirty=true` 并返回；会话随后报告成功并清零 `_syncing`，没有再次检查 `_dirty`。

## 已采用的修复

`SyncOnceAsync` 使用 `Interlocked.CompareExchange` 获取会话、`Interlocked.Exchange` 清理 dirty、`Volatile.Read` 检查退出边界；`finally` 先清零会话，再检查 dirty 并自动补发。

## 复发防护

INV-021 要求会话状态与 dirty 交接必须原子；同步集成测试与 30 秒防抖测试覆盖同步主链路，后续修改会话退出逻辑需补并发回归。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/局域网同步.md](../README.md)
- 触发位置：`src/easyTodo.Sync/Client/SyncClientHostedService.cs`
