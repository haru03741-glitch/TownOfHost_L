namespace TownOfHostL.Attributes;

public sealed class GameModuleInitializerAttribute : InitializerAttribute<GameModuleInitializerAttribute>
{
    public GameModuleInitializerAttribute() : base() { }
    public GameModuleInitializerAttribute(InitializePriority priority) : base(priority) { }
}
