# Host 启动即崩：Unable to resolve service for type 'ITodoService'

- 影响范围：应用启动（Host.StartAsync）
- 复现条件：新增 `IHostedService` / 服务构造函数参数声明为**接口**，而 DI 只注册了实现类

## 表象

```
System.InvalidOperationException: Unable to resolve service for type 'easyTodo.Core.Abstractions.ITodoService'
while attempting to activate 'easyTodo.App.Services.TombstonePruneService'.
 at Microsoft.Extensions.Hosting.Internal.Host.StartAsync(...)
```

## 根因

`services.AddSingleton<TodoService>()` 只注册具体类型。DI 按参数声明的类型解析——构造函数要 `ITodoService` 接口时没有对应注册，构建对象图即失败。**编译期完全无感**（类型都存在），只在运行期启动时炸。

## 已采用的修复

`src/easyTodo.App/App.xaml.cs`：`services.AddSingleton<ITodoService>(sp => sp.GetRequiredService<TodoService>());`（接口 → 单例映射，与具体类同实例）。

## 复发防护

- 约定（architecture.md「编码约定」）：**新增构造函数依赖时，接口参数必须在 App.xaml.cs 有对应注册行**；DI 组装全部集中在 `App.OnStartup` 的一个 ConfigureServices 块内，新增服务先查该块。
- 自检方法：启动失败栈里 `Unable to resolve service for type 'X'` 的 X 即缺失的注册类型，直接在 ConfigureServices 补映射。

## 修订缘由

空 —— 未修订。

## 相关功能代码

- 功能文档：[atlas/features/局域网同步.md](../README.md)（TombstonePruneService 的宿主功能）
- 触发位置：`src/easyTodo.App/App.xaml.cs`
