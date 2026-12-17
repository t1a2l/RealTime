namespace RealTime.Serializer
{
    using System;
    using System.IO;
    using ColossalFramework;
    using ICities;
    using RealTime.CustomAI;
    using RealTime.Managers;
    using UnityEngine;

    public class CitizenScheduleSerializer
    {
        private const ushort iCITIZEN_SCHEDULE_DATA_VERSION = 10;

        private const uint uiTUPLE_START = 0xFEFEFEFE;
        private const uint uiTUPLE_END = 0xFAFAFAFA;

        private const string HeaderDataId = "RealTime.CitizenSchedule.Header";
        private const string ChunkDataIdPrefix = "RealTime.CitizenSchedule.";

        private const int CitizensPerChunk = 5000;

        internal static CitizenSchedule[] residentSchedules;

        internal static RealTimeResidentAI<ResidentAI, Citizen> RealTimeResidentAI { get; set; }

        public static void SaveData(ISerializableData serializableData)
        {
            Debug.Log("RealTime CitizenSchedule OnSaveData - Start");

            if (serializableData == null)
            {
                Debug.LogError("RealTime CitizenSchedule OnSaveData failed: serializableData is null.");
                return;
            }

            if (RealTimeResidentAI == null)
            {
                Debug.LogError("RealTime CitizenSchedule OnSaveData failed: RealTimeResidentAI is null.");
                return;
            }

            var citizenMgr = Singleton<CitizenManager>.instance;
            if (citizenMgr == null)
            {
                Debug.LogError("RealTime CitizenSchedule OnSaveData failed: CitizenManager is null.");
                return;
            }

            var schedules = RealTimeResidentAI.GetResidentSchedules();
            var citizens = citizenMgr.m_citizens.m_buffer;

            if (schedules.Length < citizens.Length)
            {
                Debug.LogError($"RealTime CitizenSchedule OnSaveData failed: residentSchedules.Length={schedules.Length}, citizens.Length={citizens.Length}");
                return;
            }

            int totalSavedCount = 0;
            int chunkCount = 0;

            var chunkData = new FastList<byte>();
            int chunkRecordCount = 0;

            WriteChunkHeader(chunkData, 0); // placeholder record count

            for (uint citizenId = 0; citizenId < citizens.Length; citizenId++)
            {
                var flags = citizens[citizenId].m_flags;
                if ((flags & Citizen.Flags.Created) == 0 || (flags & Citizen.Flags.DummyTraffic) != 0)
                {
                    continue;
                }

                ref var schedule = ref schedules[citizenId];

                WriteCitizenSchedule(chunkData, citizenId, ref schedule);

                chunkRecordCount++;
                totalSavedCount++;

                if (chunkRecordCount >= CitizensPerChunk)
                {
                    UpdateChunkRecordCount(chunkData, chunkRecordCount);
                    serializableData.SaveData(GetChunkDataId(chunkCount), chunkData.ToArray());

                    Debug.Log($"RealTime CitizenSchedule saved chunk {chunkCount}, records={chunkRecordCount}, bytes={chunkData.m_size}");

                    chunkCount++;

                    chunkData = new FastList<byte>();
                    chunkRecordCount = 0;
                    WriteChunkHeader(chunkData, 0);
                }
            }

            if (chunkRecordCount > 0)
            {
                UpdateChunkRecordCount(chunkData, chunkRecordCount);
                serializableData.SaveData(GetChunkDataId(chunkCount), chunkData.ToArray());

                Debug.Log($"RealTime CitizenSchedule saved chunk {chunkCount}, records={chunkRecordCount}, bytes={chunkData.m_size}");

                chunkCount++;
            }

            SaveMainHeader(serializableData, chunkCount);

            Debug.Log($"RealTime CitizenSchedule OnSaveData - End. totalSavedCount={totalSavedCount}, totalChunks={chunkCount}");
        }

        public static void LoadData(ISerializableData serializableData)
        {
            if (serializableData == null)
            {
                Debug.LogError("RealTime CitizenSchedule OnLoadData failed: serializableData is null.");
                return;
            }

            var citizenMgr = Singleton<CitizenManager>.instance;
            if (citizenMgr == null)
            {
                Debug.LogError("RealTime CitizenSchedule OnLoadData failed: CitizenManager is null.");
                return;
            }

            residentSchedules = new CitizenSchedule[citizenMgr.m_citizens.m_size];

            byte[] headerBytes = serializableData.LoadData(HeaderDataId);
            if (headerBytes == null || headerBytes.Length == 0)
            {
                Debug.Log("RealTime CitizenSchedule OnLoadData: no chunked header found.");
                return;
            }

            int headerIndex = 0;
            ushort version = StorageData.ReadUInt16(headerBytes, ref headerIndex);
            int chunkCount = StorageData.ReadInt32(headerBytes, ref headerIndex);

            Debug.Log($"RealTime CitizenSchedule OnLoadData: version={version}, chunkCount={chunkCount}");

            var citizens = citizenMgr.m_citizens.m_buffer;

            for (int chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
            {
                byte[] chunkBytes = serializableData.LoadData(GetChunkDataId(chunkIndex));
                if (chunkBytes == null || chunkBytes.Length == 0)
                {
                    Debug.LogWarning($"RealTime CitizenSchedule missing chunk {chunkIndex}");
                    continue;
                }

                int index = 0;
                int chunkVersion = StorageData.ReadUInt16(chunkBytes, ref index);
                int recordCount = StorageData.ReadInt32(chunkBytes, ref index);

                Debug.Log($"RealTime CitizenSchedule loading chunk {chunkIndex}, recordCount={recordCount}, bytes={chunkBytes.Length}");

                for (int i = 0; i < recordCount; ++i)
                {
                    CheckStartTuple($"Chunk({chunkIndex}) Buffer({i})", chunkVersion, chunkBytes, ref index);

                    uint citizenId = StorageData.ReadUInt32(chunkBytes, ref index);
                    if (citizenId >= residentSchedules.Length)
                    {
                        throw new InvalidDataException($"Citizen id {citizenId} is outside resident schedule buffer.");
                    }

                    var schedule = residentSchedules[citizenId];

                    schedule.CurrentState = (ResidentState)StorageData.ReadInt32(chunkBytes, ref index);

                    if (chunkVersion >= 7)
                    {
                        schedule.CurrentMealType = (MealType)StorageData.ReadInt32(chunkBytes, ref index);
                    }

                    schedule.Hint = (ScheduleHint)StorageData.ReadInt32(chunkBytes, ref index);
                    schedule.EventBuilding = StorageData.ReadUInt16(chunkBytes, ref index);

                    schedule.WorkStatus = (WorkStatus)StorageData.ReadInt32(chunkBytes, ref index);
                    schedule.SchoolStatus = (SchoolStatus)StorageData.ReadInt32(chunkBytes, ref index);

                    if (chunkVersion < 8)
                    {
                        // Legacy field: present in version 7 and earlier saves,
                        // but no longer written by the version 8 writer.
                        StorageData.ReadInt32(chunkBytes, ref index);
                    }

                    schedule.VacationDaysLeft = StorageData.ReadByte(chunkBytes, ref index);

                    if (chunkVersion >= 4 && chunkVersion < 9)
                    {
                        _ = StorageData.ReadByte(chunkBytes, ref index);
                    }

                    if (chunkVersion >= 8)
                    {
                        schedule.TriedNightVisit = StorageData.ReadBool(chunkBytes, ref index);
                    }

                    schedule.WorkBuilding = StorageData.ReadUInt16(chunkBytes, ref index);
                    schedule.SchoolBuilding = StorageData.ReadUInt16(chunkBytes, ref index);
                    schedule.DepartureTime = StorageData.ReadDateTime(chunkBytes, ref index);

                    var scheduledState = (ResidentState)StorageData.ReadInt32(chunkBytes, ref index);
                    var lastScheduledState = (ResidentState)StorageData.ReadInt32(chunkBytes, ref index);
                    var scheduledStateTime = StorageData.ReadDateTime(chunkBytes, ref index);

                    var ActiveTravelState = ResidentState.Unknown;
                    if (chunkVersion >= 6)
                    {
                        ActiveTravelState = (ResidentState)StorageData.ReadInt32(chunkBytes, ref index);
                    }

                    var MealsConsumedToday = default(DailyMealFlags);
                    int MealHistoryDay = 0;

                    if (chunkVersion >= 4)
                    {
                        MealsConsumedToday = (DailyMealFlags)StorageData.ReadInt32(chunkBytes, ref index);
                        MealHistoryDay = StorageData.ReadInt32(chunkBytes, ref index);
                    }

                    int SnacksEatenToday = 0;
                    DateTime LastSnackTime = default;

                    if (chunkVersion >= 5)
                    {
                        SnacksEatenToday = StorageData.ReadInt32(chunkBytes, ref index);
                        LastSnackTime = StorageData.ReadDateTime(chunkBytes, ref index);
                    }

                    var scheduledMealType = (MealType)StorageData.ReadInt32(chunkBytes, ref index);
                    var lastScheduledMealType = (MealType)StorageData.ReadInt32(chunkBytes, ref index);

                    DateTime scheduledMealEndTime = default;
                    DateTime lastScheduledMealEndTime = default;
                    if (chunkVersion >= 3)
                    {
                        scheduledMealEndTime = StorageData.ReadDateTime(chunkBytes, ref index);
                        lastScheduledMealEndTime = StorageData.ReadDateTime(chunkBytes, ref index);
                    }

                    float travelTimeToWork = StorageData.ReadFloat(chunkBytes, ref index);
                    float travelTimeToSchool = StorageData.ReadFloat(chunkBytes, ref index);

                    var workShift = (WorkShift)StorageData.ReadInt32(chunkBytes, ref index);
                    float workShiftStartTime = StorageData.ReadFloat(chunkBytes, ref index);
                    float workShiftEndTime = StorageData.ReadFloat(chunkBytes, ref index);

                    int shiftIndex;
                    if (chunkVersion >= 2)
                    {
                        shiftIndex = StorageData.ReadInt32(chunkBytes, ref index);
                    }
                    else
                    {
                        // In version 1, weekend work was stored as a boolean. In version 2, it's determined based on the building.
                        StorageData.ReadBool(chunkBytes, ref index);
                        shiftIndex = -1; // Shift index is not available in version 1
                    }
                        
                    var schoolClass = (SchoolClass)StorageData.ReadInt32(chunkBytes, ref index);
                    float schoolClassStartTime = StorageData.ReadFloat(chunkBytes, ref index);
                    float schoolClassEndTime = StorageData.ReadFloat(chunkBytes, ref index);

                    var LastScheduledVisitType = VisitType.None;
                    if (chunkVersion >= 8)
                    {
                        LastScheduledVisitType = (VisitType)StorageData.ReadInt32(chunkBytes, ref index);
                    }

                    var hobbyType = HobbyType.None;
                    ushort hobbyBuilding = 0;
                    byte hobbyDays = 0;
                    float hobbyStartHour = 0;

                    if (chunkVersion >= 10)
                    {
                        hobbyType = (HobbyType)StorageData.ReadByte(chunkBytes, ref index);
                        hobbyBuilding = StorageData.ReadUInt16(chunkBytes, ref index);
                        hobbyDays = StorageData.ReadByte(chunkBytes, ref index);
                        hobbyStartHour = StorageData.ReadFloat(chunkBytes, ref index);
                    }

                    schedule.UpdateScheduleState(scheduledState, lastScheduledState, scheduledStateTime, lastScheduledMealType, scheduledMealType, lastScheduledMealEndTime, scheduledMealEndTime, ActiveTravelState);
                    schedule.UpdateTravelTimeToWork(travelTimeToWork);
                    schedule.UpdateTravelTimeToSchool(travelTimeToSchool);
                    schedule.UpdateWorkShift(workShift, shiftIndex, workShiftStartTime, workShiftEndTime);
                    schedule.UpdateSchoolClass(schoolClass, schoolClassStartTime, schoolClassEndTime);
                    schedule.UpdateMealData(MealsConsumedToday, MealHistoryDay, SnacksEatenToday, LastSnackTime);
                    schedule.UpdateLastScheduledVisitType(LastScheduledVisitType);
                    schedule.UpdateHobby(hobbyType, hobbyBuilding, hobbyDays, hobbyStartHour);

                    if (schedule.WorkShift == WorkShift.Assigned && citizens[citizenId].m_workBuilding != 0 && shiftIndex != -1)
                    {
                        var workTime = BuildingWorkTimeManager.GetBuildingWorkTime(citizens[citizenId].m_workBuilding);

                        if (workTime.WorkShifts != null && shiftIndex < workTime.WorkShifts.Length)
                        {
                            schedule.UpdateWorkShiftHours(schedule.WorkShift, shiftIndex, citizens[citizenId].m_workBuilding);
                        }
                        else
                        {
                            // shiftIndex is stale — reset it so the citizen gets reassigned properly
                            schedule.UpdateWorkShift(WorkShift.Assigned, -1, schedule.WorkShiftStartTime, schedule.WorkShiftEndTime);
                        }
                    }

                    if (schedule.SchoolClass != SchoolClass.NoSchool)
                    {
                        schedule.UpdateSchoolClassHours(schedule.SchoolClass);
                    }

                    residentSchedules[citizenId] = schedule;

                    CheckEndTuple($"Chunk({chunkIndex}) Buffer({i})", chunkVersion, chunkBytes, ref index);
                }
            }

            RealTimeResidentAI?.ApplyLoadedSchedules(residentSchedules);
        }

        private static void SaveMainHeader(ISerializableData serializableData, int chunkCount)
        {
            var header = new FastList<byte>();
            StorageData.WriteUInt16(iCITIZEN_SCHEDULE_DATA_VERSION, header);
            StorageData.WriteInt32(chunkCount, header);
            serializableData.SaveData(HeaderDataId, header.ToArray());
        }

        private static void WriteChunkHeader(FastList<byte> data, int recordCount)
        {
            StorageData.WriteUInt16(iCITIZEN_SCHEDULE_DATA_VERSION, data);
            StorageData.WriteInt32(recordCount, data);
        }

        private static void UpdateChunkRecordCount(FastList<byte> data, int recordCount)
        {
            byte[] bytes = BitConverter.GetBytes(recordCount);
            Buffer.BlockCopy(bytes, 0, data.m_buffer, 2, 4);
        }

        private static string GetChunkDataId(int chunkIndex) => ChunkDataIdPrefix + chunkIndex;

        private static void WriteCitizenSchedule(FastList<byte> Data, uint citizenId, ref CitizenSchedule schedule)
        {
            StorageData.WriteUInt32(uiTUPLE_START, Data);

            StorageData.WriteUInt32(citizenId, Data);

            StorageData.WriteInt32((int)schedule.CurrentState, Data);
            StorageData.WriteInt32((int)schedule.CurrentMealType, Data);
            StorageData.WriteInt32((int)schedule.Hint, Data);
            StorageData.WriteUInt16(schedule.EventBuilding, Data);

            StorageData.WriteInt32((int)schedule.WorkStatus, Data);
            StorageData.WriteInt32((int)schedule.SchoolStatus, Data);
            StorageData.WriteByte(schedule.VacationDaysLeft, Data);
            StorageData.WriteBool(schedule.TriedNightVisit, Data);

            StorageData.WriteUInt16(schedule.WorkBuilding, Data);
            StorageData.WriteUInt16(schedule.SchoolBuilding, Data);
            StorageData.WriteDateTime(schedule.DepartureTime, Data);

            StorageData.WriteInt32((int)schedule.ScheduledState, Data);
            StorageData.WriteInt32((int)schedule.LastScheduledState, Data);
            StorageData.WriteDateTime(schedule.ScheduledStateTime, Data);
            StorageData.WriteInt32((int)schedule.ActiveTravelState, Data);

            StorageData.WriteInt32((int)schedule.MealsConsumedToday, Data);
            StorageData.WriteInt32(schedule.MealHistoryDay, Data);
            StorageData.WriteInt32(schedule.SnacksEatenToday, Data);
            StorageData.WriteDateTime(schedule.LastSnackTime, Data);
            StorageData.WriteInt32((int)schedule.ScheduledMealType, Data);
            StorageData.WriteInt32((int)schedule.LastScheduledMealType, Data);
            StorageData.WriteDateTime(schedule.ScheduledMealEndTime, Data);
            StorageData.WriteDateTime(schedule.LastScheduledMealEndTime, Data);

            StorageData.WriteFloat(schedule.TravelTimeToWork, Data);
            StorageData.WriteFloat(schedule.TravelTimeToSchool, Data);

            StorageData.WriteInt32((int)schedule.WorkShift, Data);
            StorageData.WriteFloat(schedule.WorkShiftStartTime, Data);
            StorageData.WriteFloat(schedule.WorkShiftEndTime, Data);
            StorageData.WriteInt32(schedule.ShiftIndex, Data);

            StorageData.WriteInt32((int)schedule.SchoolClass, Data);
            StorageData.WriteFloat(schedule.SchoolClassStartTime, Data);
            StorageData.WriteFloat(schedule.SchoolClassEndTime, Data);
            StorageData.WriteInt32((int)schedule.LastScheduledVisitType, Data);

            StorageData.WriteByte((byte)schedule.HobbyType, Data);
            StorageData.WriteUInt16(schedule.HobbyBuilding, Data);
            StorageData.WriteByte(schedule.HobbyDays, Data);
            StorageData.WriteFloat(schedule.HobbyStartHour, Data);

            StorageData.WriteUInt32(uiTUPLE_END, Data);
        }

        private static void CheckStartTuple(string sTupleLocation, int iDataVersion, byte[] Data, ref int iIndex)
        {
            if (iDataVersion >= 1)
            {
                uint iTupleStart = StorageData.ReadUInt32(Data, ref iIndex);
                if (iTupleStart != uiTUPLE_START)
                {
                    throw new Exception($"CitizenSchedule Buffer start tuple not found at: {sTupleLocation}");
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
                    throw new Exception($"CitizenSchedule Buffer end tuple not found at: {sTupleLocation}");
                }
            }
        }
    }
}
