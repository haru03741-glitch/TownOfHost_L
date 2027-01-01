using TownOfHostL.Roles.Core;
﻿using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Modules;
using UnityEngine;

namespace TownOfHostL
{
    [Flags]
    public enum OptionTopic
    {
        None = 0,
        Meeting = 1,
        Sabotage = 2,
        DoorSabotage = 4,
        AnySabotage = 8,
    }

    public enum AnyModeScope
    {
        None,
        Self,
        WithChildren,
    }

    public abstract class OptionItem
    {
        #region static
        public static IReadOnlyList<OptionItem> AllOptions => _allOptions;
        private static readonly List<OptionItem> _allOptions = new(1024);
        public static void ForgetAll()
        {
            _allOptions.Clear();
            byKey = null;
            byId = null;
            rolesInGame.Clear();
            signature = 0;
        }
        private static int signature;
        public static int Signature
        {
            get
            {
                if (signature != 0) return signature;
                uint h = 2166136261;
                foreach (var o in _allOptions) foreach (var c in o.Name) h = (h ^ c) * 16777619;
                return signature = (int)((h ^ (uint)_allOptions.Count) & 0x7fffffff) | 1;
            }
        }
        public static int CurrentPreset { get; set; }
        public static bool KeyDuplicated { get; private set; } = false;
        #endregion

        public string Key => key ??= BuildKey();
        private string key;
        private long id;
        public long Id => id != 0 ? id : id = HashOf(Key);
        private static Dictionary<long, OptionItem> byId;
        private static long HashOf(string text)
        {
            ulong h = 14695981039346656037;
            foreach (var c in text) h = (h ^ c) * 1099511628211;
            return (long)((h ^ (h >> 48)) & 0xffffffffffff) | 1L << 48;
        }
        public static void WriteId(Hazel.MessageWriter w, long id)
        {
            w.Write((uint)id);
            w.Write((ushort)(id >> 32));
        }
        public static long ReadId(Hazel.MessageReader r) => r.ReadUInt32() | (long)r.ReadUInt16() << 32 | 1L << 48;
        public static OptionItem OfId(long id)
        {
            if (byId == null)
            {
                byId = new(_allOptions.Count);
                foreach (var o in _allOptions)
                    if (!byId.TryAdd(o.Id, o)) Logger.Error($"設定の番号が重なっています: {o.Key} と {byId[o.Id].Key}", "OptionItem");
            }
            return byId.GetValueOrDefault(id);
        }
        public string Name { get; }
        public string KeyName { get; private set; }
        public int DefaultValue { get; private set; }
        public TabGroup Tab { get; }
        public bool IsSingleValue { get; }

        public Color NameColor { get; protected set; }
        public OptionFormat ValueFormat { get; protected set; }
        public CustomGameMode GameMode { get; protected set; }
        public bool IsHeader { get; protected set; }
        public string IsHeaderName { get; protected set; }
        public bool IsHidden { get; protected set; }
        public bool IsFixValue { get; protected set; }
        public bool IsText { get; protected set; }
        public OptionTopic Topic { get; protected set; }
        public AnyModeScope AnyMode { get; protected set; }
        private bool needsRoles;
        /// 役職の仕組みが要る設定 (子も含む)。付けない CustomGameMode.All の設定は全部のモードに出るので、どのモードでも効くように作る。
        public bool NeedsRoles
        {
            get
            {
                for (var o = this; o != null; o = o.Parent)
                    if (o.needsRoles) return true;
                return false;
            }
        }
        public OptionItem SetNeedsRoles() => Do(i => i.needsRoles = true);

        public Dictionary<string, string> ReplacementDictionary
        {
            get => _replacementDictionary;
            set
            {
                if (value == null) _replacementDictionary?.Clear();
                else _replacementDictionary = value;
            }
        }
        private Dictionary<string, string> _replacementDictionary;

        public int[] AllValues { get; private set; } = new int[NumPresets];
        public int CurrentValue
        {
            get => GetValue();
            set => SetValue(value);
        }
        public int SingleValue { get; private set; }

        public OptionItem Parent { get; private set; }
        public List<OptionItem> Children;

        public event EventHandler<UpdateValueEventArgs> UpdateValueEvent;

        public OptionItem(string name, int defaultValue, TabGroup tab, bool isSingleValue)
        {
            Name = name;
            DefaultValue = defaultValue;
            Tab = tab;
            IsSingleValue = isSingleValue;

            NameColor = Color.white;
            ValueFormat = OptionFormat.None;
            GameMode = CustomGameMode.Standard;
            IsHeader = false;
            IsHeaderName = "";
            IsHidden = false;
            IsFixValue = false;
            IsText = false;
            IsFeatureOption = CreatingFeatures;
            Index = _allOptions.Count;
            Children = new();

            if (this is PresetOptionItem)
            {
                SingleValue = DefaultValue;
                CurrentPreset = SingleValue;
            }
            else if (IsSingleValue)
            {
                SingleValue = DefaultValue;
            }
            else
            {
                for (int i = 0; i < NumPresets; i++)
                    AllValues[i] = DefaultValue;
            }

            _allOptions.Add(this);
        }

        public OptionItem Do(Action<OptionItem> action)
        {
            action(this);
            return this;
        }

        public OptionItem SetColor(Color value) => Do(i => i.NameColor = value);
        public OptionItem SetValueFormat(OptionFormat value) => Do(i => i.ValueFormat = value);
        public OptionItem SetGameMode(CustomGameMode value) => Do(i => i.GameMode = value);
        public OptionItem SetHeader(bool value, string str = "") => Do(i => { i.IsHeader = value; if (str != "") i.IsHeaderName = str; });
        public OptionItem SetHidden(bool value) => Do(i => i.IsHidden = value);
        public OptionItem SetTopic(OptionTopic value) => Do(i => i.Topic = value);
        public OptionItem SetAnyMode(bool withChildren = true) => Do(i => i.AnyMode = withChildren ? AnyModeScope.WithChildren : AnyModeScope.Self);
        public bool WorksInAnyMode
        {
            get
            {
                if (AnyMode != AnyModeScope.None) return true;
                for (var o = Parent; o != null; o = o.Parent)
                    if (o.AnyMode == AnyModeScope.WithChildren) return true;
                return false;
            }
        }
        public OptionTopic AllTopics
        {
            get
            {
                var t = OptionTopic.None;
                for (var o = this; o != null; o = o.Parent) t |= o.Topic;
                return t;
            }
        }
        public static void SetTopicFrom(int index, OptionTopic value)
        {
            for (int i = index; i < _allOptions.Count; i++)
                if (_allOptions[i].Topic == OptionTopic.None) _allOptions[i].Topic = value;
        }
        public Func<bool> EnabledCondition { get; private set; }
        public Func<List<(CustomRoles role, OptionItem opt)>> PickToggles;
        public CommandPick Commands;
        public OptionItem SetEnabled(Func<bool> condition) => Do(i => i.EnabledCondition = condition);
        public OptionItem SetFixValue(bool value) => Do(i => i.IsFixValue = value);
        public OptionItem SetText(bool value) => Do(i => i.IsText = value);
        public OptionItem SetReplacementDictionary(Dictionary<string, string> value) => Do(i => i.ReplacementDictionary = value);
        public OptionItem SetKeyName(string value) => Do(i => i.KeyName = value);

        public OptionItem SetParent(OptionItem parent) => Do(i =>
        {
            if (i.Parent == parent && parent?.Children.Contains(i) == true) return;
            i.Parent?.Children.Remove(i);
            i.Parent = parent;
            parent?.SetChild(i);
        });
        public OptionItem SetChild(OptionItem child) => Do(i => i.Children.Add(child));
        public OptionZeroNotation ZeroNotation { get; protected set; } = OptionZeroNotation.None;
        public Func<string> funcOptionName { get; protected set; }
        public OptionItem SetZeroNotation(OptionZeroNotation value) => Do(i => i.ZeroNotation = value);
        public OptionItem SetOptionName(Func<string> value) => Do(i => i.funcOptionName = value);
        public OptionItem SetTooltip(Func<string> value) => this;
        public OptionItem SetParentRole(CustomRoles parentrole) => this;
        public OptionItem SetColorcode(string value) => Do(i => { if (TownOfHostL.Platform.HtmlColor.TryParse(value, out var c)) i.NameColor = c; });
        public OptionItem SetInfo(string value) => this;
        public OptionItem RegisterUpdateValueEvent(EventHandler<UpdateValueEventArgs> handler)
            => Do(i => UpdateValueEvent += handler);

        public OptionItem AddReplacement((string key, string value) kvp)
            => Do(i =>
            {
                ReplacementDictionary ??= new();
                ReplacementDictionary.Add(kvp.key, kvp.value);
            });

        public virtual string GetName(bool disableColor = false, bool colorLighter = false)
        {
            var funcName = funcOptionName?.Invoke();
            if (!string.IsNullOrEmpty(funcName))
                return disableColor ? funcName : Utils.ColorString(colorLighter ? NameColor.ShadeColor(-0.3f) : NameColor, funcName);
            return disableColor ?
                Translator.GetString(Name, ReplacementDictionary) :
                Utils.ColorString(colorLighter ? NameColor.ShadeColor(-0.3f) : NameColor, Translator.GetString(Name, ReplacementDictionary));
        }
        public virtual bool GetBool() => CurrentValue != 0 && ParentOn;
        protected bool ParentOn => Parent == null || Parent.GetBool() || rolesInGame.Contains(Parent);
        private static readonly HashSet<OptionItem> rolesInGame = new();
        public static void MarkRoleInGame(Roles.Core.CustomRoles role)
        {
            if (Options.CustomRoleSpawnChances != null && Options.CustomRoleSpawnChances.TryGetValue(role, out var spawn)) rolesInGame.Add(spawn);
        }
        public static void ClearRolesInGame() => rolesInGame.Clear();
        public bool IsOn => CurrentValue != 0;
        public virtual int GetInt() => CurrentValue;
        public virtual float GetFloat() => CurrentValue;
        public virtual string GetString() => ApplyFormat(CurrentValue.ToString());
        public virtual int GetValue() => remoteValues != null && this is not PresetOptionItem ? remoteValues[Index] : StoredValue;
        public int StoredValue => IsSingleValue ? SingleValue : AllValues[CurrentPreset];
        public int Index { get; }

        private static int[] remoteValues;
        public static bool HasRemoteValues => remoteValues != null;
        public static void BeginRemoteValues()
        {
            remoteValues = new int[_allOptions.Count];
            for (int i = 0; i < _allOptions.Count; i++) remoteValues[i] = _allOptions[i].DefaultValue;
        }
        public static void SetRemoteValue(int index, int value)
        {
            if (remoteValues != null && (uint)index < (uint)remoteValues.Length) remoteValues[index] = value;
        }
        public static void EndRemoteValues() => remoteValues = null;
        public bool IsFeatureOption { get; }
        public static bool CreatingFeatures { get; set; }


        public string ApplyFormat(string value)
        {
            if (ZeroNotation != OptionZeroNotation.None && value == "0")
            {
                switch (ZeroNotation)
                {
                    case OptionZeroNotation.Infinity: return "∞";
                    case OptionZeroNotation.Hyphen: return "―";
                    case OptionZeroNotation.Off: return "×";
                }
            }
            if (ValueFormat == OptionFormat.None) return value;
            return string.Format(Translator.GetString("Format." + ValueFormat), value);
        }

        public virtual void SetValue(int afterValue, bool doSave, bool doSync = true)
        {
            if (HasRemoteValues) { Modules.Net.RemoteSettings.Change(this, afterValue); return; }
            int beforeValue = CurrentValue;
            var beforeText = Modules.SettingChangeNotice.Wants(this) ? GetString() : null;
            if (IsSingleValue)
                SingleValue = afterValue;
            else
                AllValues[CurrentPreset] = afterValue;

            CallUpdateValueEvent(beforeValue, afterValue);
            if (beforeValue != afterValue) Modules.Net.ModClientSync.OnOptionChanged(this);
            if (doSave)
                OptionSaver.RequestSave();
            if (beforeText != null && beforeValue != afterValue) Modules.SettingChangeNotice.OnChanged(this, beforeText, GetString());
            if (!SettingsUI.SettingsPages.Batching) SettingsUI.SettingsPages.RefreshAllSafe();
        }
        public virtual void SetValue(int afterValue, bool doSync = true) => SetValue(afterValue, true, doSync);

        public void SetAllValues(int[] values)
        {
            AllValues = values;
            Modules.Net.ModClientSync.OnOptionsReloaded();
        }

        public static OptionItem operator ++(OptionItem item)
            => item.Do(i => i.SetValue(i.CurrentValue + 1));
        public static OptionItem operator --(OptionItem item)
            => item.Do(i => i.SetValue(i.CurrentValue - 1));

        private static Dictionary<string, OptionItem> byKey;

        private string KeyPath => Parent == null ? KeyName ?? Name : $"{Parent.Key}/{KeyName ?? Name}";
        private string BuildKey()
        {
            var path = KeyPath;
            if (byKey == null || byKey.TryAdd(path, this)) return path;
            OnKeyOverlap(path);
            for (int n = 2; ; n++)
            {
                var numbered = $"{path}#{n}";
                if (byKey.TryAdd(numbered, this)) return numbered;
            }
        }

        public static void FinalizeKeys()
        {
            byKey = new(_allOptions.Count);
            var depthOf = new Dictionary<OptionItem, int>(_allOptions.Count);
            int Depth(OptionItem o)
            {
                if (depthOf.TryGetValue(o, out var d)) return d;
                d = o.Parent == null ? 0 : Depth(o.Parent) + 1;
                depthOf[o] = d;
                return d;
            }
            var byDepth = new SortedDictionary<int, List<OptionItem>>();
            foreach (var o in _allOptions)
            {
                var d = Depth(o);
                if (!byDepth.TryGetValue(d, out var list)) byDepth[d] = list = new();
                list.Add(o);
            }
            foreach (var level in byDepth.Values)
            {
                var groups = new Dictionary<string, List<OptionItem>>();
                foreach (var o in level)
                {
                    var path = o.KeyPath;
                    if (!groups.TryGetValue(path, out var g)) groups[path] = g = new();
                    g.Add(o);
                }
                foreach (var (path, g) in groups)
                {
                    if (g.Count == 1 && !byKey.ContainsKey(path))
                    {
                        g[0].key = path;
                        byKey[path] = g[0];
                        continue;
                    }
                    OnKeyOverlap(path);
                    var n = 1;
                    foreach (var o in g)
                    {
                        var k = n == 1 ? path : $"{path}#{n}";
                        while (!byKey.TryAdd(k, o)) k = $"{path}#{++n}";
                        o.key = k;
                        n++;
                    }
                }
            }
        }

        private static void OnKeyOverlap(string path)
        {
#if DEBUG
            KeyDuplicated = true;
#endif
            Logger.Error($"設定のキー {path} が重なっています。KeyName で別の名前を付けてください", "OptionItem");
        }

        public virtual int FromLegacy(int raw) => raw;
        public int Stride = 1;
        internal bool Widened;
        public int FromVersion(int raw, int version) => version <= 1 || version == 2 && Widened ? FromLegacy(raw) : raw;
        private static readonly Dictionary<string, List<OptionItem>> oldKeys = new();
        public static IEnumerable<string> OldKeys => oldKeys.Keys;
        public static bool IsOldKey(string key) => oldKeys.ContainsKey(key);
        public OptionItem SetOldKey(string value) => Do(i =>
        {
            if (!oldKeys.TryGetValue(value, out var list)) oldKeys[value] = list = new();
            list.Add(i);
        });
        public static void MoveOldKeys(Dictionary<string, int> values)
        {
            foreach (var (old, options) in oldKeys)
                if (values.Remove(old, out var value))
                    foreach (var o in options) if (o.Key != old) values.TryAdd(o.Key, value);
        }
        public static int UpgradeLegacy(string key, int raw, int version) => TryGetByKey(key, out var o) ? o.FromVersion(raw, version) : raw;

        public static void RetimeSeconds()
        {
            int n = 0;
            foreach (var o in _allOptions)
            {
                if (o is FloatOptionItem f && f.CanRetime) f.Retime();
                else if (o is IntegerOptionItem it && it.CanRetime) it.Retime();
                else if (o is FloatOptionItem fw && fw.CanWiden) { fw.Widen(); o.Widened = true; }
                else if (o is IntegerOptionItem iw && iw.CanWiden) { iw.Widen(); o.Widened = true; }
                else continue;
                o.DefaultValue = o.FromLegacy(o.DefaultValue);
                o.SingleValue = o.FromLegacy(o.SingleValue);
                for (int i = 0; i < o.AllValues.Length; i++) o.AllValues[i] = o.FromLegacy(o.AllValues[i]);
                n++;
            }
            Logger.Info($"数の設定 {n} 個を 0〜560・∞ の目盛りにしました", "OptionItem");
        }

        public static bool TryGetByKey(string key, out OptionItem option)
        {
            option = null;
            return byKey != null && byKey.TryGetValue(key, out option);
        }

        public static void SwitchPreset(int newPreset)
        {
            CurrentPreset = Math.Clamp(newPreset, 0, NumPresets - 1);
            Modules.Net.PackNotice.PresetChanged();
            Modules.Net.ModClientSync.OnOptionsReloaded();
            SettingsUI.SettingsPages.RefreshAllSafe();
        }

        private void CallUpdateValueEvent(int beforeValue, int currentValue)
        {
            if (UpdateValueEvent == null) return;
            try
            {
                UpdateValueEvent(this, new UpdateValueEventArgs(beforeValue, currentValue));
            }
            catch (Exception ex)
            {
                Logger.Error($"[{Name}] UpdateValueEventの呼び出し時に例外が発生しました", "OptionItem.UpdateValueEvent");
                Logger.Exception(ex, "OptionItem.UpdateValueEvent");
            }
        }

        public class UpdateValueEventArgs : EventArgs
        {
            public int CurrentValue { get; set; }
            public int BeforeValue { get; set; }
            public UpdateValueEventArgs(int beforeValue, int currentValue)
            {
                CurrentValue = currentValue;
                BeforeValue = beforeValue;
            }
        }

        public const int NumPresets = 1;
    }

    public enum TabGroup
    {
        ModMainSettings,
        ImpostorRoles,
        MadmateRoles,
        CrewmateRoles,
        NeutralRoles,
        UnitRoles,
        Addons,
        GhostRoles,
    }

    public enum OptionFormat
    {
        None,
        Players,
        Seconds,
        Percent,
        Times,
        Multiplier,
        Votes,
        Pieces,
        Pair,
        Turns,
        day,
        Set,
        Games,
        Minutes,
    }
    public enum OptionZeroNotation
    {
        None,
        Infinity,
        Hyphen,
        Off
    }
}
