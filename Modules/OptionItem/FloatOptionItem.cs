using System;
using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    public class FloatOptionItem : OptionItem
    {
        public FloatValueRule Rule;
        public FloatValueRule LegacyRule;

        internal bool CanRetime => ValueFormat is OptionFormat.Seconds or OptionFormat.Times or OptionFormat.Pieces or OptionFormat.Votes or OptionFormat.Turns or OptionFormat.day
            && LegacyRule == null && Rule is not SecondsValueRule
            && Rule.MinValue >= 0f && Rule.Step >= NewRule.Step && Rule.MaxValue <= SecondsValueRule.Top;

        SecondsValueRule NewRule => ValueFormat == OptionFormat.Seconds ? SecondsValueRule.Instance : SecondsValueRule.Whole;

        internal void Retime()
        {
            LegacyRule = Rule;
            Rule = NewRule;
        }

        public override int FromLegacy(int raw)
            => LegacyRule == null ? raw : Rule.GetNearestIndex(LegacyRule.GetValueByIndex(raw));

        public FloatOptionItem(string name, float defaultValue, TabGroup tab, bool isSingleValue, FloatValueRule rule)
        : base(name, rule.GetNearestIndex(defaultValue), tab, isSingleValue)
        {
            Rule = rule;
        }
        public static FloatOptionItem Create(
            string name, FloatValueRule rule, float defaultValue, TabGroup tab, bool isSingleValue
        )
        {
            return new FloatOptionItem(
                name, defaultValue, tab, isSingleValue, rule
            );
        }
        public static FloatOptionItem Create(
            Enum name, FloatValueRule rule, float defaultValue, TabGroup tab, bool isSingleValue
        )
        {
            return new FloatOptionItem(
                name.ToString(), defaultValue, tab, isSingleValue, rule
            );
        }
        public static FloatOptionItem Create(
            SimpleRoleInfo roleInfo, Enum name, FloatValueRule rule, float defaultValue, bool isSingleValue, OptionItem parent = null
        )
        {
            var opt = new FloatOptionItem(
                name.ToString(), defaultValue, roleInfo.Tab, isSingleValue, rule
            );
            opt.SetParent(parent ?? roleInfo.RoleOption);
            return opt;
        }
        public static FloatOptionItem Create(
            SimpleRoleInfo roleInfo, string name, FloatValueRule rule, float defaultValue, bool isSingleValue, OptionItem parent = null
        )
        {
            var opt = new FloatOptionItem(
                name, defaultValue, roleInfo.Tab, isSingleValue, rule
            );
            opt.SetParent(parent ?? roleInfo.RoleOption);
            return opt;
        }

        public override int GetInt() => (int)Rule.GetValueByIndex(CurrentValue);
        public override float GetFloat() => Rule.GetValueByIndex(CurrentValue);
        public override string GetString()
        {
            if (Rule is SecondsValueRule s && s.IsInfinite(CurrentValue)) return "∞";
            return ApplyFormat(Rule.GetValueByIndex(CurrentValue).ToString());
        }
        public override int GetValue()
            => Rule.RepeatIndex(base.GetValue());

        public override void SetValue(int value, bool doSync = true)
        {
            base.SetValue(Rule.RepeatIndex(value), doSync);
        }
    }
}