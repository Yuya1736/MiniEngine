// 用户玩法脚本：玩家移动（WASD 水平速度 + 空格跳跃 + 朝向移动方向）。
// 本目录（Scripts/）由玩法开发维护；新增脚本请同步在 ScriptRegistration.cs 里登记。
using System.Text.Json;

namespace GameScripts;
// 玩家移动脚本：把 WASD 折算成水平速度，落地时响应空格跳跃，并让角色面朝移动方向。
// 它不直接改位置，而是把速度交给引擎的角色控制器/物理系统积分，碰撞因此仍由引擎负责。
internal sealed class PlayerController : IScript
{
    // 只保存实体 id 和配置，不缓存任何 C++ 对象；实体销毁后 id 自然失效。
    private readonly ulong _entity;
    private readonly PlayerControllerProperties _properties;

    public PlayerController(ulong entity, PlayerControllerProperties properties)
    {
        _entity = entity;
        _properties = properties;
    }

    public void Update(float delta)
    {
        // 以速度驱动，不依赖本帧时长，因此 delta 在这里用不到。
        _ = delta;
        // 取上一帧速度作为基础，保留引擎施加的重力等 Y 分量，只覆盖水平方向。
        var velocity = EngineApi.GetVelocity(_entity) ?? new Vec3();

        // 把按键折算成 -1/0/1 的轴向输入；W 让 Z 为负、S 为正，须与引擎坐标约定一致。
        var horizontal = 0.0f;
        var vertical = 0.0f;
        if (EngineApi.IsKeyDown(KeyCode.A)) horizontal -= 1.0f;
        if (EngineApi.IsKeyDown(KeyCode.D)) horizontal += 1.0f;
        if (EngineApi.IsKeyDown(KeyCode.W)) vertical -= 1.0f;
        if (EngineApi.IsKeyDown(KeyCode.S)) vertical += 1.0f;

        // 斜向同时按两个方向时长度为根号 2，归一化可避免斜着走比直着走更快。
        // 归一化只改长度、不改方向符号，所以“左右前后”仍然正确。
        var lengthSquared = horizontal * horizontal + vertical * vertical;
        if (lengthSquared > 1.0f)
        {
            var inverseLength = 1.0f / MathF.Sqrt(lengthSquared);
            horizontal *= inverseLength;
            vertical *= inverseLength;
        }

        // MoveSpeed 的单位是每秒，引擎会按 delta 把它积分成实际位移。
        velocity.X = horizontal * _properties.MoveSpeed;
        velocity.Z = vertical * _properties.MoveSpeed;
        // 仅在踩地时给向上速度，空中再按空格不会二段跳；水平速度则保持不变。
        if (EngineApi.IsKeyDown(KeyCode.Space) && EngineApi.IsGrounded(_entity))
        {
            // JumpSpeed 是起跳瞬间的向上速度，之后由引擎的重力逐帧拉回地面。
            velocity.Y = _properties.JumpSpeed;
        }

        // 移动是持续的：只要按键保持按下，每帧都会重新写入同样的水平速度。
        EngineApi.SetVelocity(_entity, velocity);
        // 用 atan2 把输入方向转成偏航角（度），让角色面朝移动方向；静止时不更新朝向。
        if (lengthSquared > 0.0001f)
        {
            var yaw = MathF.Atan2(horizontal, -vertical) * (180.0f / MathF.PI);
            EngineApi.SetRotationEuler(_entity, new Vec3(0.0f, yaw, 0.0f));
        }
    }

    // 玩家对触发和碰撞事件没有兴趣，空实现只为满足 IScript 约定。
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

// 属性类只影响玩法参数；引擎负责序列化并在创建脚本时传入，脚本不负责保存配置。
// 属性名按 camelCase 匹配，字段初始值即缺省配置。
internal sealed class PlayerControllerProperties
{
    public float MoveSpeed { get; set; } = 6.0f;
    public float JumpSpeed { get; set; } = 7.5f;

    internal static PlayerControllerProperties Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ScriptJsonContext.Default.PlayerControllerProperties)
                   ?? new PlayerControllerProperties();
        }
        catch (JsonException exception)
        {
            EngineApi.Log(LogLevel.Warning, $"PlayerController properties: {exception.Message}");
            return new PlayerControllerProperties();
        }
    }
}
