// 用户玩法脚本：门触发器（角色进入时平滑抬高门，离开时放回原位）。
using System.Text.Json;

namespace GameScripts;
// 门脚本：挂在触发器上；带角色控制器的实体进入时把门抬高，离开时放回原位。
// 触发器通常是覆盖门口的体积，门本体按标签查找，脚本只改门的 Y 坐标。
internal sealed class DoorTrigger : IScript
{
    private readonly DoorTriggerProperties _properties;
    // 门实体延迟按标签查找；_closedHeight 记住初始高度，作为“关”状态的端点。
    private ulong _door = EngineApi.InvalidEntity;
    private float _closedHeight;
    private bool _open;

    public DoorTrigger(ulong entity, DoorTriggerProperties properties)
    {
        // 触发器实体自身不参与计算，只使用它携带的配置。
        _ = entity;
        _properties = properties;
    }

    public void Update(float delta)
    {
        if (_door == EngineApi.InvalidEntity)
        {
            _door = EngineApi.FindEntityByTag(_properties.DoorTag);
            if (_door == EngineApi.InvalidEntity)
            {
                // 门还没加载出来，这一帧先不动作。
                return;
            }
            // 第一次找到门时记下关闭高度；之后门在动也不重新取，基准保持不变。
            _closedHeight = EngineApi.GetPosition(_door)?.Y ?? 0.0f;
        }

        var position = EngineApi.GetPosition(_door);
        if (position == null)
        {
            // 门被销毁：清空缓存，等下次重新查找。
            _door = EngineApi.InvalidEntity;
            return;
        }

        // 目标高度只有“关”和“开”两档；每帧最多移动 speed*delta，
        // 接近目标时直接吸附，避免在终点附近来回抖动。
        // OpenHeight 是相对关闭高度的偏移，不是世界坐标里的绝对高度。
        var targetHeight = _closedHeight + (_open ? _properties.OpenHeight : 0.0f);
        var y = position.Value.Y;
        // Speed 是每秒上升高度，乘 delta 后才是这一帧的步长。
        var step = MathF.Max(_properties.Speed, 0.0f) * delta;
        if (MathF.Abs(targetHeight - y) <= step)
        {
            y = targetHeight;
        }
        else
        {
            // MathF.Sign 决定往开还是往关方向移动，两者共用同一段插值代码。
            y += MathF.Sign(targetHeight - y) * step;
        }

        // 只改 Y，保留原来的 X/Z，所以门是垂直升降而不是平移。
        EngineApi.SetPosition(_door, new Vec3(position.Value.X, y, position.Value.Z));
    }

    public void OnTrigger(ulong other, bool entered)
    {
        // 只有带角色控制器的实体算玩家；_open 表示门当前应当开着。
        // 离开时引擎会再调用一次并传 entered=false，所以门能自动关上。
        if (EngineApi.HasCharacterController(other))
        {
            _open = entered;
        }
    }

    public void OnCollision(ulong other, bool entered)
    {
        _ = other;
        _ = entered;
    }
}

// 门的目标标签、开启时上升的高度和升降速度。
internal sealed class DoorTriggerProperties
{
    public string DoorTag { get; set; } = "Door";
    public float OpenHeight { get; set; } = 3.5f;
    public float Speed { get; set; } = 2.4f;

    internal static DoorTriggerProperties Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ScriptJsonContext.Default.DoorTriggerProperties)
                   ?? new DoorTriggerProperties();
        }
        catch (JsonException exception)
        {
            EngineApi.Log(LogLevel.Warning, $"DoorTrigger properties: {exception.Message}");
            return new DoorTriggerProperties();
        }
    }
}
