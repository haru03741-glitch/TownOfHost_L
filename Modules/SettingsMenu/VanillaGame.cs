// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/VanillaGame.cs and src/Roles/Builtin/VanillaRoles.cs (VanillaOpt) (GPL-3.0)
using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

internal static class VanillaGame
{
    internal sealed class Section
    {
        public string Title;
        public readonly List<VanillaMenuOpt> Opts = new();
    }

    private static readonly List<Section> Sections = new();

    public static IReadOnlyList<Section> All => Sections;

    public static bool Dirty;

    public static void Rebuild()
    {
        Sections.Clear();
        Core.Modes.VanillaHnsSeekerPick.ClearVanillaPick();
        var gm = GameManager.Instance;
        var list = gm ? gm.GameSettingsList : null;
        var cats = list ? list.AllCategories : null;
        if (cats == null) return;
        var tc = TranslationController.Instance;
        foreach (var cat in cats)
        {
            if (cat == null || cat.AllGameSettings == null) continue;
            string title = tc ? tc.GetString(cat.CategoryName) : cat.CategoryName.ToString();
            var sec = new Section { Title = title };
            foreach (var s in cat.AllGameSettings)
            {
                var opt = VanillaMenuOpt.From(s);
                if (opt != null) sec.Opts.Add(opt);
            }
            if (sec.Opts.Count > 0) Sections.Add(sec);
        }
    }

    public static void MarkCustom(IGameOptions opts)
    {
        if (opts == null) return;
        if (opts.TryCast<NormalGameOptionsV12>() is { } normal)
        {
            normal.IsDefaults = false;
            normal.RulesPreset = RulesPresets.Custom;
        }
        else if (opts.TryCast<HideNSeekGameOptionsV12>() is { } hns)
        {
            hns.IsDefaults = false;
            hns.RulesPreset = RulesPresets.Custom;
        }
    }

    public static void KeepRoomLanguage(IGameOptions loaded, IGameOptions current)
    {
        if (loaded == null || current == null) return;
        var keywords = current.Keywords;
        if (loaded.TryCast<NormalGameOptionsV12>() is { } normal) normal.Keywords = keywords;
        else if (loaded.TryCast<HideNSeekGameOptionsV12>() is { } hns) hns.Keywords = keywords;
    }

    public static void OnMenuClosed()
    {
        if (!Dirty) return;
        Dirty = false;
        try
        {
            var opts = GameOptionsManager.Instance;
            if (opts == null) return;
            if (opts.CurrentGameOptions != null && opts.CurrentGameOptions.GameMode == GameModes.HideNSeek) opts.SaveHideNSeekHostOptions();
            else opts.SaveNormalHostOptions();
            if (GameManager.Instance) GameManager.Instance.LogicOptions.SyncOptions();
        }
        catch (Exception e)
        {
            Logger.Warn($"本編の設定の同期に失敗: {e.Message}", "VanillaGame");
        }
    }
}

internal sealed class VanillaMenuOpt : MenuOpt
{
    private readonly BaseGameSetting _setting;
    private readonly FloatGameSetting _float;
    private readonly IntGameSetting _int;
    private readonly CheckboxGameSetting _check;
    private readonly StringGameSetting _string;
    private readonly StringNames[] _values;
    private readonly string _label;
    private readonly float _min, _step;
    private readonly int _stride = 1;
    private int _count;
    private int _index;

    public StringNames SettingTitle => _setting != null ? _setting.Title : default;

    private VanillaMenuOpt(string label, BaseGameSetting s, FloatGameSetting f, IntGameSetting i, CheckboxGameSetting c, StringGameSetting str) : base(null)
    {
        _label = label;
        _setting = s;
        _float = f;
        _int = i;
        _check = c;
        _string = str;
        if (str != null)
        {
            var v = str.Values;
            _values = new StringNames[v != null ? v.Length : 0];
            for (int k = 0; k < _values.Length; k++) _values[k] = v[k];
            _count = _values.Length;
        }
        else if (f != null)
        {
            var (lo, hi) = Range(s.Title, f.ValidRange.min, f.ValidRange.max);
            _min = lo;
            float own = f.Increment > 0f ? f.Increment : 1f;
            _step = Step(s.Title, own);
            if (IsMultiplier(s.Title)) _stride = Math.Max(1, (int)Math.Round(own / _step));
            _count = (int)Math.Round((hi - _min) / _step) + 1;
        }
        else if (i != null)
        {
            var (lo, hi) = Range(s.Title, i.ValidRange.min, i.ValidRange.max);
            _min = lo;
            _step = Math.Max((int)Step(s.Title, i.Increment), 1);
            _count = (int)Math.Round((hi - _min) / _step) + 1;
        }
        else _count = 2;
        _count = Math.Max(_count, 1);
    }

    private static (float min, float max) Range(StringNames title, float min, float max)
    {
        switch (title)
        {
            case StringNames.GameShortTasks:
            case StringNames.GameLongTasks:
            case StringNames.GameCommonTasks:
                return (0f, 99f);
            case StringNames.GameKillCooldown:
                return (0f, 180f);
            case StringNames.GameNumImpostors:
                return (0f, 15f);
            case StringNames.GameNumMeetings:
                return (0f, 99f);
            case StringNames.GameEmergencyCooldown:
                return (0f, 180f);
            case StringNames.GameDiscussTime:
            case StringNames.GameVotingTime:
                return (0f, 600f);
            case StringNames.GameCrewLight:
            case StringNames.GameImpostorLight:
                return (0f, 5f);
        }
        return (min, max);
    }

    private static bool IsMultiplier(StringNames title) => title is StringNames.GamePlayerSpeed or StringNames.GameCrewLight or StringNames.GameImpostorLight;

    private static float Step(StringNames title, float step) => title switch
    {
        StringNames.GameKillCooldown => 0.5f,
        StringNames.GameVotingTime or StringNames.GameEmergencyCooldown or StringNames.GameDiscussTime => 1f,
        _ when IsMultiplier(title) => 0.05f,
        _ => step,
    };

    public static VanillaMenuOpt From(BaseGameSetting s)
    {
        if (!s) return null;
        var f = s.TryCast<FloatGameSetting>();
        var i = f == null ? s.TryCast<IntGameSetting>() : null;
        var c = f == null && i == null ? s.TryCast<CheckboxGameSetting>() : null;
        var str = f == null && i == null && c == null ? s.TryCast<StringGameSetting>() : null;
        if (f == null && i == null && c == null && str == null) return null;
        string label = TranslationController.Instance ? TranslationController.Instance.GetString(s.Title) : s.Title.ToString();
        return new VanillaMenuOpt(label, s, f, i, c, str);
    }

    private static IGameOptions Options => GameOptionsManager.Instance?.CurrentGameOptions;

    public override string Key => "vanilla." + _setting.Title;
    public override string Label => _label;
    public override string PlainLabel => _label;
    public override int Index => _index;
    public override int DefaultIndex => 0;
    public override int Count => _count;
    public override bool IsToggle => _check != null;
    public override bool IsText => false;
    public override bool Fixed => false;
    public override int Stride => _stride;
    public override Color NameColor => Color.white;
    public override bool Shown => !IsMeetingSetting || Core.Modes.ModeCatalog.Current.HasMeetings;
    private bool IsMeetingSetting => _setting != null && _setting.Title is StringNames.GameNumMeetings or StringNames.GameEmergencyCooldown
        or StringNames.GameDiscussTime or StringNames.GameVotingTime or StringNames.GameConfirmImpostor or StringNames.GameAnonymousVotes;
    public override int Depth => 0;
    public override bool HasDefault => false;
    public override bool HasDetail => _setting != null;
    public override string Description
    {
        get
        {
            var key = "Vanilla." + SettingTitle + "InfoLong";
            return Translator.HasString(key) ? Translator.GetString(key) : null;
        }
    }
    protected override string DetailTitle => _label;
    protected override string ParentLine() => null;
    protected override int ChildCount => 0;
    public override string DisplayAt(int index)
    {
        if (_check != null) return index != 0 ? "ON" : "OFF";
        if (_string != null)
        {
            if (index < 0 || index >= _values.Length) return null;
            return TranslationController.Instance ? TranslationController.Instance.GetString(_values[index]) : _values[index].ToString();
        }
        return _setting.GetValueString(ValueOf(index));
    }

#pragma warning disable CS0618 // TryGet〜 は out 引数が il2cpp を跨ぐので、値を返す方を使う
    private float Read()
    {
        var o = Options;
        if (o == null) return 0f;
        if (_float != null) return o.GetFloat(_float.OptionName);
        if (_int != null) return o.GetInt(_int.OptionName);
        if (_string != null) return o.GetInt(_string.OptionName);
        return o.GetBool(_check.OptionName) ? 1f : 0f;
    }
#pragma warning restore CS0618

    public override void Sync()
    {
        float v = Read();
        _index = _check != null ? (v != 0f ? 1 : 0)
            : _string != null ? Math.Clamp((int)v, 0, Math.Max(_count - 1, 0))
            : Math.Clamp((int)Math.Round((v - _min) / _step), 0, _count - 1);
    }

    private float ValueOf(int index) => _min + index * _step;
    public override double? ValueAt(int index) => _float != null || _int != null ? Math.Round(ValueOf(index), 4) : null;

    public override string Display()
    {
        Sync();
        if (_check != null) return _index != 0 ? "ON" : "OFF";
        if (_string != null)
        {
            if (_index >= _values.Length) return "-";
            return TranslationController.Instance ? TranslationController.Instance.GetString(_values[_index]) : _values[_index].ToString();
        }
        return _setting.GetValueString(ValueOf(_index));
    }

    protected override void Write(int index)
    {
        var o = Options;
        if (o == null) return;
        _index = index;
        if (_float != null) o.SetFloat(_float.OptionName, ValueOf(index));
        else if (_int != null) o.SetInt(_int.OptionName, (int)Math.Round(ValueOf(index)));
        else if (_string != null) o.SetInt(_string.OptionName, index);
        else o.SetBool(_check.OptionName, index != 0);
        VanillaGame.MarkCustom(o);
        VanillaGame.Dirty = true;
    }
}
