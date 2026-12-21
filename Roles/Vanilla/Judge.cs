using System;
using UnityEngine;

using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Vanilla;

public sealed class Judge : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.CreateForVanilla(
            typeof(Judge),
            player => new Judge(player),
            RoleTypes.Judge,
            "#8cffff",
            flags: RoleFlags.NoComingOutOption
        );
    public Judge(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    { }

    private bool isMisfire = false;
    private int limitAbility = 1;

    public override bool CallJudgeVote(PlayerControl voter, PlayerControl votefor, ref byte ExilePlayerid)
        => JudgeOverrule(voter, votefor, ref ExilePlayerid, ref isMisfire, ref limitAbility,
            // バニラのジャッジと同じくインポスター陣営のみ
            player => player.GetCustomRole().GetCustomRoleTypes()
                is CustomRoleTypes.Impostor or CustomRoleTypes.Madmate);

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
        => SetMisfireDeathReason(this, exiled, ref isMisfire);

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
        => isForMeeting && Is(seer) && Is(seen ?? seer)
            ? MeetingHint(this, limitAbility, Main.NormalOptions.GetFloat(FloatOptionNames.JudgeTaskRequirementPercentage)) : "";

    /// <summary>
    /// 会議中、本人の名前の下に出す案内。裁決できるなら押し方を、タスクが足りないなら残りの数を出す。<br/>
    /// 木槌のボタンは他の人の欄を選ぶまで画面に出ないので、案内が無いと使えることに気づけない。
    /// </summary>
    /// <param name="requirement">裁決に必要なタスクの割合 (%)</param>
    public static string MeetingHint(RoleBase role, int limitAbility, float requirement)
    {
        if (!role.Player.IsAlive() || limitAbility <= 0 || !Modules.SelfVoteManager.Canuseability()) return "";
        // 本編の木槌のボタンが出る条件と同じ: 終えた数 / 全部の数 >= 割合
        var tasks = role.MyTaskState;
        int remaining = Mathf.CeilToInt(tasks.AllTasksCount * requirement / 100f) - tasks.CompletedTasksCount;
        var text = remaining > 0
            ? string.Format(Translator.GetString("JudgeMeetingTasksLeft"), remaining)
            : Translator.GetString("JudgeMeetingReady");
        return text.Color(role.Player.GetRoleColor());
    }

    /// <summary>
    /// ジャッジの裁決の共通判定。<br/>
    /// バニラ同様、裁決先がキル対象なら相手を、そうでなければジャッジ自身を追放する。
    /// </summary>
    /// <param name="isMisfire">誤爆したかどうか。死因の設定に使う</param>
    /// <param name="limitAbility">残りの裁決回数。バニラ側の使用回数管理は
    /// AntiBlackout 有効時に消費されないため、ホスト側でも数える</param>
    /// <param name="canJudge">裁決対象にできるかどうかの判定</param>
    public static bool JudgeOverrule(PlayerControl voter, PlayerControl votefor, ref byte ExilePlayerid,
                                     ref bool isMisfire, ref int limitAbility,
                                     Func<PlayerControl, bool> canJudge)
    {
        ExilePlayerid = byte.MaxValue;
        if (voter == null || votefor == null) return false;
        if (!votefor.IsAlive()) return false;
        if (limitAbility <= 0)
        {
            Logger.Info($"{voter.GetNameWithRole()} は裁決回数を使い切っています", "Judge");
            return false;
        }
        limitAbility--;

        if (canJudge(votefor))
        {
            ExilePlayerid = votefor.PlayerId;
            votefor.SetRealKiller(voter);
        }
        else
        {
            // 誤爆。ジャッジ自身が追放される
            isMisfire = true;
            ExilePlayerid = voter.PlayerId;
        }
        return true;
    }

    /// <summary>
    /// 死因の設定。<br/>
    /// ExileControllerWrapUpPatch が死因を Vote で上書きした後に呼ばれるため、ここで設定する。
    /// </summary>
    public static void SetMisfireDeathReason(RoleBase roleClass, NetworkedPlayerInfo exiled, ref bool isMisfire)
    {
        if (!isMisfire || exiled == null) return;
        isMisfire = false;
        if (exiled.PlayerId != roleClass.Player.PlayerId) return;
        roleClass.MyState.DeathReason = CustomDeathReason.Misfire;
    }
}
