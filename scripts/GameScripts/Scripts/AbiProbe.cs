// 用户玩法脚本（测试用）：第一帧自检建实体、缩放、射线、鼠标等 ABI 通路。
using System.Text.Json;

namespace GameScripts;
// ABI 探针：启动后只执行一次，依次验证建实体、缩放、射线、鼠标这几条接口通路。
// 各步骤由 JSON 属性开关控制，便于在场景里单独排查某个能力。
internal sealed class AbiProbe : IScript
{
    private readonly ulong _entity;
    private readonly AbiProbeProperties _properties;
    // 自检只适合做一次；置位后后续帧直接空转。
    private bool _ran;

    public AbiProbe(ulong entity, AbiProbeProperties properties)
    {
        _entity = entity;
        _properties = properties;
    }

    public void Update(float delta)
    {
        _ = delta;
        // 只在第一帧执行；否则每帧都会刷屏并不断创建实体。
        if (_ran)
        {
            return;
        }
        _ran = true;

        // 拿不到自身位置就从原点开始，后续步骤仍会执行，便于观察失败原因。
        var own = EngineApi.GetPosition(_entity) ?? new Vec3();
        if (_properties.CreateEntity)
        {
            var spawned = EngineApi.CreateEntity(_properties.SpawnTag);
            if (spawned != EngineApi.InvalidEntity)
            {
                // 新实体只设位置和缩放，脚本不接管其生命周期，便于观察 ABI 是否生效。
                EngineApi.SetPosition(spawned,
                    new Vec3(own.X + 2.0f, own.Y + 0.5f, own.Z));
                // 取不到缩放时按 1,1,1 兜底，避免拿 default 的 0 去参与计算。
                var scale = EngineApi.GetScale(spawned) ?? new Vec3(1.0f, 1.0f, 1.0f);
                EngineApi.SetScale(spawned,
                    new Vec3(scale.X + 0.5f, scale.Y + 0.5f, scale.Z + 0.5f));
                EngineApi.Log(LogLevel.Info, $"AbiProbe created entity={spawned}");
            }
            else
            {
                EngineApi.Log(LogLevel.Error, "AbiProbe entity creation failed");
            }
        }

        if (_properties.Raycast)
        {
            // 从自身头顶向下打一条射线，忽略自己，检查地面命中情况和距离。
            var origin = new Vec3(own.X, own.Y + 1.0f, own.Z);
            // 射线结果只用于验证 ABI，不参与玩法。
            if (EngineApi.Raycast(origin, new Vec3(0.0f, -1.0f, 0.0f),
                    _properties.RayDistance, _entity, out var hitEntity,
                    out var distance, out _))
            {
                // 只关心是否命中与距离，命中点用弃元忽略。
                EngineApi.Log(LogLevel.Info,
                    $"AbiProbe ray hit entity={hitEntity} distance={distance:F2}");
            }
            else
            {
                EngineApi.Log(LogLevel.Warning, "AbiProbe ray miss");
            }
        }

        // 鼠标状态是“本帧快照”：delta 是相对上一帧的位移，position 是窗口坐标。
        if (_properties.ReportMouse)
        {
            var mouseDelta = EngineApi.GetMouseDelta() ?? new Vec2();
            var position = EngineApi.GetMousePosition();
            var left = EngineApi.IsMouseButtonDown(MouseButton.Left) ? 1 : 0;
            // 三类鼠标数据拼成一条日志，避免每帧多行刷屏。
            EngineApi.Log(LogLevel.Info,
                $"AbiProbe mouse left={left} delta={mouseDelta.X:F2},{mouseDelta.Y:F2} " +
                $"position={position.X:F2},{position.Y:F2} " +
                $"scroll={EngineApi.GetMouseScrollDelta():F2}");
        }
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

// ABI 自检开关：分别控制创建实体、射线检测、鼠标状态三条验证路径。
internal sealed class AbiProbeProperties
{
    public bool CreateEntity { get; set; } = true;
    public string SpawnTag { get; set; } = "SpawnedByAbi";
    public bool Raycast { get; set; } = true;
    public float RayDistance { get; set; } = 10.0f;
    public bool ReportMouse { get; set; } = true;

    internal static AbiProbeProperties Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ScriptJsonContext.Default.AbiProbeProperties)
                   ?? new AbiProbeProperties();
        }
        catch (JsonException exception)
        {
            EngineApi.Log(LogLevel.Warning, $"AbiProbe properties: {exception.Message}");
            return new AbiProbeProperties();
        }
    }
}
