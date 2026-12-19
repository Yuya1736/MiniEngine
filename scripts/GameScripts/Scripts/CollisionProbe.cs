// 用户玩法脚本（测试用）：把碰撞 enter/exit 事件写进日志。
namespace GameScripts;
// 碰撞探针：把 enter/exit 事件写进日志，方便确认引擎的碰撞回调确实送达了脚本。
internal sealed class CollisionProbe : IScript
{
    public void Update(float delta)
    {
        _ = delta;
    }

    public void OnTrigger(ulong other, bool entered)
    {
        _ = other;
        _ = entered;
    }

    public void OnCollision(ulong other, bool entered)
    {
        // 日志区分 enter/exit 并带上对方 id，便于核对事件顺序。
        EngineApi.Log(LogLevel.Info,
            $"CollisionProbe: {(entered ? "enter" : "exit")} other={other}");
    }
}
