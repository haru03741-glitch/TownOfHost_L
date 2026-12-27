using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;

namespace TownOfHostL.Modules;

/// <summary>
/// 設定のコードとプリセットに「使っているパック」を 1 行 (#packs=L,HM,a:アドオン) で入れ、読み込む時に、まだ入れていない物を受け取ってもらう。
/// UI のパックは人それぞれなので入れない。前の版は # の行を読み飛ばすので、コードはそのまま読める。
/// 役職の設定はパックを入れるまで無いので、受け取り終わってからコードを読み直して当てはめる
/// </summary>
public static class PackNeeds
{
    private const string Key = "#packs=", AddonMark = "a:", Tag = "Packs";
    private const int Max = 40;
    // 公式の役職パック (先にある方を選ぶ)
    private static readonly (string id, RoleMods.Mods mod)[] Officials = { (Packs.L, RoleMods.Mods.L), (Packs.Pko, RoleMods.Mods.Pko), (Packs.HM, RoleMods.Mods.HM) };

    // ---- 書く ----

    /// <summary>今の設定で使っているパックの行 (無ければ空)</summary>
    public static string Line()
    {
        try
        {
            var list = Now();
            return list.Count == 0 ? "" : Key + string.Join(",", list.Select(Uri.EscapeDataString)) + "\n";
        }
        catch (Exception e) { Logger.Warn($"使っているパックを書けません: {e.Message}", Tag); return ""; }
    }

    private static List<string> Now()
    {
        var list = new List<string>();
        // 出る役職が入っているパック。同じ役職が幾つかのパックにある時は、ほかの役職のために要る方を選ぶ
        var shared = new List<RoleMods.Mods>();
        foreach (var (role, chance) in Options.CustomRoleSpawnChances ?? new())
        {
            if (chance.CurrentValue == 0 || !RoleSet.Has(role)) continue;
            if (Packs.OwnerOf(role) is { } extra) { if (!extra.Test) Add(extra.Id); continue; }
            if (Core.RoleCatalog.Get(role).Has(RoleFlags.Vanilla)) continue;
            var from = RoleMods.Of(role) & RoleSet.On;
            var only = Officials.Where(o => (o.mod & from) != 0).ToArray();
            if (only.Length == 1) Add(only[0].id);
            else if (only.Length > 1) shared.Add(from);
        }
        foreach (var from in shared)
            if (!Officials.Any(o => (o.mod & from) != 0 && list.Contains(o.id))) Add(Officials.First(o => (o.mod & from) != 0).id);
        // 役職でも UI でもないパックと、自分で ON にした小さなアドオン
        if (RoleAnimView.On && RoleAnimView.Installed) Add(Packs.Anim);
        foreach (var p in Packs.Extras) if (p.Kind == Packs.Kind.Other && !p.Test && Packs.IsLoaded(p.Id)) Add(p.Id);
        foreach (var a in Addons.Active) if (!a.Default) Add(AddonMark + a.Id);
        return list;

        void Add(string id) { if (!list.Contains(id) && list.Count < Max) list.Add(id); }
    }

    // ---- 読む ----

    /// <summary>プリセットの文に書いてあるパックの行 (そのまま写す時に使う)。無ければ空</summary>
    public static string LineOf(string text)
    {
        var list = Of(text);
        return list.Count == 0 ? "" : Key + string.Join(",", list.Select(Uri.EscapeDataString)) + "\n";
    }

    private static List<string> Of(string text)
    {
        var list = new List<string>();
        int at = text == null ? -1 : text.IndexOf("\n" + Key, StringComparison.Ordinal);
        if (at < 0) return list;
        at += 1 + Key.Length;
        int end = text.IndexOf('\n', at);
        foreach (var raw in (end < 0 ? text[at..] : text[at..end]).Trim().Split(','))
        {
            string id;
            try { id = Uri.UnescapeDataString(raw); } catch (Exception) { continue; }
            // パックの ID はファイルの名前になるので、決まった字だけ
            bool ok = id.StartsWith(AddonMark, StringComparison.Ordinal) ? id.Length is > 2 and < 80 : id.Length is > 0 and <= 24 && id.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'));
            if (ok && !list.Contains(id) && list.Count < Max && (id.StartsWith(AddonMark, StringComparison.Ordinal) || Packs.KindOf(id) != Packs.Kind.UI)) list.Add(id);
        }
        return list;
    }

    private static Addons.Addon AddonOf(string id) => id.StartsWith(AddonMark, StringComparison.Ordinal) ? Addons.All.FirstOrDefault(a => a.Id == id[AddonMark.Length..]) : null;
    private static bool IsAddon(string id) => id.StartsWith(AddonMark, StringComparison.Ordinal);
    private static bool Ready(string id) => IsAddon(id) ? AddonOf(id)?.On == true : Packs.IsLoaded(id);
    // 受け取れる物か (緊急停止・一覧から消えた物・期間の外の物は受け取れない)
    private static bool CanGet(string id) => IsAddon(id) ? AddonOf(id) is { InPeriod: true } : !PackShop.IsStopped(id) && (PackShop.IsOfficial(id) || PackShop.Find(id) != null);
    private static string NameOf(string id) => IsAddon(id) ? AddonOf(id)?.Name ?? id[AddonMark.Length..] : PackShop.NameOf(id);
    private static string Names(IEnumerable<string> ids) => string.Join(Tr("Packs.NeedJoin"), ids.Select(NameOf));
    private static string Tr(string key) => Translator.GetString(key);

    /// <summary>まだ入れていないパックがあれば、その知らせの文 (前に空白が付く)。無ければ空</summary>
    public static string MissingNote(string text)
    {
        var missing = Of(text).Where(id => !Ready(id)).ToList();
        return missing.Count == 0 ? "" : " " + string.Format(Tr("Packs.NeedMissing"), Names(missing));
    }

    // ---- 受け取ってから当てはめる ----

    private static Func<string> apply;
    private static Action<string> say;
    private static readonly Queue<string> queue = new();
    private static readonly List<string> wanted = new(), failed = new();
    private static string getting;

    /// <summary>答えを待っているか (チャットの /share add・skip)</summary>
    public static bool Waiting => apply != null && queue.Count == 0 && getting == null;

    /// <summary>足りないパックが無ければすぐ当てはめる。あれば、受け取るかを聞く (popup = 画面の小窓で聞く・そうでなければチャットで答えてもらう)。今出す文を返す</summary>
    public static string Run(string text, Func<string> applyNow, Action<string> sayLater, bool popup)
    {
        if (!SettingsPages.HostCanEdit()) return Tr("PresetPage.OnlyHost");
        if (getting != null || queue.Count > 0) return Tr("Packs.NeedBusy");
        var missing = Of(text).Where(id => !Ready(id)).ToList();
        var can = missing.Where(CanGet).ToList();
        if (can.Count == 0) return applyNow() + (missing.Count > 0 ? " " + string.Format(Tr("Packs.NeedMissing"), Names(missing)) : "");
        Cancel();
        (apply, say) = (applyNow, sayLater);
        wanted.AddRange(can);
        failed.AddRange(missing.Except(can));
        long size = can.Where(id => !IsAddon(id)).Sum(id => (long)PackShop.SizeOf(id));
        var body = string.Join("\n", can.Select(id => "・" + NameOf(id))) + (size >= 100_000 ? "\n" + string.Format(Tr("Packs.NeedSize"), $"{size / 1048576f:0.#}") : "");
        if (popup && AskBox.Open(Tr("Packs.NeedTitle"), string.Format(Tr("Packs.NeedBody"), body), Cancel,
            (Tr("Packs.NeedGet"), new UnityEngine.Color(0.13f, 0.42f, 0.24f), () => say(Accept())), (Tr("Packs.NeedSkip"), new UnityEngine.Color(0.2f, 0.27f, 0.4f), () => say(Skip())), (Tr("Packs.NeedCancel"), new UnityEngine.Color(0.24f, 0.25f, 0.29f), Cancel)))
            return Tr("Packs.NeedAsk");
        return string.Format(Tr("Packs.NeedChat"), Names(can));
    }

    public static void Cancel()
    {
        apply = null;
        say = null;
        queue.Clear();
        wanted.Clear();
        failed.Clear();
        getting = null;
    }

    /// <summary>受け取り始める。今出す文を返す</summary>
    public static string Accept()
    {
        if (!Waiting) return Tr("Packs.NeedNothing");
        foreach (var id in wanted) queue.Enqueue(id);
        return string.Format(Tr("Packs.Getting"), Names(wanted));
    }

    /// <summary>受け取らずに当てはめる</summary>
    public static string Skip()
    {
        if (!Waiting) return Tr("Packs.NeedNothing");
        var (run, left) = (apply, wanted.Concat(failed).ToList());
        Cancel();
        return run() + " " + string.Format(Tr("Packs.NeedMissing"), Names(left));
    }

    /// <summary>毎フレーム (PackShop.Poll から)</summary>
    public static void Tick()
    {
        if (apply == null || PackShop.Busy || getting == null && queue.Count == 0) return;
        if (getting != null)
        {
            if (!Ready(getting)) failed.Add(getting);
            getting = null;
        }
        // 受け取っている間に試合が始まった・部屋を出た
        if (!SettingsPages.HostCanEdit()) { Cancel(); return; }
        if (queue.Count > 0)
        {
            getting = queue.Dequeue();
            if (IsAddon(getting)) { if (AddonOf(getting) is { } addon) Addons.Set(addon, true); }
            else PackShop.Install(getting);
            return;
        }
        var (run, tell, lost) = (apply, say, failed.ToList());
        Cancel();
        string text;
        try { text = run(); }
        catch (Exception e) { Logger.Exception(e, Tag); text = Tr("SettingCode.NotACode"); }
        tell(text + (lost.Count > 0 ? " " + string.Format(Tr("Packs.NeedMissing"), Names(lost)) : ""));
    }
}
