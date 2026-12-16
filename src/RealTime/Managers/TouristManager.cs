namespace RealTime.Managers
{
    using System;
    using RealTime.CustomAI;
    using RealTime.Utils;

    internal static class TouristManager
    {
        public static SyncDictionary<uint, TouristData> TouristsData;

        public struct TouristData
        {
            public TouristState CurrentState;
            public TouristState ActiveTravelState;
            public int Day;
            public DailyMealFlags Consumed;
            public byte Snacks;
            public DateTime LastSnack;
            public ushort Building;   // current/pending meal building
            public MealType Type;     // current/pending meal type, None when idle
            public DateTime End;      // default = pending (not arrived yet)
        }

        public static void Init() => TouristsData ??= [];

        public static void Deinit() => TouristsData = [];

        public static bool TouristDataExist(uint citizenID) => TouristsData.ContainsKey(citizenID);

        public static TouristData GetTouristData(uint citizenID) => !TouristsData.TryGetValue(citizenID, out var touristData) ? default : touristData;

        public static void SetTouristData(uint citizenID, TouristData touristData) => TouristsData[citizenID] = touristData;

        public static void RemoveTouristData(uint citizenID) => TouristsData.Remove(citizenID);
    }
}
