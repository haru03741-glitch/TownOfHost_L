using TownOfHostL.Modules;

namespace TownOfHostL.Roles.Core.Interfaces;

public readonly record struct GavelState(bool Ready, int Tasks = 0, int Left = int.MaxValue, bool Spent = false, string Why = null);

public interface IGavelUser
{
    GavelState Gavel => new((this as ISelfVoter)?.CanUseVoted() ?? true);
    bool KeepsSelfVote => false;
    bool OnGavel(PlayerControl target) => GavelAbility.VoteFor((RoleBase)this, target.PlayerId);
}

public interface IGavelInMeeting : IGavelUser
{
}
