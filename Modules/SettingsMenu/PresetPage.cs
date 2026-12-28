// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/PresetPage.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

internal static class PresetPage
{
    public static readonly Color TabColor = new(0.45f, 0.85f, 0.6f);

    private static float H => PageLook.H;
    private const float W = 6.3f;
    private const float NameW = 1.9f, DescW = 4.05f, NameH = 0.42f, Gap = 0.12f, SlotH = 1.46f, BarH = 0.4f;
    private const int Cols = 3;
    private const int MaxNote = 60;

    private static readonly Color SubText = new(0.78f, 0.8f, 0.86f, 1f);
    private static readonly Color Gold = new(1f, 0.82f, 0.2f, 1f);
    private static readonly Color Dim = new(0.42f, 0.42f, 0.45f, 1f);
    private static readonly Color Blue = new(0.4f, 0.75f, 1f), Green = new(0.45f, 0.9f, 0.55f), Red = new(1f, 0.45f, 0.45f), Orange = new(1f, 0.63f, 0.35f);
    private static readonly string[] SlotArt = { "Presets", "Game", "ImpostorRoles", "CrewmateRoles", "NeutralRoles", "MadmateRoles", "UnitRoles", "Addons", "ModMainSettings" };

    private static GameObject _root;
    private static UiScreen _screen;
    private static IntPtr _menu;
    private static string _nameText = "";
    private static string _descText = "";
    private static string _armedFile, _wasArmed;
    private static string _numText = "";
    private static string _status = "";
    private static List<string> _names = new();
    private static string _current;
    private static int _armed = -1;
    private static HashSet<string> _picks;
    private static bool _pickAuto;
    private static HashSet<string> _lastPicks = new();

    public static bool Built => _root && _screen != null && _screen.Alive;

    public static void Forget()
    {
        _screen?.Clear();
        _screen = null;
        if (_root) Object.Destroy(_root);
        _root = null;
        _menu = IntPtr.Zero;
        _armed = -1;
        _armedFile = null;
        if (GameSettingMenuPatch.Restyling) return;
        _picks = null;
        _status = "";
        _nameText = "";
        _descText = "";
        _numText = "";
    }

    public static void Build(GameOptionsMenu m)
    {
        if (Built && m && _menu == m.Pointer) { Refresh(); return; }
        Forget();
        if (!m || !UiAssets.Box) return;
        for (int i = 0; i < m.transform.childCount; i++)
        {
            var c = m.transform.GetChild(i);
            if (c.name != "CloseButton") c.gameObject.SetActive(false);
        }
        _root = Widget.Node("Tohl_presetpage", m.transform, m.gameObject.layer);
        PageLook.Place(_root);
        _root.AddComponent<UnityEngine.Rendering.SortingGroup>().sortingOrder = 5;
        SettingsCover.Add(_root);
        _menu = m.Pointer;
        _screen = new UiScreen(_root.transform) { MaxWidth = W, BaseOrder = 1 };
        if (!Remote)
        {
            TownOfHostL.Modules.PresetBackup.Daily();
            TownOfHostL.Modules.AutoPreset.FetchStats();
        }
        Refresh();
    }

    public static void RefreshFromOutside()
    {
        if (Built && _root.activeInHierarchy) Refresh();
    }

    public static void Show()
    {
        if (Built) Refresh();
    }

    private static void Refresh()
    {
        if (!Built) return;
        if (Remote) { _screen.Set(RemotePage()); return; }
        _names = PresetStore.Names();
        _current = null;
        foreach (var n in _names)
            if (PresetStore.Matches(n)) { _current = n; break; }
        _screen.Set(Page());
    }

    private static bool Remote => TownOfHostL.Modules.Net.RemoteSettings.Allowed;

    private static Widget RemotePage()
    {
        _names = TownOfHostL.Modules.Net.RemoteSettings.HostPresets.ToList();
        bool vote = TownOfHostL.Modules.Net.RemoteSettings.MayVote && _names.Count > 1;
        float slotW = (ListW - Gap * (Cols - 1)) / Cols, h = H - StatusH - Pad - (vote ? BarH + Pad : 0f);
        var grid = new Stack(false) { Gap = Gap, Width = ListW, Align = Align.Start };
        Stack row = null;
        for (int i = 0; i < _names.Count; i++)
        {
            if (i % Cols == 0) { row = new Stack(true) { Gap = Gap, Align = Align.Start }; grid.Add(row); }
            row.Add(RemoteSlot(_names[i], i, slotW));
        }
        var page = new Stack(false,
            new Label(_status.Length > 0 ? _status : Tr(_names.Count == 0 ? "RemoteSettings.NoPresets" : "RemoteSettings.PresetInfo"), 1.5f) { Color = _status.Length > 0 ? Gold : SubText, Width = Inner, MaxLines = 2, MinFontSize = 1f },
            new ScrollView(new Vector2(W, h), Indent(grid)) { Tag = "remotepresets" }) { Gap = Pad, Width = W, Align = Align.Start };
        if (!vote) return page;
        if (_picks == null) page.Add(BarButton(Tr("PresetPage.Vote"), Inner, Green, PickForVote));
        else
        {
            float bw = (Inner - 0.1f) / 2f;
            bool enough = _picks.Count is >= 2 and <= TownOfHostL.Modules.LobbyPoll.MaxChoices;
            page.Add(new Stack(true,
                BarButton(string.Format(Tr("PresetPage.VoteStart"), _picks.Count), bw, enough ? Green : Dim, () =>
                {
                    if (!enough) return;
                    _lastPicks = _picks;
                    TownOfHostL.Modules.Net.RemoteSettings.SendPresetVote(_names.Where(_picks.Contains).ToList());
                    _picks = null;
                    Say(Tr("RemoteSettings.VoteAsked"));
                }),
                BarButton(Tr("Packs.NeedCancel"), bw, Dim, () => { _picks = null; _status = ""; })) { Gap = 0.1f });
        }
        return page;
    }

    private static Widget RemoteSlot(string name, int n, float w)
    {
        var slot = new Layers(w, SlotH);
        slot.Add(new Box(null) { Size = new Vector2(w, SlotH), Color = Color.white, Fill = PageLook.Panel }, 0f, 0f);
        var sp = GameSettingMenuPatch.CrewArt(SlotArt[n % SlotArt.Length]);
        if (sp) slot.Add(new Picture(sp, 0.75f, 0.68f) { Fit = true, Color = new Color(1f, 1f, 1f, 0.9f) }, 0.06f, 0.06f, true);
        var text = new Stack(false, new Label($"{n + 1}. {name}", 1.8f) { Bold = true, Width = w - 0.8f, MinFontSize = 1.1f, Align = Align.Start }) { Gap = 0f, Width = w - 0.2f };
        if (TownOfHostL.Modules.Net.RemoteSettings.DescOf(name) is { Length: > 0 } desc) text.Add(new Label(desc, 0.95f) { Color = SubText, Width = w - 0.92f, MinFontSize = 0.6f, MaxLines = 3, Align = Align.Start });
        slot.Add(text, 0.1f, 0.1f);
        if (_picks != null)
        {
            bool on = _picks.Contains(name);
            slot.Add(SmallAct(Tr(on ? "PresetPage.VoteIn" : "PresetPage.VoteOut"), w - 0.2f, on ? Green : Dim, () => { if (!_picks.Remove(name)) _picks.Add(name); }), 0.1f, 0.1f, false, true);
        }
        else if (TownOfHostL.Modules.Net.RemoteSettings.MayPreset) slot.Add(SmallAct(Tr("RemoteSettings.PresetUse"), w - 0.2f, Green, () =>
        {
            TownOfHostL.Modules.Net.RemoteSettings.SendPreset(name);
            Say(string.Format(Tr("RemoteSettings.PresetAsked"), name));
        }), 0.1f, 0.1f, false, true);
        return slot;
    }

    private enum View { Saved, Share, Auto, Vote, Backup }
    private static View _view;
    private const float TabH = 0.44f, StatusH = 0.3f, Pad = 0.12f, Inner = W - 0.2f, ListW = Inner - 0.1f;

    private static Widget Page()
    {
        float tw = (Inner - 0.1f * 4) / 5f;
        var tabs = new Stack(true) { Gap = 0.1f };
        foreach (var v in new[] { View.Saved, View.Share, View.Auto, View.Vote, View.Backup }) tabs.Add(TabButton(v, tw));
        var page = new Stack(false, tabs) { Gap = Pad, Width = W, Align = Align.Start };
        float h = H - TabH - Pad;
        string status = _status.Length > 0 ? _status : _view == View.Saved && _names.Count == 0 ? Tr("PresetPage.NoSaved") : "";
        if (status.Length > 0)
        {
            page.Add(new Label(status, 1.5f) { Color = Gold, Width = Inner, MaxLines = 2, MinFontSize = 1f });
            h -= StatusH + Pad;
        }
        page.Add(new Layers(W, h).Add(_view switch { View.Share => ShareView(h), View.Auto => new ScrollView(new Vector2(W, h), AutoView()) { Tag = "auto" }, View.Vote => VoteView(h), View.Backup => BackupView(h), _ => SavedView(h) }, 0f, 0f));
        return page;
    }

    private static Button TabButton(View v, float w)
    {
        bool on = v == _view;
        return new Button(new Label(Tr($"PresetPage.Tab.{v}"), 1.5f) { Bold = true, NoWrap = true, Width = w - 0.14f, MinFontSize = 0.9f, TextAlign = TextAlignmentOptions.Center, Color = on ? TabColor : Color.white },
            () => Act(() => { _view = v; _status = ""; }))
        {
            Size = new Vector2(w, TabH),
            Padding = new Vector2(0.06f, 0.02f),
            Color = on ? TabColor : Dim,
            Fill = on ? Color.Lerp(Color.black, TabColor, 0.25f) : PageLook.Fill(Dim),
        };
    }

    private static Widget SavedView(float h)
    {
        var field = new TextField(new Vector2(NameW, NameH), _nameText, Tr("PresetPage.NameHint")) { MaxLength = 30, OnChange = s => _nameText = s ?? "", OnSubmit = () => Click(0), OnCancel = TextField.Blur };
        var desc = new TextField(new Vector2(DescW, NameH), _descText, Tr("PresetPage.DescHint")) { MaxLength = TownOfHostL.Modules.PresetDescription.MaxLength, OnChange = s => _descText = s ?? "", OnSubmit = () => Click(0), OnCancel = TextField.Blur };
        var col = new Stack(false, new Stack(true, field, desc) { Gap = 0.15f }) { Gap = Pad, Width = W, Align = Align.Start };
        h -= NameH + Pad;

        bool restore = TownOfHostL.Modules.SettingRewind.CanRestore, undo = TownOfHostL.Modules.SettingRewind.CanUndo;
        h -= BarH + Pad;

        float slotW = (ListW - Gap * (Cols - 1)) / Cols;
        var grid = new Stack(false) { Gap = Gap, Width = ListW, Align = Align.Start };
        Stack row = null;
        for (int i = 0; i <= _names.Count; i++)
        {
            if (i % Cols == 0) { row = new Stack(true) { Gap = Gap, Align = Align.Start }; grid.Add(row); }
            row.Add(i < _names.Count ? Slot(i, slotW) : SaveSlot(slotW));
        }
        col.Add(new ScrollView(new Vector2(W, h), Indent(grid)) { Tag = "presets" });

        var bar = new List<(string text, Color c, Action act)>();
        if (TownOfHostL.Modules.LobbyPoll.Active) bar.Add((Tr("PresetPage.VoteEnd"), Gold, TownOfHostL.Modules.LobbyPoll.Finish));
        else if (_picks != null)
        {
            bool enough = _picks.Count is >= 2 and <= TownOfHostL.Modules.LobbyPoll.MaxChoices;
            bar.Add((string.Format(Tr(_pickAuto ? "PresetAutoVote.PickDone" : "PresetPage.VoteStart"), _picks.Count), enough ? Green : Dim, _pickAuto ? KeepAutoPicks : StartVote));
            if (_pickAuto) bar.Add((Tr("PresetAutoVote.PickAll"), Blue, () => { TownOfHostL.Modules.PresetAutoVote.SetPicks(Array.Empty<string>()); BackToAuto(); }));
            bar.Add((Tr("Packs.NeedCancel"), Dim, () => { _picks = null; _status = ""; }));
        }
        else if (_names.Count > 1) bar.Add((Tr("PresetPage.Vote"), Green, PickForVote));
        if (_picks == null && restore) bar.Add((Tr("SettingRewind.Button"), Gold, () => Say(TownOfHostL.Modules.SettingRewind.Restore())));
        if (_picks == null && undo) bar.Add((Tr("SettingRewind.UndoButton"), Blue, () => Say(TownOfHostL.Modules.SettingRewind.Undo())));
        var line = new Stack(true) { Gap = 0.1f };
        foreach (var (text, c, act) in bar) line.Add(BarButton(text, (Inner - 0.1f * (bar.Count - 1)) / bar.Count, c, act));
        col.Add(line);
        return col;
    }

    private static void PickForAuto()
    {
        _view = View.Saved;
        _pickAuto = true;
        _picks = TownOfHostL.Modules.PresetAutoVote.Picks.ToHashSet();
        Say(string.Format(Tr("PresetPage.VotePick"), TownOfHostL.Modules.LobbyPoll.MaxChoices));
    }

    private static void KeepAutoPicks()
    {
        if (_picks.Count is < 2 or > TownOfHostL.Modules.LobbyPoll.MaxChoices) { Say(string.Format(Tr("PresetPage.VotePick"), TownOfHostL.Modules.LobbyPoll.MaxChoices)); return; }
        TownOfHostL.Modules.PresetAutoVote.SetPicks(_names.Where(_picks.Contains));
        BackToAuto();
    }

    private static void BackToAuto()
    {
        _picks = null;
        _status = "";
        _view = View.Vote;
    }

    private static Widget VoteView(float h)
    {
        bool running = TownOfHostL.Modules.LobbyPoll.Active;
        const float timeW = 1.9f, endW = 1.5f;
        var top = new Stack(true,
            Stepper("PresetAutoVote.Time", TownOfHostL.Modules.PresetAutoVote.VoteTime, timeW, 5),
            new Label(running ? string.Format(Tr("VotePage.Running"), TownOfHostL.Modules.LobbyPoll.Question) : Tr("VotePage.Info"), 1.25f)
                { Color = running ? Gold : SubText, Width = Inner - timeW - 0.15f - (running ? endW + 0.15f : 0f), MaxLines = 3, MinFontSize = 0.85f }) { Gap = 0.15f };
        if (running) top.Add(BarButton(Tr("PresetPage.VoteEnd"), endW, Gold, TownOfHostL.Modules.LobbyPoll.Finish));

        var maps = TownOfHostL.Modules.MapPoll.Include;
        float mw = (ListW - 0.08f * (maps.Count - 1)) / maps.Count;
        var chips = new Stack(true) { Gap = 0.08f };
        for (int i = 0; i < maps.Count; i++)
        {
            var opt = maps[i];
            chips.Add(SmallAct(TownOfHostL.Modules.MapPoll.NameAt(i), mw, TownOfHostL.Modules.MapPoll.Included(i) ? Green : Dim, () => Change(opt, 1)));
        }

        int n = TownOfHostL.Modules.PresetAutoVote.Picks.Count;
        const float pickW = 2.1f;
        var presets = new Stack(true,
            BarButton(n >= 2 ? string.Format(Tr("PresetAutoVote.PickSome"), n) : Tr("PresetAutoVote.PickEvery"), pickW, Blue, PickForAuto),
            new Label(_names.Count < 2 ? Tr("LobbyPoll.NoPresets") : string.Join("、", n >= 2 ? TownOfHostL.Modules.PresetAutoVote.Picks : _names), 1.15f)
                { Color = SubText, Width = ListW - pickW - 0.15f, MaxLines = 2, MinFontSize = 0.8f }) { Gap = 0.15f };

        var list = new Stack(false,
            VoteBlock("VotePage.Map", "VotePage.MapInfo", Gold, chips, () => StartNow(TownOfHostL.Modules.MapPoll.Start),
                TownOfHostL.Modules.MapPoll.Enable, TownOfHostL.Modules.MapPoll.Wait, TownOfHostL.Modules.MapPoll.MinPlayers, TownOfHostL.Modules.MapPoll.EveryLobby),
            new Spacer(0.01f, 0.06f),
            VoteBlock("VotePage.Preset", "VotePage.PresetInfo", TabColor, presets, () => StartNow(TownOfHostL.Modules.PresetAutoVote.StartVote),
                TownOfHostL.Modules.PresetAutoVote.Enable, TownOfHostL.Modules.PresetAutoVote.Wait, TownOfHostL.Modules.PresetAutoVote.MinPlayers, TownOfHostL.Modules.PresetAutoVote.EveryLobby)) { Gap = 0.1f, Width = ListW, Align = Align.Start };
        const float topH = 0.62f;
        return new Stack(false, top, new ScrollView(new Vector2(W, h - topH - Pad), Indent(list)) { Tag = "votes" }) { Gap = Pad, Width = W, Align = Align.Start };
    }

    private static Widget VoteBlock(string title, string info, Color c, Widget choices, Action start, OptionItem auto, OptionItem wait, OptionItem min, OptionItem every)
    {
        bool on = auto.GetBool();
        const float btn = 1.55f;
        float w = (ListW - 0.2f) / 3f;
        var block = new Stack(false,
            new Stack(true,
                new Label(Tr(title), 1.7f) { Bold = true, NoWrap = true, Color = c, Width = ListW - btn * 2 - 0.2f, MinFontSize = 1f },
                BarButton(Tr(on ? "PresetAutoVote.On" : "PresetAutoVote.Off"), btn, on ? Green : Dim, () => Change(auto, 1)),
                BarButton(Tr("VotePage.StartNow"), btn, TownOfHostL.Modules.LobbyPoll.Active ? Dim : Blue, start)) { Gap = 0.1f },
            new Label(Tr(info), 1.15f) { Color = SubText, Width = ListW, MaxLines = 2, MinFontSize = 0.8f },
            choices) { Gap = 0.08f, Width = ListW, Align = Align.Start };
        if (on) block.Add(new Stack(true, Stepper("PresetAutoVote.Wait", wait, w), Stepper("PresetAutoVote.Min", min, w),
            BarButton(Tr(every.GetBool() ? "PresetAutoVote.EveryOn" : "PresetAutoVote.EveryOff"), w, every.GetBool() ? Green : Dim, () => Change(every, 1))) { Gap = 0.1f });
        return block;
    }

    private static void StartNow(Action start)
    {
        if (!SettingsPages.HostCanEdit()) { Say(Tr("PresetPage.OnlyHost")); return; }
        if (TownOfHostL.Modules.LobbyPoll.Active) { Say(Tr("LobbyPoll.AlreadyRunning")); return; }
        if (!GameStates.IsLobby) { Say(Tr("LobbyPoll.LobbyOnly")); return; }
        start();
        Say(Tr(TownOfHostL.Modules.LobbyPoll.Active ? "PresetPage.VoteOn" : "VotePage.NeedTwo"));
    }

    private static Widget Stepper(string name, OptionItem opt, float w, int step = 1) => new Stack(false,
        new Label(Tr(name), 1.15f) { Color = SubText, NoWrap = true, Width = w, MinFontSize = 0.8f, TextAlign = TextAlignmentOptions.Center },
        new Stack(true,
            SmallAct("－", 0.42f, Dim, () => Change(opt, -step)),
            new Label(opt.GetString(), 1.5f) { Bold = true, NoWrap = true, Width = w - 1.04f, MinFontSize = 1f, TextAlign = TextAlignmentOptions.Center },
            SmallAct("＋", 0.42f, Dim, () => Change(opt, step))) { Gap = 0.1f }) { Gap = 0.02f, Width = w };

    private static void Change(OptionItem opt, int delta)
    {
        if (!SettingsPages.HostCanEdit()) { Say(Tr("PresetPage.OnlyHost")); return; }
        _status = "";
        OptEditor.Step(MenuOpt.Of(opt), delta);
    }

    private static void PickForVote()
    {
        _pickAuto = false;
        _picks = _names.Where(n => _lastPicks.Contains(n) && (Remote || TownOfHostL.Modules.PackNeeds.MissingOf(n).Length == 0)).ToHashSet();
        Say(string.Format(Tr("PresetPage.VotePick"), TownOfHostL.Modules.LobbyPoll.MaxChoices));
    }

    private static void StartVote()
    {
        if (_picks.Count is < 2 or > TownOfHostL.Modules.LobbyPoll.MaxChoices) { Say(string.Format(Tr("PresetPage.VotePick"), TownOfHostL.Modules.LobbyPoll.MaxChoices)); return; }
        TownOfHostL.Modules.LobbyPoll.StartPresetVote(null, _names.Where(_picks.Contains).ToList());
        _lastPicks = _picks;
        _picks = null;
        Say(Tr(TownOfHostL.Modules.LobbyPoll.Active ? "PresetPage.VoteOn" : "LobbyPoll.LobbyOnly"));
    }

    public static void OnVoteClosed()
    {
        if (!Built) return;
        _status = Tr("LobbyPoll.Closed");
        RefreshFromOutside();
    }

    private static Widget Indent(Widget list) => new Stack(true, new Spacer(0.1f, 0.01f), list) { Gap = 0f, Align = Align.Start };

    private static Widget ShareView(float h)
    {
        float sh = (h - Pad * 2) / 3f;
        float w3 = (Inner - 0.24f - 0.1f * 2) / 3f;
        var number = new TextField(new Vector2(w3, BarH), _numText, Tr("SettingShare.Hint")) { MaxLength = 16, OnChange = s => _numText = s ?? "", OnSubmit = LoadNumber, OnCancel = TextField.Blur };
        return new Stack(false,
            Section(sh, Gold, "PresetPage.ByNumber",
                BarButton(Tr("SettingShare.Make"), w3, Gold, MakeNumber),
                number,
                BarButton(Tr("SettingShare.Load"), w3, Green, LoadNumber)),
            Section(sh, Blue, "PresetPage.ByCode",
                BarButton(Tr("PresetPage.CopyCode"), w3, Blue, () => Say(PresetStore.CopyCode(SayLater))),
                BarButton(Tr("PresetPage.PasteCode"), w3, Green, () => Say(PresetStore.PasteCode(SayLater))),
                BarButton(Tr("PresetPage.SaveCode"), w3, Dim, () => Say(PresetStore.SaveCode(_nameText.Trim(), SayLater)))),
            Section(sh, Dim, "PresetPage.ByFile",
                BarButton(Tr("PresetPage.OpenFolder"), w3, Dim, () => Say(PresetStore.OpenShare())),
                BarButton(Tr("PresetPage.Import"), w3, Green, () => Say(PresetStore.Import())),
                BarButton(Tr("PresetPage.ImportMods"), w3, Green, () => Say(ForeignImport.ImportAll())))) { Gap = Pad, Width = W, Align = Align.Start };
    }

    private static Widget Section(float h, Color c, string key, params Widget[] buttons)
    {
        var box = new Layers(Inner, h);
        box.Add(new Box(null) { Size = new Vector2(Inner, h), Color = Color.Lerp(c, Color.black, 0.45f), Fill = PageLook.Panel }, 0f, 0f);
        var row = new Stack(true) { Gap = 0.1f };
        foreach (var b in buttons) row.Add(b);
        box.Add(new Stack(false,
            new Label(Tr(key), 1.6f) { Bold = true, NoWrap = true, Width = Inner - 0.24f, MinFontSize = 1f },
            new Label(Tr(key + "Info"), 1.15f) { Color = SubText, Width = Inner - 0.24f, MinFontSize = 0.8f, MaxLines = 2 }) { Gap = 0.02f, Width = Inner - 0.24f, Align = Align.Start }, 0.12f, 0.05f);
        box.Add(row, 0.12f, 0.07f, false, true);
        return box;
    }

    private static void MakeNumber()
    {
        Say(Tr("SettingShare.Making"));
        TownOfHostL.Modules.SettingShare.Make((s, num) =>
        {
            Say(s);
            if (num != null) _numText = num;
            Refresh();
        });
    }

    private static void LoadNumber()
    {
        Say(Tr("SettingShare.Loading"));
        TownOfHostL.Modules.SettingShare.Load(_numText, SayLater, true);
        Refresh();
    }

    private static Widget AutoView()
    {
        var now = TownOfHostL.Modules.AutoPreset.CurrentStyle;
        float cw = (Inner - 0.1f * 2) / 3f;
        var cards = new Stack(true) { Gap = 0.1f };
        foreach (var style in new[] { TownOfHostL.Modules.AutoPreset.Style.Balance, TownOfHostL.Modules.AutoPreset.Style.Easy, TownOfHostL.Modules.AutoPreset.Style.Party })
        {
            var v = style;
            bool on = v == now;
            cards.Add(new Button(new Stack(false,
                new Label(TownOfHostL.Modules.AutoPreset.StyleName(v), 1.6f) { Bold = true, NoWrap = true, Width = cw - 0.2f, TextAlign = TextAlignmentOptions.Center, Color = on ? TabColor : Color.white },
                new Label(Tr($"EasyPage.Style.{v}"), 1.1f) { Width = cw - 0.2f, MaxLines = 3, MinFontSize = 0.75f, Color = SubText, TextAlign = TextAlignmentOptions.Center }) { Gap = 0.03f, Width = cw - 0.2f },
                () => Act(() => { TownOfHostL.Modules.AutoPreset.CurrentStyle = v; _status = ""; }))
            {
                Size = new Vector2(cw, 0.86f),
                Color = on ? TabColor : Dim,
                Fill = on ? Color.Lerp(Color.black, TabColor, 0.25f) : PageLook.Fill(Dim),
            });
        }
        bool reroll = TownOfHostL.Modules.AutoPreset.RerollEachGame;
        var col = new Stack(false, cards,
            Line(Tr("AutoPreset.Make"), Gold, "AutoPreset.MakeInfo", () => SayLong(TownOfHostL.Modules.AutoPreset.Generate())),
            Line(Tr("AutoPreset.Rebalance"), Green, "AutoPreset.RebalanceInfo", () => SayLong(TownOfHostL.Modules.AutoPreset.Rebalance())),
            Line(Tr(reroll ? "AutoPreset.RerollOn" : "AutoPreset.RerollOff"), reroll ? Green : Dim, "AutoPreset.RerollOnInfo", () =>
            {
                TownOfHostL.Modules.AutoPreset.RerollEachGame = !TownOfHostL.Modules.AutoPreset.RerollEachGame;
                Say(Tr(TownOfHostL.Modules.AutoPreset.RerollEachGame ? "AutoPreset.RerollOnInfo" : "AutoPreset.RerollOffInfo"));
            })) { Gap = Pad, Width = W, Align = Align.Start };
        bool lottery = TownOfHostL.Modules.RandomPreset.Enabled;
        col.Add(Line(Tr(lottery ? "RandomPreset.On" : "RandomPreset.Off"), lottery ? Green : Dim, "RandomPreset.Info", () =>
        {
            TownOfHostL.Modules.RandomPreset.Enabled = !TownOfHostL.Modules.RandomPreset.Enabled;
            _status = "";
        }));
        float bw = (Inner - 0.1f * 3) / 4f;
        col.Add(new Stack(true,
            BarButton(Tr("PresetPage.AllRandom"), bw, Blue, () => Bulk(() => SettingsPages.SetChances(null))),
            BarButton(Tr("PresetPage.All100"), bw, Green, () => Bulk(() => SettingsPages.SetChances(100))),
            BarButton(Tr("PresetPage.All0"), bw, Dim, () => Bulk(() => SettingsPages.SetChances(0))),
            BarButton(Tr(_resetAsk ? "PresetPage.ResetReally" : "PresetPage.ResetAll"), bw, Red, () =>
            {
                if (!_wasResetAsk) { _resetAsk = true; return; }
                Bulk(() => string.Format(Tr("PresetPage.ResetDone"), SettingsPages.ResetAll()));
            })) { Gap = 0.1f });
        if (TownOfHostL.Modules.AutoPreset.CanUndo)
            col.Add(Line(Tr("AutoPreset.Undo"), Blue, "AutoPreset.UndoInfo", () => Say(TownOfHostL.Modules.AutoPreset.Undo())));
        return col;
    }

    private static bool _resetAsk, _wasResetAsk;
    private static void Bulk(Func<string> change) => Say(SettingsPages.HostCanEdit() ? change() : Tr("PresetPage.OnlyHost"));

    private static Widget Line(string text, Color c, string info, Action act) => new Stack(true,
        BarButton(text, 1.75f, c, act),
        new Label(Tr(info), 1.2f) { Color = SubText, Width = Inner - 1.75f - 0.15f, MaxLines = 2, MinFontSize = 0.85f }) { Gap = 0.15f };

    private const float BackupH = 0.5f;

    private static Widget BackupView(float h)
    {
        const float makeW = 1.75f, openW = 1.2f;
        var top = new Stack(true,
            BarButton(Tr("PresetBackup.Make"), makeW, Gold, MakeBackup),
            new Label(string.Format(Tr("PresetBackup.Info"), TownOfHostL.Modules.PresetBackup.Keep), 1.15f) { Color = SubText, Width = Inner - makeW - openW - 0.2f, MaxLines = 2, MinFontSize = 0.8f },
            BarButton(Tr("PresetPage.OpenFolder"), openW, Dim, TownOfHostL.Modules.PresetBackup.OpenFolder)) { Gap = 0.1f };
        var files = TownOfHostL.Modules.PresetBackup.List();
        var list = new Stack(false) { Gap = 0.07f, Width = ListW, Align = Align.Start };
        if (files.Count == 0) list.Add(new Label(Tr("PresetBackup.None"), 1.4f) { Color = SubText, Width = Inner });
        foreach (var f in files.OrderByDescending(TownOfHostL.Modules.PresetBackup.IsStarred)) list.Add(BackupRow(f));
        return new Stack(false, top, new ScrollView(new Vector2(W, h - BarH - Pad), Indent(list)) { Tag = "backups" }) { Gap = Pad, Width = W, Align = Align.Start };
    }

    private static Widget BackupRow(string file)
    {
        const float starW = 0.42f, setW = 1.35f, allW = 1.35f;
        bool star = TownOfHostL.Modules.PresetBackup.IsStarred(file);
        var row = new Layers(ListW, BackupH);
        row.Add(new Box(null) { Size = new Vector2(ListW, BackupH), Color = star ? Gold : Dim, Fill = star ? new Color(0.16f, 0.13f, 0.04f) : PageLook.Panel }, 0f, 0f);
        float textW = ListW - starW - setW - allW - 0.4f;
        row.Add(new Stack(true,
            new Button(new Label("★", 1.7f) { Width = starW - 0.08f, Color = star ? Gold : new Color(0.32f, 0.32f, 0.35f), TextAlign = TextAlignmentOptions.Center }, () => Act(() =>
            {
                bool on = TownOfHostL.Modules.PresetBackup.ToggleStar(file);
                Say(string.Format(Tr(on ? "PresetBackup.Starred" : "PresetBackup.Unstarred"), TownOfHostL.Modules.PresetBackup.When(file)));
            })) { Size = new Vector2(starW, 0.36f), Padding = new Vector2(0.02f, 0.01f), Color = star ? Gold : Dim },
            new Stack(false,
                new Label(TownOfHostL.Modules.PresetBackup.When(file), 1.45f) { Bold = true, NoWrap = true, Width = textW, MinFontSize = 0.9f },
                new Label(TownOfHostL.Modules.PresetBackup.About(file), 1.05f) { Color = SubText, NoWrap = true, Width = textW, MinFontSize = 0.7f }) { Gap = 0f, Width = textW, Align = Align.Start },
            SmallAct(Tr("PresetBackup.RestoreSettings"), setW, Green, () => Say(TownOfHostL.Modules.PresetBackup.RestoreSettings(file))),
            SmallAct(Tr(_armedFile == file ? "PresetBackup.Really" : "PresetBackup.RestoreAll"), allW, _armedFile == file ? Red : Blue, () => RestoreAll(file))) { Gap = 0.08f }, 0.07f, 0.07f);
        return row;
    }

    private static void MakeBackup()
    {
        try { Say(string.Format(Tr("PresetBackup.Made"), TownOfHostL.Modules.PresetBackup.When(TownOfHostL.Modules.PresetBackup.Make("manual")))); }
        catch (Exception e) { Say(string.Format(Tr("PresetBackup.CouldntMake"), e.Message)); }
    }

    private static void RestoreAll(string file)
    {
        if (_wasArmed != file) { _armedFile = file; Say(string.Format(Tr("PresetBackup.PressAgain"), TownOfHostL.Modules.PresetBackup.When(file))); return; }
        int n = TownOfHostL.Modules.PresetBackup.Restore(file);
        Say(n < 0 ? Tr("PresetBackup.CouldntRestore") : string.Format(Tr("PresetBackup.Restored"), n, TownOfHostL.Modules.PresetBackup.RestoredCurrentName));
    }

    private static Widget Slot(int n, float w)
    {
        string name = _names[n];
        bool current = name == _current;
        var slot = new Layers(w, SlotH);
        slot.Add(new Box(null) { Size = new Vector2(w, SlotH), Color = current ? Gold : Color.white, Fill = current ? new Color(0.16f, 0.13f, 0.04f) : PageLook.Panel }, 0f, 0f);
        var sp = GameSettingMenuPatch.CrewArt(SlotArt[n % SlotArt.Length]);
        if (sp) slot.Add(new Picture(sp, 0.75f, 0.68f) { Fit = true, Color = new Color(1f, 1f, 1f, 0.9f) }, 0.06f, 0.06f, true);

        float textW = w - 0.2f;
        var at = PresetStore.SavedAt(name);
        var text = new Stack(false, new Label($"{n + 1}. {name}", 1.8f) { Bold = true, Width = textW - 0.6f, MinFontSize = 1.1f, Align = Align.Start }) { Gap = 0f, Width = textW };
        bool lottery = TownOfHostL.Modules.RandomPreset.Enabled;
        string packs = TownOfHostL.Modules.PackNeeds.MissingOf(name);
        if (packs.Length > 0) text.Add(new Label(string.Format(Tr("Preset.NeedsPack"), packs), 1.0f) { Color = Orange, Width = textW - 0.72f, MinFontSize = 0.7f, MaxLines = 2, Align = Align.Start });
        else if (current) text.Add(new Label(Tr("PresetPage.Current"), 1.0f) { Color = Gold, Width = textW, Align = Align.Start });
        else if (!lottery && at is DateTime t) text.Add(new Label(string.Format(Tr("PresetPage.SavedAt"), t.ToString("M/d HH:mm")), 1.0f) { Color = SubText, Width = textW, Align = Align.Start });
        var d = PresetStore.Description(name);
        if (lottery || packs.Length > 0) { }
        else if (d.Length > 0) text.Add(new Label(d.Replace("\n", " "), 0.95f) { Color = SubText, Width = textW - 0.72f, MinFontSize = 0.6f, MaxLines = 3, Align = Align.Start });
        else if (PresetStore.ImportNote(name) is { Length: > 0 } note)
            text.Add(new Label(note.Length > MaxNote ? note[..MaxNote] + "…" : note, 0.9f) { Color = SubText, Width = textW - 0.75f, MinFontSize = 0.6f, Align = Align.Start });
        slot.Add(text, 0.1f, 0.1f);
        if (lottery && _picks == null)
        {
            bool inside = TownOfHostL.Modules.RandomPreset.Includes(name);
            slot.Add(SmallAct(Tr(inside ? "RandomPreset.In" : "RandomPreset.Out"), 0.8f, inside ? Green : Dim, () => TownOfHostL.Modules.RandomPreset.Toggle(name)), 0.1f, 0.5f, false, true);
        }

        if (_picks != null)
        {
            bool on = _picks.Contains(name);
            slot.Add(packs.Length > 0 ? SmallAct(Tr("PresetPage.VoteLocked"), w - 0.2f, Dim, () => Say(string.Format(Tr("Packs.MustGet"), packs)))
                : SmallAct(Tr(on ? "PresetPage.VoteIn" : "PresetPage.VoteOut"), w - 0.2f, on ? Green : Dim, () => { if (!_picks.Remove(name)) _picks.Add(name); }), 0.1f, 0.1f, false, true);
            return slot;
        }

        int id = 100 + n * 4;
        float bw = (w - 0.2f - 0.06f * 3) / 4f;
        string del = _armed == n ? Tr("PresetPage.Really") : Tr("PresetPage.Delete");
        var buttons = packs.Length > 0
            ? new Stack(true,
                SmallButton(Tr("PresetPage.GetPack"), id, bw * 2 + 0.06f, Orange),
                SmallButton(Tr("PresetPage.Code"), id + 3, bw, Blue),
                SmallButton(del, id + 2, bw, Red)) { Gap = 0.06f }
            : new Stack(true,
                SmallButton(Tr("PresetPage.Load"), id, bw, Green),
                SmallButton(Tr("PresetPage.Export"), id + 1, bw, Dim),
                SmallButton(Tr("PresetPage.Code"), id + 3, bw, Blue),
                SmallButton(del, id + 2, bw, Red)) { Gap = 0.06f };
        slot.Add(buttons, 0.1f, 0.1f, false, true);
        return slot;
    }

    private static Button SmallButton(string text, int id, float w, Color c) =>
        new(new Label(text, 1.1f) { Width = w - 0.08f, MinFontSize = 0.7f, TextAlign = TextAlignmentOptions.Center }, () => Click(id))
        {
            Size = new Vector2(w, 0.32f),
            Padding = new Vector2(0.04f, 0.02f),
            Color = c,
            Fill = PageLook.Fill(c),
        };

    private static Button SmallAct(string text, float w, Color c, Action act) =>
        new(new Label(text, 1.2f) { Width = w - 0.1f, MinFontSize = 0.8f, NoWrap = true, TextAlign = TextAlignmentOptions.Center }, () => Act(act))
        {
            Size = new Vector2(w, 0.36f),
            Padding = new Vector2(0.04f, 0.02f),
            Color = c,
            Fill = PageLook.Fill(c),
        };

    private static Button BarButton(string text, float w, Color c, Action act) =>
        new(new Label(text, 1.4f) { Width = w - 0.16f, MinFontSize = 0.9f, TextAlign = TextAlignmentOptions.Center }, () => Act(act))
        {
            Size = new Vector2(w, BarH),
            Padding = new Vector2(0.06f, 0.03f),
            Color = c,
            Fill = PageLook.Fill(c),
        };

    private static void Act(Action act)
    {
        _armed = -1;
        _wasArmed = _armedFile;
        _armedFile = null;
        _wasResetAsk = _resetAsk;
        _resetAsk = false;
        try { act(); }
        catch (Exception e) { Logger.Exception(e, "PresetPage"); }
        Refresh();
    }

    private static Widget SaveSlot(float w) =>
        new Button(new Label("＋ " + Tr("PresetPage.SaveCurrent"), 1.5f) { Width = w - 0.3f, MinFontSize = 1f, Color = SubText, TextAlign = TextAlignmentOptions.Center }, () => Click(0))
        {
            Size = new Vector2(w, SlotH),
            Color = Dim,
        };

    private static void Say(string s)
    {
        _status = s ?? "";
        Logger.Info($"プリセット: {s}", "PresetPage");
    }

    private static void SayLater(string s) { Say(s); Refresh(); }

    private static void SayLong(string s)
    {
        s ??= "";
        int nl = s.IndexOf('\n');
        Say(nl < 0 ? s : s[..nl] + " " + Tr("AutoPreset.SeeChat"));
        if (nl >= 0 && PlayerControl.LocalPlayer) Utils.SendMessage(s, PlayerControl.LocalPlayer.PlayerId, Tr("AutoPreset.Title"));
    }

    private static void Click(int id)
    {
        try { DoClick(id); }
        catch (Exception e) { Logger.Exception(e, "PresetPage"); }
    }

    private static void DoClick(int id)
    {
        int armed = _armed;
        _armed = -1;
        _armedFile = null;
        switch (id)
        {
            case 0:
                Say(PresetStore.Save(_nameText.Trim(), _descText.Trim()));
                break;
            default:
            {
                int n = (id - 100) / 4, kind = (id - 100) % 4;
                if (n < 0 || n >= _names.Count) break;
                string name = _names[n];
                if (kind == 0) Say(PresetStore.LoadAsking(name, SayLater));
                else if (kind == 1) Say(PresetStore.Export(name));
                else if (kind == 3) Say(PresetStore.CopyCode(name, SayLater));
                else if (kind == 2)
                {
                    if (armed != n) { _armed = n; Say(string.Format(Tr("PresetPage.PressAgain"), name)); }
                    else Say(PresetStore.Delete(name));
                }
                break;
            }
        }
        Refresh();
    }

    private static string Tr(string key) => Translator.GetString(key);
}
