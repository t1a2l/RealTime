// BuildingWorkTimeManager.cs

namespace RealTime.Managers
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using ColossalFramework;
    using RealTime.Config;
    using RealTime.Core;
    using RealTime.CustomAI;
    using RealTime.GameConnection;
    using RealTime.Simulation;
    using RealTime.Utils;

    public static class BuildingWorkTimeManager
    {
        public static SyncDictionary<ushort, WorkTime> BuildingsWorkTime;

        public static List<WorkTimePrefab> BuildingsWorkTimePrefabs;

        public static Dictionary<string, int> HotelNamesList;

        private static readonly string[] CarParkingBuildings = ["parking", "garage", "car park", "Parking", "Car Port", "Garage", "Car Park"];

        private const float MinimumShiftHours = 1f;

        public const int CurrentDefaultVersion = 2;

        // Performance: the result depends only on the prefab (class, AI type, prefab name), except for park gates,
        // which depend on the park area and are checked live. Cached per prefab: 0 = false, 1 = true, 2 = park gate.
        private static readonly PrefabCache ShouldHaveCache = new();

        // Multi-core: check/create/migrate/apply-settings is a read-modify-write sequence on one building's entry.
        // It runs rarely (first sight of a building or one-time migration), so one lock for the whole sequence is cheap
        // and stops two threads from interleaving get -> edit -> set on the same WorkTime.
        internal static readonly object WorkTimeWriteLock = new();

        internal static RealTimeBuildingAI RealTimeBuildingAI { get; set; }

        public struct WorkTime
        {
            public DayOfWeek[] WorkDays;       // e.g. { Monday, Tuesday, Wednesday, Thursday, Friday }
            public WorkShiftTime[] WorkShifts; // variable length, UI enforces a reasonable max

            public bool IsDefault;
            public bool IsPrefab;
            public bool IsGlobal;
            public bool IsLocked;

            public int DefaultVersion;

            public readonly bool ContainsHour(float hour)
            {
                if (WorkShifts == null)
                {
                    return false;
                }

                foreach (var shift in WorkShifts)
                {
                    if (shift.ContainsTime(hour))
                    {
                        return true;
                    }
                }

                return false;
            }

            public readonly bool IsWorkingAt(DateTime dateTime)
            {
                if (WorkDays == null || WorkShifts == null)
                {
                    return false;
                }

                if (Array.IndexOf(WorkDays, dateTime.DayOfWeek) < 0)
                {
                    return false;
                }

                return ContainsHour((float)dateTime.TimeOfDay.TotalHours);
            }

            public readonly int GetShiftIndex(DateTime dateTime)
            {
                if (WorkShifts == null)
                {
                    return -1;
                }

                for (int index = 0; index < WorkShifts.Length; index++)
                {
                    if (WorkShifts[index].ContainsTime((float)dateTime.TimeOfDay.TotalHours))
                    {
                        return index;
                    }
                }

                return -1;
            }
        }

        public struct WorkTimePrefab
        {
            public string InfoName;
            public string BuildingAI;

            public DayOfWeek[] WorkDays;
            public WorkShiftTime[] WorkShifts;
        }

        public struct WorkShiftTime
        {
            public float StartTime;   // e.g. 8.0f
            public float EndTime;     // e.g. 16.0f — if EndTime < StartTime, wraps midnight

            public readonly bool ContainsTime(float time)
            {
                if (StartTime <= EndTime)
                {
                    return time >= StartTime && time < EndTime;
                }

                return time >= StartTime || time < EndTime; // overnight
            }

            public readonly void GetShiftHours(out float startHour, out float endHour)
            {
                startHour = StartTime;
                endHour = EndTime;
            }

            /// <summary>Returns true if this shift has a minimum of 1 hour duration.</summary>
            public readonly bool IsValid
            {
                get
                {
                    if (StartTime < 0f || StartTime >= 24f || EndTime < 0f || EndTime >= 24f)
                    {
                        return false;
                    }

                    if (StartTime == EndTime)
                    {
                        return false;
                    }

                    float duration = EndTime - StartTime;

                    if (duration < 0f)
                    {
                        duration += 24f;
                    }

                    return duration >= MinimumShiftHours;
                }
            }
        }

        public static void Init()
        {
            BuildingsWorkTime = [];
            BuildingsWorkTimePrefabs = [];
            HotelNamesList = GetHotelNames();
        }

        public static void Deinit()
        {
            BuildingsWorkTime = [];
            BuildingsWorkTimePrefabs = [];
            HotelNamesList = GetHotelNames();
        }

        public static Dictionary<string, int> GetHotelNames() => new()
        {
            { "4x4_Tourist Hotel", 108 },
            { "4x4_Tourist Hotel2", 112 },
            { "4x4_Tourist Hotel3", 75 },
            { "4x3_Beach Hotel", 112 },
            { "4x3_Beach Hotel2", 80 },
            { "4x3_Beach Hotel3", 75 },
            { "2x2_Hotel01", 60 },
            { "3x2_Hotel01", 224 },
            { "1x1_Hotel01", 10 },
            { "3x2_Hotel02", 144 },
            { "4x3_winter_hotel01", 80 },
            { "4x3_winter_hotel02", 80 },
            { "PDX11_Hotel_kikyo", 320 },
            { "925095879.Paradise Beach Rental 2x2_Data", 4 },
            { "925091428.Paradise Beach Rental 1x2_Data", 4 },
            { "925090029.Paradise Beach Rental 2x3_Data", 2 },
            { "548728769.Breakwater Hotel_Data", 46 },
            { "542485582.Century Hotel_Data", 32 },
            { "3228401893.Winter 4x4L1CT C-Hotel Cinema_Data", 75 },
            { "3223997164.Winter 3x4 L2CT Swedavia Hotel_Data", 80 },
            { "3224669875.Winter 3x4 L2CT MarriottGameStop_Data", 80 },
            { "3224669875.Winter 3x4 L2CT Clarion Hotel_Data", 80 },
            { "622253956.Apex Hotel_Data", 324 },
            { "878187357.Blue Skies Holiday Inn_Data", 160 },
            { "2071136289.Monaco Beach Hotel L2 4x4_Data", 112 },
            { "2905863202.Aparthotel Ortop, Cuba_Data", 130 },
            { "879681170.Skyline Hotel_Data", 80 },
            { "554199404.Yggdrasil_Data", 300 },
            { "974500802.Holden Hotel 5 Star_Data", 132 },
            { "974501653.Holden Capital Hotel_Data", 132 },
            { "3273240208.The Earl Hotel_Data", 190 },
            { "646955796.Obsidian_Data", 190 },
            { "548489294.Crescent_Data", 290 },
            { "1563919076.Tokyo-INN_Data", 80 },
            { "2810293251.Sanford Hotel Lowrise_Data", 42 },
            { "2908925316.Executive Hotel CDE Paraguay_Data", 24 },
            { "3043923218.Hotel Europe (After Dark DLC)_Data", 48 },
            { "3047106252.Black Eagle Hotel (After Dark)_Data", 30 },
            { "3044294296.The Court Hotel (After Dark DLC)_Data", 16 },
            { "3045979344.The Ship Inn (After Dark DLC)_Data", 16 }
        };

        public static int GetIndex(string infoName, string buildingAIstr)
        {
            string defaultBuildingAIstr = "";
            if (buildingAIstr == "ExtendedBankOfficeAI")
            {
                defaultBuildingAIstr = "BankOfficeAI";
            }
            else if (buildingAIstr == "BankOfficeAI")
            {
                defaultBuildingAIstr = "ExtendedBankOfficeAI";
            }
            else if (buildingAIstr == "ExtendedPostOfficeAI")
            {
                defaultBuildingAIstr = "PostOfficeAI";
            }
            else if (buildingAIstr == "PostOfficeAI")
            {
                defaultBuildingAIstr = "ExtendedPostOfficeAI";
            }
            int index = BuildingsWorkTimePrefabs.FindIndex(item => item.InfoName == infoName &&
            defaultBuildingAIstr != "" ? item.BuildingAI == buildingAIstr || item.BuildingAI == defaultBuildingAIstr : item.BuildingAI == buildingAIstr);
            return index;
        }

        public static bool PrefabExist(BuildingInfo buildingInfo)
        {
            string BuildingAIstr = buildingInfo.GetAI().GetType().Name;
            int index = GetIndex(buildingInfo.name, BuildingAIstr);
            return index != -1;
        }

        public static WorkTimePrefab GetPrefab(BuildingInfo buildingInfo)
        {
            string BuildingAIstr = buildingInfo.GetAI().GetType().Name;
            int index = GetIndex(buildingInfo.name, BuildingAIstr);
            return index != -1 ? BuildingsWorkTimePrefabs[index] : default;
        }

        public static void SetPrefab(WorkTimePrefab workTimePrefab)
        {
            int index = GetIndex(workTimePrefab.InfoName, workTimePrefab.BuildingAI);
            if (index != -1)
            {
                BuildingsWorkTimePrefabs[index] = workTimePrefab;
            }
        }

        public static void CreatePrefab(WorkTimePrefab workTimePrefab)
        {
            int index = GetIndex(workTimePrefab.InfoName, workTimePrefab.BuildingAI);
            if (index == -1)
            {
                BuildingsWorkTimePrefabs.Add(workTimePrefab);
            }
        }

        public static void RemovePrefab(WorkTimePrefab workTimePrefab)
        {
            int index = BuildingsWorkTimePrefabs.FindIndex(item => item.InfoName == workTimePrefab.InfoName && item.BuildingAI == workTimePrefab.BuildingAI);
            if (index != -1)
            {
                BuildingsWorkTimePrefabs.RemoveAt(index);
            }
        }

        public static WorkTime CreateBuildingWorkTime(ushort buildingID, BuildingInfo buildingInfo)
        {
            var workTime = GetDefaultBuildingWorkTime(buildingID, buildingInfo);

            // Atomic: if another thread created the entry first, use that one.
            return BuildingsWorkTime.GetOrAdd(buildingID, workTime);
        }

        public static bool ShouldHaveBuildingWorkTime(ushort buildingID)
        {
            var info = Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID].Info;

            if (info == null)
            {
                return false;
            }

            if (!ShouldHaveCache.TryGet(info, out byte cached))
            {
                cached = ShouldHaveBuildingWorkTimePrefab(buildingID);
                ShouldHaveCache.Set(info, cached);
            }

            if (cached != 2)
            {
                return cached == 1;
            }

            var DistrictInstance = Singleton<DistrictManager>.instance;
            byte parkId = DistrictInstance.GetPark(Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID].m_position);
            return parkId != 0 && DistrictInstance.m_parks.m_buffer[parkId].IsPark && DistrictInstance.m_parks.m_buffer[parkId].m_mainGate == buildingID;
        }

        // The original checks (unchanged order), returning 2 for park gates instead of checking the park.
        private static byte ShouldHaveBuildingWorkTimePrefab(ushort buildingID)
        {
            var building = Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID];

            if (building.Info == null)
            {
                return 0;
            }

            var ai = building.Info.GetAI();

            if(ai == null)
            {
                return 0;
            }

            if (ai is ParkGateAI)
            {
                return 2;
            }

            return ShouldHaveBuildingWorkTimeRest(buildingID, building, ai) ? (byte)1 : (byte)0;
        }

        // Prefab-only (checked for the per-prefab cache): every check here reads building.Info only – AI type, class,
        // level, prefab name. IsCimCareBuilding and IsAreaResidentalBuilding take buildingID but only look at
        // m_buildings[id].Info.m_buildingAI's type, so the answer is the same for every building of the prefab.
        // Anything that depends on the building's state, parent or area (park gates) is returned as 2 and checked live.
        private static bool ShouldHaveBuildingWorkTimeRest(ushort buildingID, Building building, PrefabAI ai)
        {
            if (ai is DecorationBuildingAI || ai is OutsideConnectionAI || ai is WaterJunctionAI || ai is CableCarPylonAI ||
                ai is IntersectionAI || ai is MonorailPylonAI || ai is PowerPoleAI || ai is WildlifeSpawnPointAI || ai is TsunamiBuoyAI ||
                ai is RadioMastAI || ai is FirewatchTowerAI || ai is EarthquakeSensorAI || ai is DummyBuildingAI || ai is PowerLineAI ||
                ai is AirportGateAI || ai is AirportCargoGateAI)
            {
                return false;
            }

            if (ai is BuildingAI && building.Info.name.Contains("Pillar"))
            {
                return false;
            }

            var service = building.Info.m_class.m_service;
            var level = building.Info.m_class.m_level;

            bool IsCarPark = CarParkingBuildings.Any(s => building.Info.name.Contains(s));

            if (IsCarPark)
            {
                return false;
            }

            switch (service)
            {
                case ItemClass.Service.Residential:
                case ItemClass.Service.HealthCare when level >= ItemClass.Level.Level4 && BuildingManagerConnection.IsCimCareBuilding(buildingID):
                case ItemClass.Service.PlayerEducation when BuildingManagerConnection.IsAreaResidentalBuilding(buildingID):
                case ItemClass.Service.PlayerIndustry when BuildingManagerConnection.IsAreaResidentalBuilding(buildingID):
                case ItemClass.Service.Water when building.Info.m_buildingAI is WaterFacilityAI waterFacilityAI && !waterFacilityAI.RequireRoadAccess():
                case ItemClass.Service.Electricity when building.Info.m_buildingAI is PowerPlantAI powerPlantAI && !powerPlantAI.RequireRoadAccess():
                    return false;
            }

            return true;
        }

        public static WorkTime GetDefaultBuildingWorkTime(ushort buildingID, BuildingInfo buildingInfo)
        {
            var service = buildingInfo.m_class.m_service;
            var subService = buildingInfo.m_class.m_subService;
            var level = buildingInfo.m_class.m_level;
            var ai = buildingInfo.m_buildingAI;

            if (BuildingManagerConnection.IsHotel(buildingID) || BuildingManagerConnection.IsWarehouseBuilding(buildingID) || BuildingManagerConnection.IsUniqueFactoryBuilding(buildingID))
            {
                return ShiftCountToWorkTime(buildingID, buildingInfo, 3);
            }
            else if (BuildingManagerConnection.IsAreaMainBuilding(buildingID))
            {
                if (ai is ParkGateAI)
                {
                    int shiftCount = BuildingManagerConnection.IsPolicyActive(buildingID, DistrictPolicies.Policies.NightTours) ? 3 : 1;
                    return ShiftCountToWorkTime(buildingID, buildingInfo, shiftCount);
                }
                return ShiftCountToWorkTime(buildingID, buildingInfo, 3);
            }
            else if (subService == ItemClass.SubService.PlayerIndustryFarming || subService == ItemClass.SubService.PlayerIndustryForestry)
            {
                int shiftCount = BuildingManagerConnection.IsPolicyActive(buildingID, DistrictPolicies.Policies.AdvancedAutomation) ? 3 : 1;
                return ShiftCountToWorkTime(buildingID, buildingInfo, shiftCount);
            }
            else if (BuildingManagerConnection.IsRecreationalCareBuilding(buildingID))
            {
                return ShiftCountToWorkTime(buildingID, buildingInfo, 2);
            }
            else if (service == ItemClass.Service.Commercial && subService == ItemClass.SubService.CommercialLeisure && BuildingManagerConnection.IsPolicyActive(buildingID, DistrictPolicies.Policies.NoLoudNoises))
            {
                int shiftCount = ShouldOccur(RealTimeMod.configProvider.Configuration.OpenCommercialSecondShiftQuota) ? 2 : 1;
                return ShiftCountToWorkTime(buildingID, buildingInfo, shiftCount);
            }

            if (CarParkingBuildings.Any(s => buildingInfo.name.Contains(s)))
            {
                return ShiftCountToWorkTime(buildingID, buildingInfo, 3);
            }

            switch (service)
            {
                case ItemClass.Service.Office:
                case ItemClass.Service.Education when level == ItemClass.Level.Level1 || level == ItemClass.Level.Level2:
                case ItemClass.Service.Industrial when subService == ItemClass.SubService.IndustrialForestry || subService == ItemClass.SubService.IndustrialFarming:
                case ItemClass.Service.PoliceDepartment when subService == ItemClass.SubService.PoliceDepartmentBank:
                case ItemClass.Service.PublicTransport when subService == ItemClass.SubService.PublicTransportPost:
                    return ShiftCountToWorkTime(buildingID, buildingInfo, 1);

                case ItemClass.Service.Beautification:
                case ItemClass.Service.Monument:
                case ItemClass.Service.Citizen:
                case ItemClass.Service.Museums:
                case ItemClass.Service.VarsitySports:
                case ItemClass.Service.PlayerEducation:
                case ItemClass.Service.Education when level == ItemClass.Level.Level3:
                case ItemClass.Service.Commercial when ShouldOccur(RealTimeMod.configProvider.Configuration.OpenCommercialSecondShiftQuota):
                case ItemClass.Service.HealthCare when ai is SaunaAI:
                case ItemClass.Service.Fishing when level == ItemClass.Level.Level1 && ai is MarketAI:
                    return ShiftCountToWorkTime(buildingID, buildingInfo, 2);

                case ItemClass.Service.Industrial:
                case ItemClass.Service.Tourism:
                case ItemClass.Service.Electricity:
                case ItemClass.Service.Water:
                case ItemClass.Service.HealthCare when level <= ItemClass.Level.Level3:
                case ItemClass.Service.PoliceDepartment when subService != ItemClass.SubService.PoliceDepartmentBank:
                case ItemClass.Service.FireDepartment:
                case ItemClass.Service.PublicTransport when subService != ItemClass.SubService.PublicTransportPost:
                case ItemClass.Service.Disaster:
                case ItemClass.Service.Natural:
                case ItemClass.Service.Garbage:
                case ItemClass.Service.Road:
                case ItemClass.Service.Hotel:
                case ItemClass.Service.Race:
                case ItemClass.Service.ServicePoint:
                case ItemClass.Service.Commercial when subService == ItemClass.SubService.CommercialLow && ShouldOccur(RealTimeMod.configProvider.Configuration.OpenLowCommercialAtNightQuota):
                    return ShiftCountToWorkTime(buildingID, buildingInfo, 3);

                default:
                    return ShiftCountToWorkTime(buildingID, buildingInfo, 1);
            }
        }

        public static bool BuildingWorkTimeExist(ushort buildingID) => BuildingsWorkTime.ContainsKey(buildingID);

        public static WorkTime GetBuildingWorkTime(ushort buildingID) => BuildingsWorkTime.TryGetValue(buildingID, out var workTime) ? workTime : default;

        // Atomic: never re-adds an entry that was removed in between (building released).
        public static void SetBuildingWorkTime(ushort buildingID, WorkTime workTime)
        {
            if (BuildingsWorkTime.TryUpdate(buildingID, workTime))
            {
                SimulationHandler.EventManager?.RequestRevalidation(buildingID);
            }
        }

        public static void RemoveBuildingWorkTime(ushort buildingID) => BuildingsWorkTime.Remove(buildingID);

        public static WorkTime ShiftCountToWorkTime(ushort buildingID, BuildingInfo buildingInfo, int shiftCount)
        {
            var service = buildingInfo.m_class.m_service;
            var subService = buildingInfo.m_class.m_subService;
            var level = buildingInfo.m_class.m_level;

            bool openOnWeekends = IsBuildingWorkingOnWeekend(buildingID, service, subService);
            bool extendedShift = HasExtendedFirstWorkShift(service, subService);
            bool continuousShift = HasContinuousWorkShift(service, subService, level, extendedShift);

            DayOfWeek[] days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

            if (openOnWeekends || !RealTimeMod.configProvider.Configuration.IsWeekendEnabled)
            {
                days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
            }

            WorkShiftTime[] shifts;

            if (shiftCount == 1)
            {
                if (continuousShift)
                {
                    shifts =
                    [
                        new WorkShiftTime { StartTime = 8f, EndTime = 20f }
                    ];
                }
                else
                {
                    if (service == ItemClass.Service.Education)
                    {
                        float startTime = RealTimeMod.configProvider.Configuration.SchoolBegin - 1;
                        shifts =
                        [
                            new WorkShiftTime { StartTime = startTime, EndTime = 16f }
                        ];
                    }
                    else
                    {
                        shifts =
                        [
                            new WorkShiftTime { StartTime = extendedShift ? 7f : 8f, EndTime = 16f }
                        ];
                    }
                }
            }
            else if (shiftCount == 2)
            {
                if(continuousShift)
                {
                    shifts =
                    [
                        new WorkShiftTime { StartTime = 8f, EndTime = 20f },
                        new WorkShiftTime { StartTime = 20f, EndTime = 8f }
                    ];
                }
                else
                {
                    if (service == ItemClass.Service.Education || service == ItemClass.Service.PlayerEducation)
                    {
                        float startTime = RealTimeMod.configProvider.Configuration.SchoolBegin - 1;
                        shifts =
                        [
                            new WorkShiftTime { StartTime = startTime, EndTime = 16f },
                            new WorkShiftTime { StartTime = 16f, EndTime = 23f }
                        ];
                        
                    }
                    else
                    {
                        // was one shift by mistake
                        shifts =
                        [
                            new WorkShiftTime { StartTime = extendedShift ? 7f : 8f, EndTime = 16f },
                            new WorkShiftTime { StartTime = 16f, EndTime = 0f }
                        ];
                    } 
                }
            }
            else // shiftCount == 3
            {
                shifts =
                [
                    new WorkShiftTime { StartTime = 8f, EndTime = 16f },
                    new WorkShiftTime { StartTime = 16f, EndTime = 0f },
                    new WorkShiftTime { StartTime = 0f, EndTime = 8f  }
                ];
            }

            return new WorkTime
            {
                WorkDays = days,
                WorkShifts = shifts,
                IsDefault = true,
                IsPrefab = false,
                IsGlobal = false,
                IsLocked = false,
                DefaultVersion = CurrentDefaultVersion
            };
        }

        public static WorkTime LegacyToWorkTime(WorkTime workTime, bool openOnWeekends, bool extendedShift, bool continuousShift, int shiftCount)
        {
            workTime.WorkDays = GetWorkDays(openOnWeekends);
            workTime.WorkShifts = GetShifts(extendedShift, continuousShift, shiftCount);

            return workTime;
        }

        public static WorkTimePrefab LegacyToWorkTimePrefab(WorkTimePrefab workTime, bool openOnWeekends, bool extendedShift, bool continuousShift, int shiftCount)
        {
            workTime.WorkDays = GetWorkDays(openOnWeekends);
            workTime.WorkShifts = GetShifts(extendedShift, continuousShift, shiftCount);

            return workTime;
        }

        public static DayOfWeek[] GetWorkDays(bool openOnWeekends)
        {
            DayOfWeek[] days;
            if (openOnWeekends || !RealTimeMod.configProvider.Configuration.IsWeekendEnabled)
            {
                days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
            }
            else
            {
                days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
            }

            return days;
        }

        public static WorkShiftTime[] GetShifts(bool extendedShift, bool continuousShift, int shiftCount)
        {
            WorkShiftTime[] shifts;

            if (shiftCount == 1)
            {
                shifts = continuousShift ? [new WorkShiftTime { StartTime = 8f, EndTime = 20f }] : [new WorkShiftTime { StartTime = extendedShift ? 7f : 8f, EndTime = 16f }];
            }
            else if (shiftCount == 2)
            {
                shifts = continuousShift ? [new WorkShiftTime { StartTime = 8f, EndTime = 20f }, new WorkShiftTime { StartTime = 20f, EndTime = 8f }] :
                    [new WorkShiftTime { StartTime = extendedShift ? 7f : 8f, EndTime = 16f }, new WorkShiftTime { StartTime = 16f, EndTime = 23f }];
            }
            else // shiftCount == 3
            {
                shifts =
                [
                    new WorkShiftTime { StartTime = 8f,  EndTime = 16f },
                    new WorkShiftTime { StartTime = 16f, EndTime = 0f },
                    new WorkShiftTime { StartTime = 0f,  EndTime = 8f  }
                ];
            }

            return shifts;
        }

        public static bool IsBuildingWorkingOnWeekend(ushort buildingID, ItemClass.Service service, ItemClass.SubService subService)
        {
            if (BuildingManagerConnection.IsHotel(buildingID) || BuildingManagerConnection.IsAreaMainBuilding(buildingID)
                || BuildingManagerConnection.IsWarehouseBuilding(buildingID) || BuildingManagerConnection.IsUniqueFactoryBuilding(buildingID))
            {
                return true;
            }

            switch (subService)
            {
                case ItemClass.SubService.CommercialTourist:
                case ItemClass.SubService.CommercialLeisure:
                    return true;
            }

            switch (service)
            {
                case ItemClass.Service.PlayerIndustry:
                case ItemClass.Service.Industrial:
                case ItemClass.Service.Tourism:
                case ItemClass.Service.Electricity:
                case ItemClass.Service.Water:
                case ItemClass.Service.Beautification:
                case ItemClass.Service.HealthCare:
                case ItemClass.Service.PoliceDepartment when subService != ItemClass.SubService.PoliceDepartmentBank:
                case ItemClass.Service.FireDepartment:
                case ItemClass.Service.PublicTransport when subService != ItemClass.SubService.PublicTransportPost:
                case ItemClass.Service.Disaster:
                case ItemClass.Service.Monument:
                case ItemClass.Service.Garbage:
                case ItemClass.Service.Road:
                case ItemClass.Service.Museums:
                case ItemClass.Service.VarsitySports:
                case ItemClass.Service.Fishing:
                case ItemClass.Service.ServicePoint:
                case ItemClass.Service.Hotel:
                case ItemClass.Service.Race:
                case ItemClass.Service.Commercial when ShouldOccur(RealTimeMod.configProvider.Configuration.OpenCommercialAtWeekendsQuota):
                    return true;

                default:
                    return false;
            }
        }

        public static bool AllowCustomizeOperationHours(ushort buildingID)
        {
            var building = Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID];
            var buildingAI = building.Info.m_buildingAI;
            var service = building.Info.GetService();
            var sub_service = building.Info.GetSubService();
            var DistrictInstance = Singleton<DistrictManager>.instance;

            if(BuildingManagerConnection.IsAreaResidentalBuilding(buildingID))
            {
                return false;
            }

            if(buildingAI is ParkGateAI)
            {
                byte parkId = DistrictInstance.GetPark(building.m_position);
                return parkId != 0 && DistrictInstance.m_parks.m_buffer[parkId].IsPark && DistrictInstance.m_parks.m_buffer[parkId].m_mainGate == buildingID;
            }

            if (buildingAI is ParkBuildingAI)
            {
                byte parkId = DistrictInstance.GetPark(building.m_position);

                // Standalone building, or inside a non-Parklife area
                // such as a campus or industry park: own settings.
                if (parkId == 0 || !DistrictInstance.m_parks.m_buffer[parkId].IsPark)
                {
                    return true;
                }

                // Inside a Parklife park: inherit the main gate's settings.
                return false;
            }

            // isAllowedEventBuilding was added to allow customation to event buildings
            bool IsAllowedZonedCommercial = buildingAI is CommercialBuildingAI && service == ItemClass.Service.Commercial && !BuildingManagerConnection.IsHotel(buildingID);
            bool IsAllowedZonedGeneral = buildingAI is IndustrialBuildingAI || buildingAI is IndustrialExtractorAI || buildingAI is OfficeBuildingAI;
            bool isAllowedCityService = buildingAI is BankOfficeAI || buildingAI is PostOfficeAI || buildingAI is SaunaAI || buildingAI is TourBuildingAI || buildingAI is MonumentAI || buildingAI is MarketAI || buildingAI is LibraryAI;
            bool isAllowedParkBuilding = buildingAI is ParkBuildingAI && (DistrictInstance.GetPark(building.m_position) == 0 || service == ItemClass.Service.Monument) && !CarParkingBuildings.Any(s => building.Info.name.Contains(s));
            bool isAllowedIndustriesBuilding = buildingAI is ExtractingFacilityAI || buildingAI is ProcessingFacilityAI || buildingAI is UniqueFactoryAI || buildingAI is WarehouseAI || buildingAI is WarehouseStationAI || buildingAI is AuxiliaryBuildingAI;
            bool isAllowedEventBuilding = buildingAI.SupportEvents(EventManager.EventType.Football | EventManager.EventType.Concert | EventManager.EventType.RocketLaunch, (EventManager.EventGroup)(-1));
            bool isPark = buildingAI is ParkAI && !CarParkingBuildings.Any(s => building.Info.name.Contains(s));
            return IsAllowedZonedCommercial || IsAllowedZonedGeneral || isAllowedCityService || isAllowedParkBuilding || isPark || isAllowedIndustriesBuilding || isAllowedEventBuilding;
        }

        public static void MigrateLegacyBuildingWorkTimeDefaults(ushort buildingID, BuildingInfo buildingInfo)
        {
            var workTime = GetDefaultBuildingWorkTime(buildingID, buildingInfo);

            workTime.IsDefault = true;
            workTime.DefaultVersion = CurrentDefaultVersion;

            SetBuildingWorkTime(buildingID, workTime);
        }

        public static void BuildingWorkTimeCheck(ushort buildingID, BuildingInfo buildingInfo)
        {
            lock (WorkTimeWriteLock)
            {
                BuildingWorkTimeCheckLocked(buildingID, buildingInfo);
            }
        }

        private static void BuildingWorkTimeCheckLocked(ushort buildingID, BuildingInfo buildingInfo)
        {
            if (BuildingWorkTimeExist(buildingID))
            {
                if (!ShouldHaveBuildingWorkTime(buildingID))
                {
                    RemoveBuildingWorkTime(buildingID);
                }
                else
                {
                    var workTime = GetBuildingWorkTime(buildingID);

                    if (!workTime.IsDefault)
                    {
                        return;
                    }

                    if (workTime.DefaultVersion >= CurrentDefaultVersion)
                    {
                        return;
                    }

                    // Legacy default schedule: migrate once.
                    MigrateLegacyBuildingWorkTimeDefaults(buildingID, buildingInfo);
                    return;
                }
            }

            if (!ShouldHaveBuildingWorkTime(buildingID))
            {
                return;
            }

            CreateBuildingWorkTime(buildingID, buildingInfo);

            if (PrefabExist(buildingInfo))
            {
                var buildignPrefab = GetPrefab(buildingInfo);
                UpdateBuildingSettings.SetBuildingToPrefab(buildingID, buildignPrefab);
            }
            else if (BuildingWorkTimeGlobalConfig.Config.GlobalSettingsExist(buildingInfo))
            {
                var buildignGlobal = BuildingWorkTimeGlobalConfig.Config.GetGlobalSettings(buildingInfo);
                UpdateBuildingSettings.SetBuildingToGlobal(buildingID, buildignGlobal);
            }
            else
            {
                RealTimeBuildingAI?.UpdateBuildingWorkTimeByPolicy(buildingID);
            }
        }

        private static bool ShouldOccur(uint probability) => SimulationManager.instance.m_randomizer.Int32(100u) < probability;

        private static bool HasExtendedFirstWorkShift(ItemClass.Service service, ItemClass.SubService subService)
        {
            switch (service)
            {
                case ItemClass.Service.Commercial when ShouldOccur(50):
                case ItemClass.Service.Beautification:
                case ItemClass.Service.Education:
                case ItemClass.Service.PlayerIndustry:
                case ItemClass.Service.PlayerEducation:
                case ItemClass.Service.Fishing:
                case ItemClass.Service.Industrial
                    when subService == ItemClass.SubService.IndustrialFarming || subService == ItemClass.SubService.IndustrialForestry:
                    return true;

                default:
                    return false;
            }
        }

        private static bool HasContinuousWorkShift(ItemClass.Service service, ItemClass.SubService subService, ItemClass.Level level, bool extendedWorkShift)
        {
            switch (subService)
            {
                case ItemClass.SubService.CommercialLow when !extendedWorkShift && ShouldOccur(50):
                    return true;
            }

            switch (service)
            {
                case ItemClass.Service.HealthCare when level <= ItemClass.Level.Level3:
                case ItemClass.Service.PoliceDepartment when subService != ItemClass.SubService.PoliceDepartmentBank:
                case ItemClass.Service.FireDepartment:
                case ItemClass.Service.Disaster:
                    return true;

                default:
                    return false;
            }
        }
    }

}
