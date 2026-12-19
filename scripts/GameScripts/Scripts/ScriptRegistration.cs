// 用户玩法侧的唯一注册点：把 Scripts/ 下的脚本类型登记到引擎提供的 ScriptRegistry。
// 新增、重命名或删除脚本时只改这个文件（和脚本文件本身），不需要碰 Engine/ 目录。
// 登记顺序就是导出给引擎的目录顺序，也会出现在编辑器的脚本下拉框里；
// 这里的名字必须与 assets/scenes/*.scene.json 里的 script.name 完全一致（区分大小写）。
namespace GameScripts;

internal static partial class ScriptRegistry
{
    private static partial void RegisterAll()
    {
        Register("PlayerController",
            (entity, json) => new PlayerController(entity, PlayerControllerProperties.Parse(json)));
        Register("ThirdPersonCamera",
            (entity, json) =>
                new ThirdPersonCamera(entity, ThirdPersonCameraProperties.Parse(json)));
        Register("DoorTrigger",
            (entity, json) => new DoorTrigger(entity, DoorTriggerProperties.Parse(json)));
        Register("Pickup", (entity, json) => new Pickup(entity, PickupProperties.Parse(json)));
        Register("ThrowingScript", (_, _) => new ThrowingScript());
        Register("CollisionProbe", (_, _) => new CollisionProbe());
        Register("AbiProbe", (entity, json) => new AbiProbe(entity, AbiProbeProperties.Parse(json)));
    }
}