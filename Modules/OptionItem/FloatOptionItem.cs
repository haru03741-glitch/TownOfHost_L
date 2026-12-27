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

        const float FineStep = 0.05f, FineTop = 5f;

        internal bool CanWiden => LegacyRule == null && Rule.GetType() == typeof(FloatValueRule) && ValueFormat switch
        {
            OptionFormat.Percent => Rule.Step > 1f && OnGrid(1f),
            OptionFormat.Multiplier => Rule.MinValue >= 0f && OnGrid(FineStep) && (Rule.Step > FineStep * 1.5f || Rule.MaxValue < FineTop),
            _ => false,
        };

        bool OnGrid(float step) => Math.Abs(Rule.Step / step - Math.Round(Rule.Step / step)) < 0.01f;

        internal void Widen()
        {
            LegacyRule = Rule;
            bool percent = ValueFormat == OptionFormat.Percent;
            float step = percent ? 1f : FineStep;
            Stride = Math.Max(1, (int)Math.Round(LegacyRule.Step / step));
            Rule = new FloatValueRule(LegacyRule.MinValue, percent ? LegacyRule.MaxValue : Math.Max(LegacyRule.MaxValue, FineTop), step);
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