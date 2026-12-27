using System;

namespace TownOfHostL
{
    public abstract class ValueRule<T>
    {
        public T MinValue { get; protected set; }
        public T MaxValue { get; protected set; }
        public T Step { get; protected set; }

        public ValueRule(T minValue, T maxValue, T step)
        {
            MinValue = minValue;
            MaxValue = maxValue;
            Step = step;
        }
        public ValueRule((T, T, T) tuple)
        : this(tuple.Item1, tuple.Item2, tuple.Item3)
        { }

        public abstract int MaxIndex { get; }
        public abstract int RepeatIndex(int value);
        public abstract T GetValueByIndex(int index);
        public abstract int GetNearestIndex(T num);
    }

    public class IntegerValueRule : ValueRule<int>
    {
        public IntegerValueRule(int minValue, int maxValue, int step)
        : base(minValue, maxValue, step) { }
        public IntegerValueRule((int, int, int) tuple)
        : base(tuple) { }

        public static implicit operator IntegerValueRule((int, int, int) tuple)
            => new(tuple);

        public override int MaxIndex => (MaxValue - MinValue) / Step;

        public override int RepeatIndex(int value)
        {
            value = value % (MaxIndex + 1);
            if (value < 0) value = MaxIndex;
            return value;
        }

        public override int GetValueByIndex(int index)
            => RepeatIndex(index) * Step + MinValue;

        public override int GetNearestIndex(int num)
        {
            return Math.Clamp((int)Math.Round((num - MinValue) / (float)Step), 0, (MaxValue - MinValue) / Step);
        }
    }

    public class FloatValueRule : ValueRule<float>
    {
        public FloatValueRule(float minValue, float maxValue, float step)
        : base(minValue, maxValue, step) { }
        public FloatValueRule((float, float, float) tuple)
        : base(tuple) { }

        public static implicit operator FloatValueRule((float, float, float) tuple)
            => new(tuple);

        public override int MaxIndex => (int)((MaxValue - MinValue) / Step + 0.01f);

        public override int RepeatIndex(int value)
        {
            value = value % (MaxIndex + 1);
            if (value < 0) value = MaxIndex;
            return value;
        }

        public override float GetValueByIndex(int index)
        {
            decimal ss = RepeatIndex(index) * (decimal)Step + (decimal)MinValue;
            return (float)ss;
        }

        public override int GetNearestIndex(float num)
        {
            return Math.Clamp((int)Math.Round((num - MinValue) / Step), 0, MaxIndex);
        }
    }

    public sealed class CountValueRule : IntegerValueRule
    {
        public const int Top = 560, Infinite = 9999;
        public static readonly CountValueRule Instance = new();
        CountValueRule() : base(0, Top + 1, 1) { }
        public int InfiniteIndex => MaxValue - MinValue;
        public bool IsInfinite(int index) => RepeatIndex(index) == InfiniteIndex;
        public override int GetValueByIndex(int index) => IsInfinite(index) ? Infinite : base.GetValueByIndex(index);
        public override int GetNearestIndex(int num) => num > Top ? InfiniteIndex : base.GetNearestIndex(num);
    }

    public sealed class LimitedCountRule : IntegerValueRule
    {
        readonly int lowest;
        public int Lowest => lowest;
        public LimitedCountRule(int lowest, int highest) : base(0, highest, 1) => this.lowest = lowest;
        public override int RepeatIndex(int value)
        {
            if (value < 0) return MaxValue;
            if (value == MaxValue + 1) return lowest;
            return Math.Clamp(value, lowest, MaxValue);
        }
        public override int GetNearestIndex(int num) => Math.Clamp(num, lowest, MaxValue);
    }

    public sealed class SecondsValueRule : FloatValueRule
    {
        public const float Top = 560f, Unit = 0.5f, Infinite = 9999f;
        public static readonly SecondsValueRule Instance = new(Unit);
        public static readonly SecondsValueRule Whole = new(1f);
        SecondsValueRule(float step) : base(0f, Top + step, step) { }
        public int InfiniteIndex => (int)((MaxValue - MinValue) / Step);
        public bool IsInfinite(int index) => RepeatIndex(index) == InfiniteIndex;
        public override float GetValueByIndex(int index) => IsInfinite(index) ? Infinite : base.GetValueByIndex(index);
        public override int GetNearestIndex(float num) => num > Top + Step / 2f ? InfiniteIndex : base.GetNearestIndex(num);
    }
}