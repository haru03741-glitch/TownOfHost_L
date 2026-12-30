using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface IGavelUser
{
    bool UsesGavel { get; }
    bool GavelReady { get; }
    void OnGavel(PlayerControl target);

    static void Press(MeetingHud meetingHud, PlayerControl user, PlayerControl target, IGavelUser role)
    {
        _ = new LateTask(() =>
        {
            if (!meetingHud || !user || !target || meetingHud.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding) return;
            meetingHud.RpcClearVote(user.PlayerId);
            bool ready = user.IsAlive() && target.IsAlive() && user.PlayerId != target.PlayerId && role.GavelReady;
            Logger.Info($"{user.GetNameWithRole()} => {target.GetNameWithRole()} ready={ready}", "Gavel");
            if (ready) role.OnGavel(target);
            else if (user.IsAlive()) Utils.SendMessage(Translator.GetString("GavelNotReady"), user.PlayerId);
        }, 0.1f, "Gavel");
    }

    static string Hint(string color) => $"<color={color}>{Translator.GetString("GavelHint")}</color>";
}
