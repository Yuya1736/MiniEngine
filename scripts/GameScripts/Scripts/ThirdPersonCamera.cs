// 用户玩法脚本：第三人称跟随相机（按标签找目标，平滑移动到目标 + 偏移并注视目标）。
using System.Text.Json;

namespace GameScripts;
// 第三人称相机：按标签找到目标，平滑移动到“目标位置 + 偏移”，并始终注视目标。
// 这里是纯跟随，不做相机与墙体的遮挡检测。
internal sealed class ThirdPersonCamera : IScript
{
    private readonly ulong _entity;
    private readonly ThirdPersonCameraProperties _properties;
    // 目标延迟解析：场景加载顺序不保证玩家先于相机创建，先记无效值、之后每帧重试。
    private ulong _target = EngineApi.InvalidEntity;

    public ThirdPersonCamera(ulong entity, ThirdPersonCameraProperties properties)
    {
        _entity = entity;
        _properties = properties;
    }

    public void Update(float delta)
    {
        if (_target == EngineApi.InvalidEntity)
        {
            // 只在目标丢失时按标签查找，找到后缓存，避免每帧做字符串查询。
            _target = EngineApi.FindEntityByTag(_properties.TargetTag);
        }
        if (_target == EngineApi.InvalidEntity)
        {
            // 玩家还没生成或已经被销毁，这一帧先不跟随。
            return;
        }

        var targetPosition = EngineApi.GetPosition(_target);
        if (targetPosition == null)
        {
            // 目标已销毁：清空缓存，下一帧重新按标签查找。
            _target = EngineApi.InvalidEntity;
            return;
        }

        // Offset 是相对目标的位置差，不是世界坐标；长度不足时用默认值补齐。
        var offset = _properties.Offset;
        var desired = new Vec3(
            targetPosition.Value.X + (offset.Length > 0 ? offset[0] : 0.0f),
            targetPosition.Value.Y + (offset.Length > 1 ? offset[1] : 3.5f),
            targetPosition.Value.Z + (offset.Length > 2 ? offset[2] : 7.5f));

        // 首次运行若拿不到相机自身位置，就从目标位置起步，避免从原点突然飞过去。
        var current = EngineApi.GetPosition(_entity) ?? desired;
        // blend = 1 - e^(-k*dt)：与帧率无关的指数平滑，Smoothing 越大跟随越紧，
        // 且 dt 再大也不会过冲。
        var blend = 1.0f - MathF.Exp(-MathF.Max(_properties.Smoothing, 0.0f) * delta);
        var smoothed = new Vec3(
            current.X + (desired.X - current.X) * blend,
            current.Y + (desired.Y - current.Y) * blend,
            current.Z + (desired.Z - current.Z) * blend);
        EngineApi.SetPosition(_entity, smoothed);

        // 把“相机指向注视点”的方向拆成 yaw 与 pitch；水平距离为 0 时 atan2(0,0) 返回 0，
        // 不会产生 NaN。结果转成角度后写入欧拉角。
        // LookHeight 抬高注视点，让镜头看向角色上半身而不是脚底。
        var lookAt = new Vec3(targetPosition.Value.X,
            targetPosition.Value.Y + _properties.LookHeight, targetPosition.Value.Z);
        var dx = lookAt.X - smoothed.X;
        var dy = lookAt.Y - smoothed.Y;
        var dz = lookAt.Z - smoothed.Z;
        var horizontalLength = MathF.Sqrt(dx * dx + dz * dz);
        var yaw = MathF.Atan2(-dx, -dz) * (180.0f / MathF.PI);
        var pitch = MathF.Atan2(dy, horizontalLength) * (180.0f / MathF.PI);
        // 相机朝向用 pitch/yaw 表达，roll 固定为 0，避免画面绕视线倾斜。
        EngineApi.SetRotationEuler(_entity, new Vec3(pitch, yaw, 0.0f));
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

// 相机相对目标的偏移（依次为 X 左右、Y 高度、Z 后方）；LookHeight 是注视点高度，
// Smoothing 是跟随速度，越大越“贴身”。
internal sealed class ThirdPersonCameraProperties
{
    public string TargetTag { get; set; } = "Player";
    public float[] Offset { get; set; } = [0.0f, 3.6f, 7.5f];
    public float LookHeight { get; set; } = 1.2f;
    public float Smoothing { get; set; } = 8.0f;

    internal static ThirdPersonCameraProperties Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json,
                       ScriptJsonContext.Default.ThirdPersonCameraProperties)
                   ?? new ThirdPersonCameraProperties();
        }
        catch (JsonException exception)
        {
            EngineApi.Log(LogLevel.Warning, $"ThirdPersonCamera properties: {exception.Message}");
            return new ThirdPersonCameraProperties();
        }
    }
}
