using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TownOfHostL.SettingsUI;

internal static class DemoRules
{
    private const string Table = """
        *|見本を出さない|-
        *|^一緒に出る役職|With
        *|^一緒に出ない役職|Without
        *|同時に出ない役職|Without
        *|この役職も必ず出る|With
        *|^付ける役職|Give
        c|役職が出る人数|RoleCount
        s|薪 1 本で燃える時間|Fire
        s|凍えるまでの時間|Cold
        s|空腹になるまでの時間|Hunger
        s|雪崩が来るまでの時間|Limit
        s|物資を 1 回拾う時間|Crate
        s|吹雪が来る間隔|StormWait
        s|吹雪の長さ|Storm
        x|の冷え方|Rate
        x|(キル|能力)クールの倍率|Rate
        c|増える票|Votes
        s|間隔$|Every
        sxc|短く|短縮|減少|増加|増える|増やす|伸び|延ばす|足す|加算|早く|遅延を|ペナルティ|上限|下限|限界|回復|消費|縮め|-
        s|最初のキル|FirstKill
        s|(キル|撃て|発砲).*(クール|待ち時間|できるまで)|KillCool
        s|キルクール|KillCool
        s|ベント.*(入れるまで|待ち時間|クール)|VentCool
        s|(緊急会議|緊急招集|緊急ボタン)|ButtonCool
        s|(クールダウン|クールタイム|クール|待ち時間|使えるまでの時間|起こせるまでの時間)|AbilityCool
        s|(会議時間|議論時間|投票時間|会議の時間)|Meeting
        s|^次に|AbilityCool
        s|(リアクター|酸素).*制限時間|Limit
        s|(までの(時間|秒数)|遅延|遅れて|に(必要な|要る)時間)|Delay
        s|(続く|続ける|継続|効果時間|している時間|出ている時間|見える時間|長さ|継続秒数|時間)( ?[(（].*)?$|Duration
        b|通信妨害中でも|Comms
        b|ベントを(使えない|使えなくする|使用できない)|!Vent
        b|ベントを?(使える|使用できる|使用可能)|Vent
        b|ベントが(使える|入れる)|Vent
        b|サボタージュを(使えない|起こせなくする)|!Sabo
        b|サボタージュ(を|が)(使用できる|使える|起こせる)|Sabo
        b|(インポスターと同じ(広さ|視界)|インポスター視界)|ImpVision
        b|^ライティング|ImpVision
        xp|減少|回復|冷え|腹持ち|-
        xp|(視界|視野)|Vision
        x|^加速値|SpeedAdd
        xp|(速度|スピード|速さ)|Speed
        cx|(移動距離|倍率|場所|必要)|-
        cxz|(範囲|距離|半径)|Range
        c|(に必要|以上|以下|未満|最少)|-
        c|(ガード可能回数|キルガード回数|ガード回数)|Guard
        b|(キルを防げる|一回キルを防)|GuardB
        c|(使えるように|発動|自覚).*タスク|TaskTrigger
        c|タスク.*(発動|自覚|見える|使える)|TaskTrigger
        c|(タスク|タスク数|タスクの数)$|Tasks
        b|(ない|なくする|なくなる)$|Not
        b|道連れにする$|Revenge
        b|推測できる$|Guess
        b|(を付与する|属性を付ける|に付与される)$|Give
        b|アサイン(する|される)$|Assign
        b|(追加勝利|追加勝利する|勝利できる|勝てる)$|Win
        b|矢印.*(表示する|見える|出す|わかる|分かる)$|Arrow
        b|フラッシュ.*(見える|起きる|起こる|表示する)$|Flash
        b|始まる場所をばらばらにする|Spawn
        b|(テレポートする|ワープする)$|Teleport
        b|変身できる$|Morph
        b|自覚できない$|Awake
        b|(をキルできる|を裁ける|もキルできる|にキルできる)$|KillB
        b|(見える|分かる|わかる|確認できる|表示する)$|See
        p|(割合|減少|倍率|率を|体力|音量|大きさ|広さ)|-
        p|.|Chance
        c|最大(アサイン|人数)|People
        c|(勝利|要る|まで|タスク|ポイント|キル数)|-
        c|(回数|弾数|弾の数|使える数)( ?[(（].*)?$|Uses
        c|回数|Uses
        """;

    private static List<(string kinds, Regex name, string scene)> _rules;
    private static readonly Dictionary<string, string> Found = new();

    internal static string For(char kind, string japanese)
    {
        string key = kind + japanese;
        if (Found.TryGetValue(key, out var scene)) return scene;
        if (_rules == null)
        {
            _rules = new();
            foreach (var raw in Table.Split('\n'))
            {
                var line = raw.Trim();
                int a = line.IndexOf('|'), b = line.LastIndexOf('|');
                if (a < 0 || b <= a) continue;
                _rules.Add((line[..a], new Regex(line[(a + 1)..b], RegexOptions.CultureInvariant), line[(b + 1)..]));
            }
        }
        foreach (var (kinds, name, to) in _rules)
        {
            if (kinds != "*" && kinds.IndexOf(kind) < 0 || !name.IsMatch(japanese)) continue;
            scene = to is "-" or "Not" ? null : to;
            break;
        }
        return Found[key] = scene;
    }

    internal static string Vanilla(StringNames title) => title switch
    {
        StringNames.GameKillCooldown => "KillCool",
        StringNames.GamePlayerSpeed => "Speed",
        StringNames.GameCrewLight or StringNames.GameImpostorLight => "Vision",
        StringNames.GameKillDistance => "Range",
        StringNames.GameVisualTasks => "Visual",
        StringNames.GameNumImpostors => "People",
        StringNames.GameNumMeetings => "Uses",
        StringNames.GameEmergencyCooldown => "ButtonCool",
        StringNames.GameDiscussTime or StringNames.GameVotingTime => "Meeting",
        StringNames.GameAnonymousVotes => "Anon",
        StringNames.GameConfirmImpostor => "Confirm",
        StringNames.GameCommonTasks or StringNames.GameShortTasks or StringNames.GameLongTasks => "Tasks",
        _ => null,
    };
}
