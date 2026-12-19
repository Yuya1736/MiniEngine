// 用户玩法脚本：拾取物（角色进入触发器时记录日志并销毁自身）。
using System.Text.Json;

namespace GameScripts;
// 拾取物：被角色碰到时记一条日志并销毁自身；_collected 防止重复触发。
// 通常挂在带触发器的拾取物实体上，被玩家碰到后消失。
internal sealed class Pickup : IScript
{
    private readonly ulong _entity;
    private readonly PickupProperties _properties;
    // 同一拾取物只结算一次，防止连续触发重复删除。
    private bool _collected;

    public Pickup(ulong entity, PickupProperties properties)
    {
        _entity = entity;
        _properties = properties;
    }

    // 拾取物不需要逐帧逻辑，保留空 Update 只是满足接口。
    public void Update(float delta)
    {
        _ = delta;
    }

    public void OnTrigger(ulong other, bool entered)
    {
        // 只处理“进入”事件；已收集或碰到非角色实体都直接忽略。
        if (!entered || _collected || !EngineApi.HasCharacterController(other))
        {
            return;
        }

        // 先置位再销毁，即使销毁流程再次触发事件，也不会重复日志和删除。
        _collected = true;
        // 日志交给引擎输出，可在引擎控制台按级别过滤。
        EngineApi.Log(LogLevel.Info, $"Collected {_properties.Label}");
        // 销毁由引擎执行；托管实例会等到 Destroy 或 Shutdown 时才从字典移除。
        EngineApi.DestroyEntity(_entity);
    }

    public void OnCollision(ulong other, bool entered)
    {
        _ = other;
        _ = entered;
    }
}

// 拾取物名称，仅用于日志显示。
internal sealed class PickupProperties
{
    public string Label { get; set; } = "Pickup";

    internal static PickupProperties Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ScriptJsonContext.Default.PickupProperties)
                   ?? new PickupProperties();
        }
        catch (JsonException exception)
        {
            EngineApi.Log(LogLevel.Warning, $"Pickup properties: {exception.Message}");
            return new PickupProperties();
        }
    }
}
