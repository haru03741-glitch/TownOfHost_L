namespace TownOfHostL.Roles.Core.Interfaces;

public interface IKiller
{
    public bool CanKill => true;
    public bool IsKiller => CanKill;

    public bool CanUseKillButton() => CanKill;
    public float CalculateKillCooldown() => Options.DefaultKillCooldown;
    public void OnInitialKillCooldown(float seconds) { }
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => true;
    public bool GhostDoesTasks => false;

    public void OnCheckMurderAsKiller(MurderInfo info) { }
    public bool OnCheckMurderBeforeGuards(MurderInfo info) => true;
    public void OnMurderPlayerAsKiller(MurderInfo info) { }

    public bool OverrideKillButtonText(out string text)
    {
        text = default;
        return false;
    }

    public void OnCheckMurderDontKill(MurderInfo info) { }
}
