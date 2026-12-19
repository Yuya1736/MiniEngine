// 用户玩法脚本（测试用）：故意抛异常，验证托管异常不跨 C ABI 传播。
namespace GameScripts;
// 异常隔离的测试脚本：第一次 Update 抛异常后，导出层会禁用该实例并记录错误，
// 用来验证托管异常不会穿过 C ABI 传播到 C++。
internal sealed class ThrowingScript : IScript
{
    public void Update(float delta)
    {
        _ = delta;
        // 故意每次 Update 都抛；导出层捕获后会移除实例，因此只会看到一次错误日志。
        throw new InvalidOperationException("Intentional managed exception for ABI containment test");
    }

    public void OnTrigger(ulong other, bool entered)
    {
        _ = other;
        _ = entered;
    }

    public void OnCollision(ulong other, bool entered)
    {
        _ = other;
        _ = entered;
    }
}
