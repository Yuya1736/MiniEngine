// 引擎提供的脚本→引擎调用封装：把 L3D_EngineApiV1 函数表的裸指针调用包装成 C# 风格 API。
// 本文件属于引擎底层（Engine/），玩法脚本只需调用 EngineApi.*，不要修改这里的表结构或指针调用。
using System.Text;

namespace GameScripts;
// 对函数表的薄封装：把“指针调用 + 错误码”包装成 C# 风格的返回值，并统一做就绪检查。
// 用函数表而不是逐函数 P/Invoke，好处是 DLL 不必静态导入每个引擎符号，双方只约定一张表。
// 未就绪时：读取类返回 null/false/0，写入类变成空操作，绝不抛异常。
// 这些方法都很薄，真正的校验在 C++ 侧；C# 侧只负责安全检查和类型转换。
internal static unsafe class EngineApi
{
    public const uint AbiVersion = 1;
    // 引擎用 ulong.MaxValue 表示“实体不存在”；C# 侧只把它当句柄比较，绝不当作指针。
    public const ulong InvalidEntity = ulong.MaxValue;

    // 保存表的副本；脚本运行期间引擎保证表中函数与 UserData 一直有效。
    private static EngineApiV1 s_api;
    private static bool s_ready;

    public static bool Ready => s_ready;

    // 由引擎在加载插件后调用一次：先校验版本、表大小和每个函数指针，
    // 避免运行期因空指针或版本错位而崩溃。全部通过后才置 Ready。
    public static bool Initialize(EngineApiV1* api)
    {
        if (api == null || api->AbiVersion != AbiVersion ||
            api->StructSize < (uint)sizeof(EngineApiV1) || api->UserData == null)
        {
            return false;
        }

        if (api->LogMessage == null || api->GetPosition == null || api->SetPosition == null ||
            api->GetRotationEuler == null || api->SetRotationEuler == null ||
            api->GetVelocity == null || api->SetVelocity == null || api->IsGrounded == null ||
            api->IsKeyDown == null || api->FindEntityByTag == null ||
            api->HasCharacterController == null || api->DestroyEntity == null ||
            api->CreateEntity == null || api->Raycast == null ||
            api->IsMouseButtonDown == null || api->GetMouseDelta == null ||
            api->GetMousePosition == null || api->GetMouseScrollDelta == null ||
            api->GetScale == null || api->SetScale == null)
        {
            return false;
        }

        // 复制整张表到自己的静态字段，之后调用都走副本，不保存引擎传入的指针。
        s_api = *api;
        s_ready = true;
        return true;
    }

    // 关闭后所有包装方法都变成空操作，避免卸载阶段继续回调可能已失效的引擎对象。
    public static void Shutdown()
    {
        s_ready = false;
        s_api = default;
    }

    // 日志统一走引擎，脚本不要直接写控制台，否则 NativeAOT 下可能根本看不到输出。
    public static void Log(LogLevel level, string message)
    {
        if (!s_ready)
        {
            return;
        }

        // 引擎只认识字节指针：先编码成 UTF-8，再用 fixed 钉住托管数组，防止 GC 搬走它。
        // 长度按字节数传，而不是字符数。
        var bytes = Encoding.UTF8.GetBytes(message);
        fixed (byte* pointer = bytes)
        {
            s_api.LogMessage(s_api.UserData, (int)level, pointer, (uint)bytes.Length);
        }
    }

    public static Vec3? GetPosition(ulong entity)
    {
        if (!s_ready)
        {
            return null;
        }

        // 结果由引擎写进栈上的 value；返回非 0 才代表实体有效，否则以 null 表示失败。
        Vec3 value;
        return s_api.GetPosition(s_api.UserData, entity, &value) != 0 ? value : null;
    }

    // 写入只是把值交给引擎，具体何时生效（例如物理步进之后）由引擎决定。
    public static void SetPosition(ulong entity, Vec3 value)
    {
        if (s_ready)
        {
            s_api.SetPosition(s_api.UserData, entity, value);
        }
    }

    // 旋转以欧拉角（度）表示，而不是四元数；顺序按引擎约定。
    public static Vec3? GetRotationEuler(ulong entity)
    {
        if (!s_ready)
        {
            return null;
        }

        Vec3 value;
        return s_api.GetRotationEuler(s_api.UserData, entity, &value) != 0 ? value : null;
    }

    // 写入时同样以度为单位，轴顺序与读取保持一致。
    public static void SetRotationEuler(ulong entity, Vec3 value)
    {
        if (s_ready)
        {
            s_api.SetRotationEuler(s_api.UserData, entity, value);
        }
    }

    // 速度单位是“每秒”，乘以 delta 可估算这一帧的位移。
    public static Vec3? GetVelocity(ulong entity)
    {
        if (!s_ready)
        {
            return null;
        }

        Vec3 value;
        return s_api.GetVelocity(s_api.UserData, entity, &value) != 0 ? value : null;
    }

    // 速度交给角色控制器/物理积分，脚本不应同时直接改位置，否则两者会打架。
    public static void SetVelocity(ulong entity, Vec3 value)
    {
        if (s_ready)
        {
            s_api.SetVelocity(s_api.UserData, entity, value);
        }
    }

    // 跳跃前查询，避免角色在空中起跳；判定由引擎的物理查询给出。
    public static bool IsGrounded(ulong entity)
    {
        return s_ready && s_api.IsGrounded(s_api.UserData, entity) != 0;
    }

    // 只读取快照，不消耗事件；同一帧内多次查询结果一致。
    public static bool IsKeyDown(KeyCode key)
    {
        return s_ready && s_api.IsKeyDown(s_api.UserData, (int)key) != 0;
    }

    // 标签重复时返回哪一个由引擎决定，场景里应保证标签唯一。
    public static ulong FindEntityByTag(string tag)
    {
        if (!s_ready)
        {
            return InvalidEntity;
        }

        // 字符串同样以 UTF-8 字节 + 长度传入；找不到时引擎返回 InvalidEntity。
        var bytes = Encoding.UTF8.GetBytes(tag);
        fixed (byte* pointer = bytes)
        {
            return s_api.FindEntityByTag(s_api.UserData, pointer, (uint)bytes.Length);
        }
    }

    // 带角色控制器的实体才能当玩家；移动、跳跃和开门都靠它区分真假“人”。
    public static bool HasCharacterController(ulong entity)
    {
        return s_ready && s_api.HasCharacterController(s_api.UserData, entity) != 0;
    }

    // 实体 id 由引擎发放，脚本只保存和回传，不能把它解引用成 C++ 指针。
    public static void DestroyEntity(ulong entity)
    {
        if (s_ready)
        {
            s_api.DestroyEntity(s_api.UserData, entity);
        }
    }

    public static ulong CreateEntity(string tag)
    {
        if (!s_ready)
        {
            return InvalidEntity;
        }

        var bytes = Encoding.UTF8.GetBytes(tag);
        fixed (byte* pointer = bytes)
        {
            return s_api.CreateEntity(s_api.UserData, pointer, (uint)bytes.Length);
        }
    }

    // 命中点可用于放置特效或判断弹着位置；未命中时 out 值保持默认。
    public static bool Raycast(Vec3 origin, Vec3 direction, float maxDistance,
        ulong ignoreEntity, out ulong hitEntity, out float distance, out Vec3 point)
    {
        // 先把 out 参数置为确定值，保证引擎返回失败时调用方看到的状态也一致。
        hitEntity = InvalidEntity;
        distance = 0.0f;
        point = default;
        if (!s_ready)
        {
            return false;
        }

        ulong entityValue;
        float distanceValue;
        Vec3 pointValue;
        // ignoreEntity 通常传自身，避免射线一出发就命中发射者。
        var hit = s_api.Raycast(s_api.UserData, origin, direction, maxDistance, ignoreEntity,
            &entityValue, &distanceValue, &pointValue) != 0;
        if (!hit)
        {
            return false;
        }

        hitEntity = entityValue;
        distance = distanceValue;
        point = pointValue;
        return true;
    }

    public static bool IsMouseButtonDown(MouseButton button)
    {
        return s_ready && s_api.IsMouseButtonDown(s_api.UserData, (int)button) != 0;
    }

    // 位移是相对上一帧的增量，适合做视角旋转；滚动增量一般用于缩放。
    public static Vec2? GetMouseDelta()
    {
        if (!s_ready)
        {
            return null;
        }

        Vec2 value;
        s_api.GetMouseDelta(s_api.UserData, &value);
        return value;
    }

    // 鼠标坐标与增量使用同一套单位，可直接用于 UI 定位或视角旋转。
    public static Vec2 GetMousePosition()
    {
        if (!s_ready)
        {
            return default;
        }

        Vec2 value;
        s_api.GetMousePosition(s_api.UserData, &value);
        return value;
    }

    // 滚轮增量是这一帧的累计值，没有滚动时为 0。
    public static float GetMouseScrollDelta()
    {
        return s_ready ? s_api.GetMouseScrollDelta(s_api.UserData) : 0.0f;
    }

    // 缩放也属于 Transform，和位置、旋转一样由引擎统一管理。
    public static Vec3? GetScale(ulong entity)
    {
        if (!s_ready)
        {
            return null;
        }

        Vec3 value;
        return s_api.GetScale(s_api.UserData, entity, &value) != 0 ? value : null;
    }

    public static void SetScale(ulong entity, Vec3 value)
    {
        if (s_ready)
        {
            s_api.SetScale(s_api.UserData, entity, value);
        }
    }
}
