using System;
using System.Collections.Generic;

namespace TownOfHostL
{
    public interface IRandom
    {
        public int Next(int maxValue);
        public int Next(int minValue, int maxValue);

        public static Dictionary<int, Type> randomTypes = new()
        {
            { 0, typeof(NetRandomWrapper) },
            { 1, typeof(NetRandomWrapper) },
            { 2, typeof(HashRandomWrapper) },
            { 3, typeof(Xorshift) },
            { 4, typeof(MersenneTwister) },
        };

        public static IRandom Instance { get; private set; }
        public static void SetInstance(IRandom instance)
        {
            if (instance != null)
                Instance = instance;
        }

        public static void SetInstanceById(int id)
        {
            if (randomTypes.TryGetValue(id, out var type))
            {
                if (Instance == null || Instance.GetType() != type)
                {
                    Instance = Activator.CreateInstance(type) as IRandom ?? Instance;
                }
            }
            else Logger.Warn($"無効なID: {id}", "IRandom.SetInstanceById");
        }
    }
}