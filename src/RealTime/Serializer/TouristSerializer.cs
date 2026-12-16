namespace RealTime.Serializer
{
    using System;
    using RealTime.CustomAI;
    using RealTime.Managers;
    using UnityEngine;

    public class TouristSerializer
    {
        // Some magic values to check we are line up correctly on the tuple boundaries
        private const uint uiTUPLE_START = 0xFEFEFEFE;
        private const uint uiTUPLE_END = 0xFAFAFAFA;

        private const ushort iTOURIST_DATA_VERSION = 2;

        public static void SaveData(FastList<byte> Data)
        {
            // Write out metadata
            StorageData.WriteUInt16(iTOURIST_DATA_VERSION, Data);

            // tourists data is a dictionary of citizenId to TouristData, so we need to write out the count and then each item

            StorageData.WriteUInt32(uiTUPLE_START, Data);

            StorageData.WriteInt32(TouristManager.TouristsData.Count, Data);

            // Write out each buffer settings
            foreach (var kvp in TouristManager.TouristsData)
            {
                // Write start tuple
                StorageData.WriteUInt32(uiTUPLE_START, Data);

                // Write actual settings
                StorageData.WriteUInt32(kvp.Key, Data);
                StorageData.WriteInt32((int)kvp.Value.CurrentState, Data);
                StorageData.WriteInt32((int)kvp.Value.ActiveTravelState, Data);
                StorageData.WriteInt32(kvp.Value.Day, Data);
                StorageData.WriteInt32((int)kvp.Value.Consumed, Data);
                StorageData.WriteByte(kvp.Value.Snacks, Data);
                StorageData.WriteDateTime(kvp.Value.LastSnack, Data);
                StorageData.WriteUInt16(kvp.Value.Building, Data);
                StorageData.WriteInt32((int)kvp.Value.Type, Data);
                StorageData.WriteDateTime(kvp.Value.End, Data);

                // Write end tuple
                StorageData.WriteUInt32(uiTUPLE_END, Data);
            }

            StorageData.WriteUInt32(uiTUPLE_END, Data);
        }

        public static void LoadData(int iGlobalVersion, byte[] Data, ref int iIndex)
        {
            if (Data != null && Data.Length > iIndex)
            {
                int iTouristVersion = StorageData.ReadUInt16(Data, ref iIndex);
                Debug.Log("Global: " + iGlobalVersion + " BufferVersion: " + iTouristVersion + " DataLength: " + Data.Length + " Index: " + iIndex);
                TouristManager.TouristsData ??= [];

                if (TouristManager.TouristsData.Count > 0)
                {
                    TouristManager.TouristsData.Clear();
                }

                CheckStartTuple($"TouristsData Start", iTouristVersion, Data, ref iIndex);

                int TouristData_Count = StorageData.ReadInt32(Data, ref iIndex);
                for (int i = 0; i < TouristData_Count; i++)
                {
                    CheckStartTuple($"Buffer({i})", iTouristVersion, Data, ref iIndex);

                    uint citizenId = StorageData.ReadUInt32(Data, ref iIndex);

                    var currentState = (TouristState)StorageData.ReadInt32(Data, ref iIndex);

                    var activeTravelState = TouristState.Unknown;
                    if (iTouristVersion >= 2)
                    {
                        activeTravelState = (TouristState)StorageData.ReadInt32(Data, ref iIndex);
                    }

                    int day = StorageData.ReadInt32(Data, ref iIndex);
                    var consumed = (DailyMealFlags)StorageData.ReadInt32(Data, ref iIndex);
                    byte snacks = StorageData.ReadByte(Data, ref iIndex);
                    var lastSnack = StorageData.ReadDateTime(Data, ref iIndex);
                    ushort building = StorageData.ReadUInt16(Data, ref iIndex);
                    var type = (MealType)StorageData.ReadInt32(Data, ref iIndex);
                    var end = StorageData.ReadDateTime(Data, ref iIndex);

                    TouristManager.TouristsData.Add(citizenId, new TouristManager.TouristData
                    {
                        CurrentState = currentState,
                        ActiveTravelState = activeTravelState,
                        Day = day,
                        Consumed = consumed,
                        Snacks = snacks,
                        LastSnack = lastSnack,
                        Building = building,
                        Type = type,
                        End = end
                    });

                    CheckEndTuple($"Buffer({i})", iTouristVersion, Data, ref iIndex);
                }

                CheckEndTuple($"TouristsData End", iTouristVersion, Data, ref iIndex);
            }
        }

        private static void CheckStartTuple(string sTupleLocation, int iDataVersion, byte[] Data, ref int iIndex)
        {
            if (iDataVersion >= 1)
            {
                uint iTupleStart = StorageData.ReadUInt32(Data, ref iIndex);
                if (iTupleStart != uiTUPLE_START)
                {
                    throw new Exception($"Tourist Buffer start tuple not found at: {sTupleLocation}");
                }
            }
        }

        private static void CheckEndTuple(string sTupleLocation, int iDataVersion, byte[] Data, ref int iIndex)
        {
            if (iDataVersion >= 1)
            {
                uint iTupleEnd = StorageData.ReadUInt32(Data, ref iIndex);
                if (iTupleEnd != uiTUPLE_END)
                {
                    throw new Exception($"Tourist Buffer end tuple not found at: {sTupleLocation}");
                }
            }
        }

    }
}
