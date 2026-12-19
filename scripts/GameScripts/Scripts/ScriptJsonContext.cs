// 用户玩法脚本的属性 JSON 源生成上下文（NativeAOT 不支持运行期反射，必须登记每个属性类型）。
using System.Text.Json.Serialization;

namespace GameScripts;
// NativeAOT 下反射被裁剪，JsonSerializer 无法在运行时扫描类型；源生成器会在编译期
// 为下面每个类型生成序列化代码，camelCase 命名和忽略大小写也不必依赖反射。
// 每个可配置属性类型都要在这里登记，漏登记会在 NativeAOT 运行时报错。
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(PlayerControllerProperties))]
[JsonSerializable(typeof(ThirdPersonCameraProperties))]
[JsonSerializable(typeof(DoorTriggerProperties))]
[JsonSerializable(typeof(PickupProperties))]
[JsonSerializable(typeof(AbiProbeProperties))]
internal partial class ScriptJsonContext : JsonSerializerContext
{
}
