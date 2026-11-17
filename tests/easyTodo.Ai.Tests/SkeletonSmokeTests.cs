using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

/// <summary>
/// 骨架冒烟测试：验证测试管线与 easyTodo.App 引用可用。后续以第 8.7 节验证清单逐条正反例单测替换
/// （RequestBodyComposer 合并引擎、ProviderCatalog 收敛器、ApiKeyCipher 密文往返）。
/// </summary>
public class SkeletonSmokeTests
{
    [Fact]
    public void Test_pipeline_runs()
    {
        true.ShouldBeTrue();
    }
}
