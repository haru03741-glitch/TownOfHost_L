namespace TownOfHostL.Roles.Core.Interfaces;

public interface ISystemTypeUpdateHook
{
    public bool UpdateReactorSystem(ReactorSystemType reactorSystem, byte amount) => true;
    public bool UpdateHeliSabotageSystem(HeliSabotageSystem heliSabotageSystem, byte amount) => true;
    public bool UpdateLifeSuppSystem(LifeSuppSystemType lifeSuppSystem, byte amount) => true;
    public bool UpdateHudOverrideSystem(HudOverrideSystemType hudOverrideSystem, byte amount) => true;
    public bool UpdateHqHudSystem(HqHudSystemType hqHudSystemType, byte amount) => true;
    public bool UpdateSwitchSystem(SwitchSystem switchSystem, byte amount) => true;
    public bool UpdateDoorsSystem(DoorsSystemType doorsSystem, byte amount) => true;
}