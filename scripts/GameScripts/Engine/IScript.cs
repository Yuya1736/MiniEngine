// 引擎提供的脚本生命周期契约：用户脚本实现这三个回调，由 NativeExports 按实例句柄转发。
namespace GameScripts;
// 每个脚本实例都实现这三个回调。引擎不持有 C# 对象引用，只凭句柄找到实例再转发事件。
// Update 每帧调用一次，delta 单位为秒；Trigger/Collision 在进入和离开时各调用一次。
// 与引擎生命周期的对应关系：
// Create -> 执行构造函数（类似 onCreate），此时属性已解析，实体 id 已传入；
// Update -> 每帧一次（onUpdate）；Destroy -> 从实例表移除（onDestroy），之后不再有回调。
internal interface IScript
{
    void Update(float delta);
    // other 是事件另一方的实体 id；entered 为 true 表示进入，false 表示离开。
    void OnTrigger(ulong other, bool entered);
    // 触发事件来自触发器体积重叠，碰撞事件来自实体实体碰撞，两者参数含义一致。
    void OnCollision(ulong other, bool entered);
}
