using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core.Interfaces;

public interface ISelfVoter
{
    public void AddSelfVoter(PlayerControl player) => SelfVoteManager.AddSelfVotes(player);

    public bool CanUseVoted() => false;

    public bool IsCantUse() => false;
}
