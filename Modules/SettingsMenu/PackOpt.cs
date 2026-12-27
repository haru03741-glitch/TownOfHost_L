using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TownOfHostL.Modules;

namespace TownOfHostL.SettingsUI;

/// <summary>「全般」と「ゲーム設定」の頁に並べる、パックの ON/OFF と、画面・文の見た目を選ぶ行。値は設定の一覧ではなく、この端末の設定が持つ</summary>
internal sealed class PackOpt : MenuOpt
{
    private readonly string key, label, info;
    private readonly string[] names; // null = ON/OFF
    private readonly Func<int> get;
    private readonly Action<int> set;

    private PackOpt(string key, string label, string info, string[] names, Func<int> get, Action<int> set) : base(null)
    {
        this.key = key;
        this.label = label;
        this.info = info;
        this.names = names;
        this.get = get;
        this.set = set;
    }

    public override string Key => "pack." + key;
    public override string Label => label;
    public override string PlainLabel => label;
    public override int Index => get();
    public override int DefaultIndex => 0;
    public override int Count => names?.Length ?? 2;
    public override bool IsToggle => names == null;
    public override bool IsText => false;
    public override bool Fixed => false;
    public override bool WrapsAround => true;
    public override Color NameColor => Color.white;
    public override bool Shown => true;
    public override int Depth => 0;
    public override bool HasDefault => false;
    public override bool HasDetail => true;
    public override string Description => info;
    protected override string DetailTitle => label;
    protected override string ParentLine() => null;
    protected override int ChildCount => 0;
    public override string Display() => DisplayAt(Index);
    public override string DisplayAt(int index) => names == null ? Tr(index != 0 ? BooleanOptionItem.TEXT_true : BooleanOptionItem.TEXT_false) : index >= 0 && index < names.Length ? names[index] : null;
    public override double? ValueAt(int index) => null;
    protected override void Write(int index) => set(index);

    private static string Tr(string k) => Translator.GetString(k);

    /// <summary>入れてあるパックの節。何も入れていなければ null</summary>
    public static SectionPage.Group Group()
    {
        var g = new SectionPage.Group { Title = Tr("Packs.Section"), Color = AddonsPage.TabColor };
        foreach (var id in RoleSet.Switches.Where(Packs.IsLoaded)) g.Opts.Add(Of(RoleSet.OptionOf(id)));
        foreach (var id in Packs.LoadedOf(Packs.Kind.UI).Concat(Packs.Extras.Where(p => p.Kind == Packs.Kind.UI && Packs.IsLoaded(p.Id)).Select(p => p.Id)))
            g.Opts.Add(new PackOpt("use" + id, string.Format(Tr("Packs.Use"), PackShop.NameOf(id)), Tr("Packs.UseUIInfo"), null, () => Packs.UiOn(id) ? 1 : 0, v => Packs.SetUi(id, v != 0)));
        Look(g, "Screen", MenuStyle.Choices.Select(s => (s.Pack, s.Short)), () => Main.SettingsStyle.Value, MenuStyle.Pick);
        Look(g, "Message", MessageStyle.Choices.Select(s => (s.Pack, s.Short)), () => Main.MessageStyle.Value, v => Main.MessageStyle.Value = v);
        Look(g, "Meeting", Packs.UiOn(Packs.UIHM) ? new[] { (Packs.UIHM, "hamo") } : Array.Empty<(string, string)>(), () => Main.MeetingStyle.Value, v => Main.MeetingStyle.Value = v);
        if (RoleAnimView.Installed) g.Opts.Add(new PackOpt("anim", Tr("Packs.UseAnim"), Tr("Packs.UseAnimInfo"), null, () => RoleAnimView.On ? 1 : 0, v => RoleAnimView.On = v != 0));
        return g.Opts.Count == 0 ? null : g;
    }

    // どの見た目を使うか (L と、ON にしてある UI パックから選ぶ)
    private static void Look(SectionPage.Group g, string key, IEnumerable<(string id, string name)> styles, Func<string> get, Action<string> set)
    {
        var all = styles.Prepend(("", "L")).ToArray();
        if (all.Length < 2) return;
        g.Opts.Add(new PackOpt("look" + key, Tr("Packs.Look" + key), Tr("Packs.Look" + key + "Info"), all.Select(s => s.Item2).ToArray(),
            () => Math.Max(0, Array.FindIndex(all, s => s.Item1 == get())), v => set(all[v].Item1)));
    }
}
