# API Key 密文与凭据主密钥分离

- 状态：已采纳
- 关联约束：INV-005、INV-014
- 关联坑点：[pitfalls/2026-11-26-凭据持久化标志与账户归属校验.md](../pitfalls/凭据持久化标志与账户归属校验.md)

## 背景

厂商配置需要既能手工编辑，又不能把 API Key 明文长期留在配置文件或直接放进 Windows 凭据管理器。用户明确要求允许在 providers.json 中手填明文 Key，由应用加载时自动迁移；同时 AI 配置不能随任务同步到其他设备。

## 候选方案

| 方案 | 优点 | 缺点 |
|---|---|---|
| A（最终采用） | 配置文件只存 AES-256-GCM 密文，凭据管理器只保管解密主密钥；明文作为迁移输入 | 密文与主密钥必须成对存在；换机需重新录入 Key |
| B | API Key 直接存凭据管理器，配置文件只存账户名 | 每个厂商都要操作凭据库，违背用户要求且增加账户冲突面 |
| C | API Key 明文或可逆编码存配置文件 | 编辑最简单，但无法提供有意义的保密与篡改保护 |

## 结论与理由

采用 A。主密钥为 32 字节，API Key 用随机 nonce 的 AES-256-GCM 加密；providers.json 只保留密文和可选凭据账户名。加载发现顶层 `apiKey` 或 `auth.apiKey` 时，先在 JSON 副本中加密并删除明文字段，再原子替换文件，失败则保留原文件并告警。凭据账户按本机持久化，写入前校验归属备注，遇到同名外部账户必须拒绝覆盖，不能静默替换他人凭据。

未来若增加跨设备配置同步、密码学密钥轮换的产品需求，或引入系统钥匙串/DPAPI 作为统一密钥封装方案，应重新评估本方案；仅增加厂商端点或模型不构成重估条件。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/AI模型配置.md](../README.md)
- 核心文件：`src/easyTodo.App/Ai/AiConfigFileService.cs`（`MigratePlainKeys`）、`src/easyTodo.App/Ai/CredentialStore.cs`（本机持久化）、`src/easyTodo.App/Ai/ApiKeyCipher.cs`（加密实现）
