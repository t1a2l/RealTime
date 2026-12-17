// RealTimeBuildingAI.cs

namespace RealTime.CustomAI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using ColossalFramework;
    using ColossalFramework.Math;
    using RealTime.Config;
    using RealTime.GameConnection;
    using RealTime.Managers;
    using RealTime.Simulation;
    using SkyTools.Tools;
    using UnityEngine;
    using static Constants;

    /// <summary>
    /// A class that incorporates the custom logic for the private buildings.
    /// </summary>
    internal sealed class RealTimeBuildingAI : IRealTimeBuildingAI
    {
        private const int ConstructionSpeedPaused = 10880;
        private const int ConstructionSpeedMinimum = 1088;
        private const int StepMask = 0xFF;
        private const int BuildingStepSize = 192;
        private const int ConstructionRestrictionThreshold1 = 100;
        private const int ConstructionRestrictionThreshold2 = 1_000;
        private const int ConstructionRestrictionThreshold3 = 10_000;
        private const int ConstructionRestrictionStep1 = MaximumBuildingsInConstruction / 10;
        private const int ConstructionRestrictionStep2 = MaximumBuildingsInConstruction / 5;
        private const int ConstructionRestrictionScale2 = ConstructionRestrictionThreshold2 / (ConstructionRestrictionStep2 - ConstructionRestrictionStep1);
        private const int ConstructionRestrictionScale3 = ConstructionRestrictionThreshold3 / (MaximumBuildingsInConstruction - ConstructionRestrictionStep2);

        private static readonly string[] CarParkingBuildings = ["parking", "garage", "car park", "Parking", "Car Port", "Garage", "Car Park"];
        private readonly TimeSpan lightStateCheckInterval = TimeSpan.FromSeconds(15);

        private readonly RealTimeConfig config;
        private readonly ITimeInfo timeInfo;
        private readonly IBuildingManagerConnection buildingManager;
        private readonly IToolManagerConnection toolManager;

        private readonly bool[] lightStates;
        private readonly byte[] reachingTroubles;
        private readonly HashSet<ushort>[] buildingsInConstruction;

        private const int MaxBuildingGridIndex = BuildingManager.BUILDINGGRID_RESOLUTION - 1;
        private const int BuildingGridMiddle = BuildingManager.BUILDINGGRID_RESOLUTION / 2;

        private static readonly PrefabCache EntertainmentNameCache = new();

        private int lastProcessedMinute = -1;
        private bool freezeProblemTimers;

        private uint lastConfigConstructionSpeedValue;
        private double constructionSpeedValue;

        private int lightStateCheckFramesInterval;
        private int lightStateCheckCounter;
        private ushort lightCheckStep;

        /// <summary>
        /// Initializes a new instance of the <see cref="RealTimeBuildingAI"/> class.
        /// </summary>
        ///
        /// <param name="config">The configuration to run with.</param>
        /// <param name="timeInfo">The time information source.</param>
        /// <param name="buildingManager">A proxy object that provides a way to call the game-specific methods of the <see cref="BuildingManager"/> class.</param>
        /// <param name="toolManager">A proxy object that provides a way to call the game-specific methods of the <see cref="ToolManager"/> class.</param>
        /// <exception cref="ArgumentNullException">Thrown when any argument is null.</exception>
        public RealTimeBuildingAI(
            RealTimeConfig config,
            ITimeInfo timeInfo,
            IBuildingManagerConnection buildingManager,
            IToolManagerConnection toolManager)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            this.buildingManager = buildingManager ?? throw new ArgumentNullException(nameof(buildingManager));
            this.toolManager = toolManager ?? throw new ArgumentNullException(nameof(toolManager));

            lightStates = new bool[buildingManager.GetMaxBuildingsCount()];
            for (int i = 0; i < lightStates.Length; ++i)
            {
                lightStates[i] = true;
            }

            reachingTroubles = new byte[lightStates.Length];

            // This is to preallocate the hash sets to a large capacity, .NET 3.5 doesn't provide a proper way.
            var preallocated = Enumerable.Range(0, MaximumBuildingsInConstruction * 2).Select(v => (ushort)v).ToList();
            buildingsInConstruction =
            [
                [.. preallocated],
                [.. preallocated],
                [.. preallocated],
                [.. preallocated],
            ];

            for (int i = 0; i < buildingsInConstruction.Length; ++i)
            {
                // Calling Clear() doesn't trim the capacity, we're using this trick for preallocating the hash sets
                buildingsInConstruction[i].Clear();
            }
        }

        /// <summary>
        /// Defines the scope of a policy.
        /// </summary>
        public enum PolicyScope
        {
            City,
            District,
            Park,
        }

        private readonly Dictionary<ushort, byte> policyAreaByBuilding = [];

        /// <summary>
        /// Gets the building construction time taking into account the current day time.
        /// </summary>
        ///
        /// <returns>The building construction time in game-specific units (0..10880).</returns>
        public int GetConstructionTime()
        {
            if ((toolManager.GetCurrentMode() & ItemClass.Availability.AssetEditor) != 0)
            {
                return 0;
            }

            if (config.ConstructionSpeed != lastConfigConstructionSpeedValue)
            {
                lastConfigConstructionSpeedValue = config.ConstructionSpeed;
                double inverted = 101d - lastConfigConstructionSpeedValue;
                constructionSpeedValue = inverted * inverted * inverted / 1_000_000d;
            }

            // This causes the construction to not advance in the night time
            return timeInfo.IsNightTime && config.StopConstructionAtNight
                ? ConstructionSpeedPaused
                : (int)(ConstructionSpeedMinimum * constructionSpeedValue);
        }

        /// <summary>
        /// Determines whether a building can be constructed or upgraded in the specified building zone.
        /// </summary>
        /// <param name="buildingZone">The building zone to check.</param>
        /// <param name="buildingId">The building ID. Can be 0 if we're about to construct a new building.</param>
        /// <returns>
        ///   <c>true</c> if a building can be constructed or upgraded; otherwise, <c>false</c>.
        /// </returns>
        public bool CanBuildOrUpgrade(ItemClass.Service buildingZone, ushort buildingId = 0)
        {
            int index;
            switch (buildingZone)
            {
                case ItemClass.Service.Residential:
                    index = 0;
                    break;

                case ItemClass.Service.Commercial:
                    index = 1;
                    break;

                case ItemClass.Service.Industrial:
                    index = 2;
                    break;

                case ItemClass.Service.Office:
                    index = 3;
                    break;

                default:
                    return true;
            }

            var buildings = buildingsInConstruction[index];
            lock (buildings)
            {
                buildings.RemoveWhere(IsBuildingCompletedOrMissing);

                int allowedCount = GetAllowedConstructingUpradingCount(buildingManager.GeBuildingsCount());
                bool result = buildings.Count < allowedCount;
                if (result && buildingId != 0)
                {
                    buildings.Add(buildingId);
                }

                return result;
            }
        }

        /// <summary>Registers the building with specified <paramref name="buildingId"/> as being constructed or
        /// upgraded.</summary>
        /// <param name="buildingId">The building ID to register.</param>
        /// <param name="buildingZone">The building zone.</param>
        public void RegisterConstructingBuilding(ushort buildingId, ItemClass.Service buildingZone)
        {
            switch (buildingZone)
            {
                case ItemClass.Service.Residential:
                    lock (buildingsInConstruction[0])
                    {
                        buildingsInConstruction[0].Add(buildingId);
                    }
                    return;

                case ItemClass.Service.Commercial:
                    lock (buildingsInConstruction[1])
                    {
                        buildingsInConstruction[1].Add(buildingId);
                    }
                    return;

                case ItemClass.Service.Industrial:
                    lock (buildingsInConstruction[2])
                    {
                        buildingsInConstruction[2].Add(buildingId);
                    }
                    return;

                case ItemClass.Service.Office:
                    lock (buildingsInConstruction[3])
                    {
                        buildingsInConstruction[3].Add(buildingId);
                    }
                    return;
            }
        }

        /// <summary>
        /// Performs the custom processing of the outgoing problem timer.
        /// </summary>
        /// <param name="buildingId">The ID of the building to process.</param>
        /// <param name="outgoingProblemTimer">The previous value of the outgoing problem timer.</param>
        public void ProcessBuildingProblems(ushort buildingId, byte outgoingProblemTimer)
        {
            // We have only few customers at night - that's an intended behavior.
            // To avoid commercial buildings from collapsing due to lack of customers,
            // we force the problem timer to pause at night time.
            // In the daytime, the timer is running slower.
            // ignore closed buildings.
            if (timeInfo.IsNightTime || timeInfo.Now.Minute % ProblemTimersInterval != 0 || freezeProblemTimers || !IsBuildingWorking(buildingId))
            {
                buildingManager.SetOutgoingProblemTimer(buildingId, outgoingProblemTimer);
            }
        }

        /// <summary>
        /// Performs the custom processing of the worker problem timer.
        /// </summary>
        /// <param name="buildingId">The ID of the building to process.</param>
        /// <param name="oldValue">The old value of the worker problem timer.</param>
        public void ProcessWorkerProblems(ushort buildingId, byte oldValue)
        {
            // We force the problem timer to pause at night time.
            // In the daytime, the timer is running slower.
            // ignore closed buildings.
            if (timeInfo.IsNightTime || timeInfo.Now.Minute % ProblemTimersInterval != 0 || freezeProblemTimers || !IsBuildingWorking(buildingId))
            {
                buildingManager.SetWorkersProblemTimer(buildingId, oldValue);
            }
        }

        /// <summary>Initializes the state of the all building lights.</summary>
        public void InitializeLightState()
        {
            for (ushort i = 0; i <= StepMask; i++)
            {
                UpdateLightState(i, updateBuilding: false);
            }
        }

        /// <summary>Re-calculates the duration of a simulation frame.</summary>
        public void UpdateFrameDuration()
        {
            lightStateCheckFramesInterval = (int)(lightStateCheckInterval.TotalHours / timeInfo.HoursPerFrame);
            if (lightStateCheckFramesInterval == 0)
            {
                ++lightStateCheckFramesInterval;
            }
        }

        /// <summary>Notifies this simulation object that a new simulation frame is started.
        /// The buildings will be processed again from the beginning of the list.</summary>
        /// <param name="frameIndex">The simulation frame index to process.</param>
        public void ProcessFrame(uint frameIndex)
        {
            UpdateReachingTroubles(frameIndex & StepMask);
            UpdateLightState();

            if ((frameIndex & StepMask) != 0)
            {
                return;
            }

            int currentMinute = timeInfo.Now.Minute;
            if (lastProcessedMinute != currentMinute)
            {
                lastProcessedMinute = currentMinute;
                freezeProblemTimers = false;
            }
            else
            {
                freezeProblemTimers = true;
            }
        }

        /// <summary>
        /// Determines whether the lights should be switched off in the specified building.
        /// </summary>
        /// <param name="buildingId">The ID of the building to check.</param>
        /// <param name="data">The data of the building to check.</param>
        /// <returns>
        ///   <c>true</c> if the lights should be switched off in the specified building; otherwise, <c>false</c>.
        /// </returns>
        public bool ShouldSwitchBuildingLightsOff(ushort buildingID, ref Building data)
        {
            if(data.Info == null)
            {
                return false;
            }
            var service = data.Info.GetService();
            return ShouldSwitchBuildingLightsOff(buildingID, service);
        }

        /// <summary>
        /// Determines whether the building with the specified ID is an entertainment target.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is an entertainment target; otherwise, <c>false</c>.
        /// </returns>
        public bool IsEntertainmentTarget(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return true;
            }

            // A building still can post outgoing offers while inactive.
            // This is to prevent those offers from being dispatched.
            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active))
            {
                return false;
            }

            // ignore closed buildings
            if (!IsBuildingWorking(buildingId, includeEventWindow: false))
            {
                return false;
            }

            var buildingService = buildingManager.GetBuildingService(buildingId);
            if (buildingService == ItemClass.Service.VarsitySports)
            {
                // Do not visit varsity sport arenas for entertainment when no active events
                return false;
            }
            else if (buildingService == ItemClass.Service.Monument)
            {
                return buildingManager.IsRealUniqueBuilding(buildingId);
            }

            // Performance: the name check depends only on the prefab – computed once per prefab.
            var info = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            if (info != null && EntertainmentNameCache.TryGet(info, out byte cached))
            {
                return cached != 0;
            }

            bool result = IsEntertainmentName(buildingManager.GetBuildingClassName(buildingId));
            if (info != null)
            {
                EntertainmentNameCache.Set(info, result ? (byte)1 : (byte)0);
            }

            return result;
        }

        private static bool IsEntertainmentName(string className)
        {
            if (string.IsNullOrEmpty(className))
            {
                return true;
            }

            for (int i = 0; i < CarParkingBuildings.Length; ++i)
            {
                if (className.IndexOf(CarParkingBuildings[i], 0, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Determines whether the building with the specified ID is a shopping target.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is a shopping target; otherwise, <c>false</c>.
        /// </returns>
        public bool IsShoppingTarget(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return true;
            }

            // A building still can post outgoing offers while inactive.
            // This is to prevent those offers from being dispatched.
            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active))
            {
                return false;
            }

            // ignore closed buildings
            if (!IsBuildingWorking(buildingId, includeEventWindow: false))
            {
                return false;
            }

            var buildingService = buildingManager.GetBuildingService(buildingId);
            if (buildingService == ItemClass.Service.VarsitySports)
            {
                return false;
            }
            else if (buildingService == ItemClass.Service.Monument)
            {
                return buildingManager.IsRealUniqueBuilding(buildingId);
            }
            
            return true;
        }

        /// <summary>
        /// Determines whether the building with the specified ID is allowed to accept garbage services in this time of day.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is allowed to accept garbage services in this time of day; otherwise, <c>false</c>.
        /// </returns>
        public bool IsGarbageHours(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return true;
            }

            // ignore garbage facilities
            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            if (building.Info.GetAI() is LandfillSiteAI)
            {
                return true;
            }

            // A building still can post outgoing offers while inactive.
            // This is to prevent those offers from being dispatched.
            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active))
            {
                return false;
            }

            float currentHour = timeInfo.CurrentHour;

            return buildingManager.GetBuildingService(buildingId) switch
            {
                ItemClass.Service.Residential => !config.EnableTimeRangeGarbageResidential || IsWithinServiceHours(currentHour, config.GarbageResidentialStartHour, config.GarbageResidentialEndHour),
                ItemClass.Service.Commercial => !config.EnableTimeRangeGarbageCommercial || IsWithinServiceHours(currentHour, config.GarbageCommercialStartHour, config.GarbageCommercialEndHour),
                ItemClass.Service.Industrial or ItemClass.Service.PlayerIndustry => !config.EnableTimeRangeGarbageIndustrial || IsWithinServiceHours(currentHour, config.GarbageIndustrialStartHour, config.GarbageIndustrialEndHour),
                ItemClass.Service.Office => !config.EnableTimeRangeGarbageOffice || IsWithinServiceHours(currentHour, config.GarbageOfficeStartHour, config.GarbageOfficeEndHour),
                _ => !config.EnableTimeRangeGarbageOther || IsWithinServiceHours(currentHour, config.GarbageOtherStartHour, config.GarbageOtherEndHour),
            };
        }

        /// <summary>
        /// Determines whether the building with the specified ID is allowed to accept mail services in this time of day.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is allowed to accept mail services in this time of day; otherwise, <c>false</c>.
        /// </returns>
        public bool IsMailHours(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return true;
            }

            // A building still can post outgoing offers while inactive.
            // This is to prevent those offers from being dispatched.
            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active))
            {
                return false;
            }

            // ignore post sorting facility 
            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            if(building.Info.GetAI() is PostOfficeAI postOfficeAI)
            {
                if(postOfficeAI.m_postVanCount == 0 && postOfficeAI.m_postTruckCount > 0)
                {
                    return true;
                }
            }

            float currentHour = timeInfo.CurrentHour;

            return buildingManager.GetBuildingService(buildingId) switch
            {
                ItemClass.Service.Residential => !config.EnableTimeRangeMailResidential || IsWithinServiceHours(currentHour, config.MailResidentialStartHour, config.MailResidentialEndHour),
                ItemClass.Service.Commercial => !config.EnableTimeRangeMailCommercial || IsWithinServiceHours(currentHour, config.MailCommercialStartHour, config.MailCommercialEndHour),
                ItemClass.Service.Industrial or ItemClass.Service.PlayerIndustry => !config.EnableTimeRangeMailIndustrial || IsWithinServiceHours(currentHour, config.MailIndustrialStartHour, config.MailIndustrialEndHour),
                ItemClass.Service.Office => !config.EnableTimeRangeMailOffice || IsWithinServiceHours(currentHour, config.MailOfficeStartHour, config.MailOfficeEndHour),
                _ => !config.EnableTimeRangeMailOther || IsWithinServiceHours(currentHour, config.MailOtherStartHour, config.MailOtherEndHour),
            };
        }

        /// <summary>
        /// Determines whether the park with the specified ID is allowed to accept park maintenance services in this time of day.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the park is allowed to accept park maintenance services in this time of day; otherwise, <c>false</c>.
        /// </returns>
        public bool IsParkMaintenanceHours(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return true;
            }

            // A building still can post outgoing offers while inactive.
            // This is to prevent those offers from being dispatched.
            if (!buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active))
            {
                return false;
            }

            float currentHour = timeInfo.CurrentHour;

            return buildingManager.GetBuildingService(buildingId) switch
            {
                _ => !config.EnableTimeRangeParkMaintenance || IsWithinServiceHours(currentHour, config.ParkMaintenanceStartHour, config.ParkMaintenanceEndHour),
            };
        }

        /// <summary>
        /// Determines whether the segment with the specified ID is allowed to accept road maintenance services in this time of day.
        /// </summary>
        /// <param name="segmentId">The segment ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the segment is allowed to accept road maintenance services in this time of day; otherwise, <c>false</c>.
        /// </returns>
        public bool IsRoadMaintenanceServiceHours(ushort segmentId)
        {
            if (segmentId == 0)
            {
                return true;
            }

            float currentHour = timeInfo.CurrentHour;

            var road_info = Singleton<NetManager>.instance.m_segments.m_buffer[segmentId].Info;

            return road_info.category switch
            {
                "RoadsSmall" => !config.EnableTimeRangeRoadMaintenanceRoadsSmall || IsWithinServiceHours(currentHour, config.RoadMaintenanceRoadsSmallStartHour, config.RoadMaintenanceRoadsSmallEndHour),
                "RoadsMedium" => !config.EnableTimeRangeRoadMaintenanceRoadsMedium || IsWithinServiceHours(currentHour, config.RoadMaintenanceRoadsMediumStartHour, config.RoadMaintenanceRoadsMediumEndHour),
                "RoadsLarge" => !config.EnableTimeRangeRoadMaintenanceRoadsLarge || IsWithinServiceHours(currentHour, config.RoadMaintenanceRoadsLargeStartHour, config.RoadMaintenanceRoadsLargeEndHour),
                "RoadsHighway" => !config.EnableTimeRangeRoadMaintenanceRoadsHighway || IsWithinServiceHours(currentHour, config.RoadMaintenanceRoadsHighwayStartHour, config.RoadMaintenanceRoadsHighwayEndHour),
                _ => !config.EnableTimeRangeRoadMaintenanceRoadsOther || IsWithinServiceHours(currentHour, config.RoadMaintenanceRoadsOtherStartHour, config.RoadMaintenanceRoadsOtherEndHour),
            };
        }

        /// <summary>
        /// Determines whether the segment with the specified ID is allowed to accept snow services in this time of day.
        /// </summary>
        /// <param name="segmentId">The segment ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the segment is allowed to accept snow services in this time of day; otherwise, <c>false</c>.
        /// </returns>
        public bool IsSnowServiceHours(ushort segmentId)
        {
            if (segmentId == 0)
            {
                return true;
            }

            float currentHour = timeInfo.CurrentHour;

            var road_info = Singleton<NetManager>.instance.m_segments.m_buffer[segmentId].Info;

            return road_info.category switch
            {
                "RoadsSmall" => !config.EnableTimeRangeSnowRoadsSmall || IsWithinServiceHours(currentHour, config.SnowRoadsSmallStartHour, config.SnowRoadsSmallEndHour),
                "RoadsMedium" => !config.EnableTimeRangeSnowRoadsMedium || IsWithinServiceHours(currentHour, config.SnowRoadsMediumStartHour, config.SnowRoadsMediumEndHour),
                "RoadsLarge" => !config.EnableTimeRangeSnowRoadsLarge || IsWithinServiceHours(currentHour, config.SnowRoadsLargeStartHour, config.SnowRoadsLargeEndHour),
                "RoadsHighway" => !config.EnableTimeRangeSnowRoadsHighway || IsWithinServiceHours(currentHour, config.SnowRoadsHighwayStartHour, config.SnowRoadsHighwayEndHour),
                _ => !config.EnableTimeRangeSnowRoadsOther || IsWithinServiceHours(currentHour, config.SnowRoadsOtherStartHour, config.SnowRoadsOtherEndHour),
            };
        }

        /// <summary>Determines whether a building with specified ID is currently active.</summary>
        /// <param name="buildingId">The ID of the building to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with specified ID is currently active; otherwise, <c>false</c>.
        /// </returns>
        public bool IsBuildingActive(ushort buildingId) => buildingManager.BuildingHasFlags(buildingId, Building.Flags.Active);

        /// <summary>Registers a trouble reaching the building with the specified ID.</summary>
        /// <param name="buildingId">The ID of the building where the citizen will not arrive as planned.</param>
        public void RegisterReachingTrouble(ushort buildingId)
        {
            ref byte trouble = ref reachingTroubles[buildingId];
            if (trouble < 255)
            {
                trouble = (byte)Math.Min(255, trouble + 10);
                buildingManager.UpdateBuildingColors(buildingId);
            }
        }

        /// <summary>Gets the reaching trouble factor for a building with specified ID.</summary>
        /// <param name="buildingId">The ID of the building to get the reaching trouble factor of.</param>
        /// <returns>A value in range 0 to 1 that describes how many troubles have citizens while trying to reach
        /// the building.</returns>
        public float GetBuildingReachingTroubleFactor(ushort buildingId) => reachingTroubles[buildingId] / 255f;

        /// <summary>
        /// Creates a building burning time for the specified <paramref name="buildingId"/>
        /// </summary>
        /// <param name="buildingId">The building ID to created a burning time for.</param>
        public void CreateBuildingFire(ushort buildingID)
        {
            if (!FireBurnTimeManager.BuildingBurnTimeExist(buildingID))
            {
                FireBurnTimeManager.CreateBuildingBurnTime(buildingID, timeInfo);
            }
        }

        /// <summary>
        /// remove burning time from the building with the specified <paramref name="buildingId"/>
        /// <param name="buildingId">The building ID to remove burning time from.</param>
        public void RemoveBuildingFire(ushort buildingID) => FireBurnTimeManager.RemoveBuildingBurnTime(buildingID);

        /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> has burned
        /// enough time for the fire to be put out
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> has been burned
        ///   enough time for the fire to be put out; otherwise, <c>false</c>.
        /// </returns>
        public bool ShouldExtinguishFire(ushort buildingID)
        {
            if (!config.RealisticFires)
            {
                return true;
            }
            if (!FireBurnTimeManager.BuildingBurnTimeExist(buildingID))
            {
                return false;
            }

            var burnTime = FireBurnTimeManager.GetBuildingBurnTime(buildingID);

            if (burnTime.StartDate == timeInfo.Now.Date)
            {
                return timeInfo.CurrentHour >= burnTime.StartTime + burnTime.Duration;
            }
            else if (burnTime.StartDate < timeInfo.Now.Date)
            {
                if (burnTime.StartTime + burnTime.Duration >= 24f)
                {
                    float nextDayTime = burnTime.StartTime + burnTime.Duration - 24f;
                    return timeInfo.CurrentHour >= nextDayTime;
                }
            }
            return true;
        }

         /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> is a school building
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is a school building otherwise, <c>false</c>.
        /// </returns>
        public bool IsSchoolBuilding(ushort buildingId)
        {
            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            return building.Info.GetAI() is SchoolAI;
        }

        /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> is going to get open in one hour or less
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="timeBeforeOpening">The time before opening in hours, default is 1 hour.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is going to get opened in the specified <paramref name="timeBeforeOpening"/> hours, <c>false</c>.
        /// </returns>
        public bool IsBuildingOpeningSoon(ushort buildingId, int timeBeforeOpening = 1)
        {
            ushort scheduleSourceId = GetParkScheduleSource(buildingId);

            if (scheduleSourceId != buildingId)
            {
                return IsBuildingOpeningSoon(scheduleSourceId, timeBeforeOpening);
            }

            var workTime = BuildingWorkTimeManager.GetBuildingWorkTime(buildingId);
            var future = timeInfo.Now.AddHours(timeBeforeOpening);
            return workTime.IsWorkingAt(future);
        }

        /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> is going to get closed in two hours or less
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="timeBeforeClosing">The time before closing in hours, default is 2 hours.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is going to get closed in the specified <paramref name="timeBeforeClosing"/> hours, <c>false</c>.
        /// </returns>
        public bool IsBuildingClosingSoon(ushort buildingId, int timeBeforeClosing = 2)
        {
            ushort scheduleSourceId = GetParkScheduleSource(buildingId);

            if (scheduleSourceId != buildingId)
            {
                return IsBuildingClosingSoon(scheduleSourceId, timeBeforeClosing);
            }

            var workTime = BuildingWorkTimeManager.GetBuildingWorkTime(buildingId);
            var future = timeInfo.Now.AddHours(timeBeforeClosing);
            return !workTime.IsWorkingAt(future);
        }

        /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> is opened at a given hour
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="hour">The hour to check if open or not.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is opened in at <paramref name="hour"/> or not, <c>false</c>.
        /// </returns>
        public bool IsBuildingOpenAt(ushort buildingId, float hour)
        {
            var checkTime = timeInfo.Now.FutureHour(hour);
            return IsBuildingOpenAt(buildingId, checkTime);
        }

        /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> is opened at a given hour
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="time">The datetime to check if open or not.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is opened in at <paramref name="time"/> or not, <c>false</c>.
        /// </returns>
        public bool IsBuildingOpenAt(ushort buildingId, DateTime time)
        {
            ushort scheduleSourceId = GetParkScheduleSource(buildingId);

            if (scheduleSourceId != buildingId)
            {
                return IsBuildingOpenAt(scheduleSourceId, time);
            }

            if (!BuildingWorkTimeManager.ShouldHaveBuildingWorkTime(buildingId))
            {
                return true;
            }

            if (!BuildingWorkTimeManager.BuildingsWorkTime.TryGetValue(buildingId, out var workTime))
            {
                workTime = BuildingWorkTimeManager.CreateBuildingWorkTime(buildingId, BuildingManager.instance.m_buildings.m_buffer[buildingId].Info);
            }

            return workTime.IsWorkingAt(time);
        }

        /// <summary> Determines whether the building with the specified <paramref name="buildingId"/> is opened for a meal
        /// at a given time and duration
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="mealStart">The start time of the meal.</param>
        /// <param name="mealDuration">The duration of the meal in hours.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is opened for the meal at the
        ///   given time and duration, <c>false</c> otherwise.
        /// </returns>
        public bool IsBuildingOpenForMeal(ushort buildingId, DateTime mealStart, float mealDuration)
        {
            if (buildingId == 0 || mealDuration <= 0f)
            {
                return false;
            }

            var lastMealMoment = mealStart.AddHours(mealDuration).AddMinutes(-1);

            return IsBuildingOpenAt(buildingId, mealStart) && IsBuildingOpenAt(buildingId, lastMealMoment);
        }

        /// <summary>
        /// Determines whether the building with the specified <paramref name="buildingId"/> is currently working
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="includeEventWindow">A value indicating whether to include the event window in the check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified <paramref name="buildingId"/> is currently working otherwise, <c>false</c>.
        /// </returns>
        public bool IsBuildingWorking(ushort buildingId, bool includeEventWindow = true)
        {
            if (buildingId == 0)
            {
                return true;
            }

            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            
            if((building.m_flags & Building.Flags.Abandoned) != 0 || (building.m_flags & Building.Flags.Collapsed) != 0)
            {
                return false;
            }

            if(building.Info == null)
            {
                return true;
            }

            if (!BuildingWorkTimeManager.ShouldHaveBuildingWorkTime(buildingId))
            {
                return true;
            }

            ushort scheduleSourceId = GetParkScheduleSource(buildingId);

            if (scheduleSourceId != buildingId)
            {
                return IsBuildingWorking(scheduleSourceId) || SimulationHandler.EventManager.HasOngoingOrCleanupEvent(buildingId, timeInfo.Now);
            }

            // Performance: one dictionary lookup instead of two when the entry exists (same result).
            if (!BuildingWorkTimeManager.BuildingsWorkTime.TryGetValue(buildingId, out var workTime))
            {
                BuildingWorkTimeManager.BuildingWorkTimeCheck(buildingId, building.Info);

                // The entry can be gone again if the building was released in between; then use the default
                // schedule for this call instead of an empty (always closed) WorkTime.
                if (!BuildingWorkTimeManager.BuildingsWorkTime.TryGetValue(buildingId, out workTime))
                {
                    workTime = BuildingWorkTimeManager.GetDefaultBuildingWorkTime(buildingId, building.Info);
                }
            }

            return workTime.IsWorkingAt(timeInfo.Now) || includeEventWindow && SimulationHandler.EventManager.HasOngoingOrCleanupEvent(buildingId, timeInfo.Now);
        }

        /// <summary>
        /// Updates the policy restrictions of a building's configured shifts.
        /// </summary>
        /// <param name="buildingID">The building ID to update.</param>
        public void UpdateBuildingWorkTimeByPolicy(ushort buildingID)
        {
            // Read-modify-write of one WorkTime: same lock as BuildingWorkTimeCheck.
            lock (BuildingWorkTimeManager.WorkTimeWriteLock)
            {
                UpdateBuildingWorkTimeByPolicyLocked(buildingID);
            }
        }

        private void UpdateBuildingWorkTimeByPolicyLocked(ushort buildingID)
        {
            if (!BuildingWorkTimeManager.BuildingWorkTimeExist(buildingID))
            {
                return;
            }

            var workTime = BuildingWorkTimeManager.GetBuildingWorkTime(buildingID);

            if (!workTime.IsDefault)
            {
                return;
            }

            var building = Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID];

            var info = building.Info;

            if (info == null)
            {
                return;
            }

            var newWorkTime = BuildingWorkTimeManager.GetDefaultBuildingWorkTime(buildingID, info);

            BuildingWorkTimeManager.SetBuildingWorkTime(buildingID, newWorkTime);
        }

        /// <summary>
        /// Refreshes the policy restrictions of all buildings affected by the specified <paramref name="policy"/> and <paramref name="scope"/>.
        /// </summary>
        /// <param name="policy">The policy to refresh restrictions for.</param>
        /// <param name="scope">The scope of the policy.</param>
        /// <param name="areaId">The area ID to update.</param>
        public void RefreshPolicyRestrictions(DistrictPolicies.Policies policy, PolicyScope scope, byte areaId = 0)
        {
            if (!AffectsWorkTime(policy))
            {
                return;
            }

            bool isParkPolicy = (DistrictPolicies.Types)((int)policy >> 5) == DistrictPolicies.Types.Park;

            // Match the policy source used by IsPolicyActive.
            if (scope == PolicyScope.Park && !isParkPolicy)
            {
                return;
            }

            if (scope == PolicyScope.District && isParkPolicy)
            {
                return;
            }

            if (scope == PolicyScope.Park)
            {
                if (policy == DistrictPolicies.Policies.NightTours)
                {
                    if (!TryGetParkMainGate(areaId, out ushort parkMainGateId))
                    {
                        return;
                    }

                    UpdateBuildingWorkTimeByPolicy(parkMainGateId);
                    return;
                }

                RefreshBuildings(policy, areaId, true);
                return;
            }

            RefreshBuildings(policy, areaId, false);
        }

        /// <summary>
        /// Updates the policy restrictions of a building's configured shifts if the building has changed its district or park area.
        /// </summary>
        /// <param name="buildingId"></param>
        public void UpdatePolicyRestrictionsIfAreaChanged(ushort buildingId)
        {
            ref var building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];

            var info = building.Info;

            if (info == null)
            {
                return;
            }

            var ai = info.m_buildingAI;

            if (ai == null)
            {
                return;
            }

            if(ai is ParkGateAI && BuildingManagerConnection.IsAreaMainBuilding(buildingId))
            {
                HandlePolicyAreaChange(buildingId, building.m_position, true);
                return;
            }

            var subService = info.m_class.m_subService;

            switch (subService)
            {
                case ItemClass.SubService.PlayerIndustryFarming:
                case ItemClass.SubService.PlayerIndustryForestry:
                    HandlePolicyAreaChange(buildingId, building.m_position, true);
                    break;

                case ItemClass.SubService.CommercialLeisure:
                    HandlePolicyAreaChange(buildingId, building.m_position, false);
                    break;

                default:
                    return;
            }
        }

        /// <summary>
        /// Removes the cached policy area for a building.
        /// </summary>
        /// <param name="buildingId">The ID of the building whose cached policy area should be removed.</param>
        public void RemovePolicyArea(ushort buildingId)
        {
            lock (policyAreaByBuilding)
            {
                policyAreaByBuilding.Remove(buildingId);
            }
        }

        /// <summary>
        /// Clears the policy area for all buildings.
        /// </summary>
        public void ClearPolicyAreas()
        {
            lock (policyAreaByBuilding)
            {
                policyAreaByBuilding.Clear();
            }
        }

        /// <summary>
        /// Get the number of workers currently working in the specified <paramref name="buildingId"/>
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>the number of workers in the specified building</returns>
        public int GetWorkersInBuilding(ushort buildingId) => buildingManager.GetWorkersInBuilding(buildingId);

        /// <summary>
        /// Get an array of workers that belong to specified <paramref name="buildingId"/>
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>an array of workers that belong to the specified building</returns>
        public uint[] GetBuildingWorkForce(ushort buildingId) => buildingManager.GetBuildingWorkForce(buildingId);

        /// <summary>Check if the building has units of a specific type</summary>
        /// <param name="buildingID">The ID of the building to check units for.</param>
        /// <param name="flag">The flag type to check units of this type exist.</param>
        /// <returns>
        ///   <c>true</c> if the specified <paramref name="buildingID"/> have those units available; otherwise, <c>false</c>.
        /// </returns>
        public bool HaveUnits(ushort buildingID, CitizenUnit.Flags flag)
        {
            var instance = Singleton<CitizenManager>.instance;
            var instance1 = Singleton<BuildingManager>.instance;
            uint units = instance1.m_buildings.m_buffer[buildingID].m_citizenUnits;
            int num = 0;
            while (units != 0)
            {
                uint nextUnit = instance.m_units.m_buffer[units].m_nextUnit;
                if ((instance.m_units.m_buffer[units].m_flags & flag) != 0)
                {
                    return true;
                }
                units = nextUnit;
                if (++num > Singleton<CitizenManager>.instance.m_units.m_size)
                {
                    CODebugBase<LogChannel>.Error(LogChannel.Core, "Invalid list detected!\n" + Environment.StackTrace);
                    break;
                }
            }
            return false;
        }

        /// <summary>Finds an active building that matches the specified criteria and can accept visitors.</summary>
        /// <param name="searchAreaCenterBuilding">The building ID that represents the search area center point.</param>
        /// <param name="maxDistance">The maximum distance for search, the search area radius.</param>
        /// <param name="service">The building service type to find.</param>
        /// <param name="subService">The building sub-service type to find.</param>
        /// <param name="commercialBuildingType">The commercial building type the citizen is going to visit.</param>
        /// <param name="parkBuildingType">The park building type the citizen is going to visit.</param>
        /// <param name="requiredOpenUntil">The required time until the building should be open.</param>
        /// <param name="maxCandidates">The maximum number of candidate buildings to consider.</param>
        /// <param name="prefabFilter">An optional check on the building prefab (e.g. only libraries or gyms).</param>
        /// <returns>An ID of the first found building, or 0 if none found.</returns>
        public ushort FindActiveBuilding(
            ushort searchAreaCenterBuilding,
            float maxDistance,
            ItemClass.Service service,
            ItemClass.SubService subService = ItemClass.SubService.None,
            CommercialBuildingType commercialBuildingType = CommercialBuildingType.None,
            ParkBuildingType parkBuildingType = ParkBuildingType.None,
            DateTime requiredOpenUntil = default,
            int maxCandidates = 200,
            Func<BuildingInfo, bool> prefabFilter = null)
        {
            if (searchAreaCenterBuilding == 0)
            {
                return 0;
            }

            var currentPosition = BuildingManager.instance.m_buildings.m_buffer[searchAreaCenterBuilding].m_position;
            return FindActiveBuilding(currentPosition, maxDistance, service, subService, commercialBuildingType, parkBuildingType, requiredOpenUntil, maxCandidates, prefabFilter);
        }

        /// <summary>Finds an active building that matches the specified criteria and can accept visitors.</summary>
        /// <param name="position">The search area center point.</param>
        /// <param name="maxDistance">The maximum distance for search, the search area radius.</param>
        /// <param name="service">The building service type to find.</param>
        /// <param name="subService">The building sub-service type to find.</param>
        /// <param name="commercialBuildingType">The commercial building type the citizen is going to visit.</param>
        /// <param name="parkBuildingType">The park building type the citizen is going to visit.</param>
        /// <param name="requiredOpenUntil">The required time until the building should be open.</param>
        /// <param name="maxCandidates">The maximum number of candidate buildings to consider.</param>
        /// <param name="prefabFilter">An optional check on the building prefab (e.g. only libraries or gyms).</param>
        /// <returns>An ID of the first found building, or 0 if none found.</returns>
        public ushort FindActiveBuilding(
            Vector3 position,
            float maxDistance,
            ItemClass.Service service,
            ItemClass.SubService subService = ItemClass.SubService.None,
            CommercialBuildingType commercialBuildingType = CommercialBuildingType.None,
            ParkBuildingType parkBuildingType = ParkBuildingType.None,
            DateTime requiredOpenUntil = default,
            int maxCandidates = 200,
            Func<BuildingInfo, bool> prefabFilter = null)
        {
            if (position == Vector3.zero)
            {
                return 0;
            }

            const Building.Flags restrictedFlags = Building.Flags.Deleted | Building.Flags.Evacuating | Building.Flags.Flooded | Building.Flags.Collapsed
                | Building.Flags.BurnedDown | Building.Flags.RoadAccessFailed;

            const Building.Flags requiredFlags = Building.Flags.Created | Building.Flags.Completed | Building.Flags.Active;
            const Building.Flags combinedFlags = requiredFlags | restrictedFlags;

            var candidates = new List<ushort>();
            bool doneScanning = false;

            float searchBuffer = 0.5f;
            int gridXFrom = Mathf.Max((int)((position.x - maxDistance - searchBuffer) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), 0);
            int gridZFrom = Mathf.Max((int)((position.z - maxDistance - searchBuffer) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), 0);
            int gridXTo = Mathf.Min((int)((position.x + maxDistance + searchBuffer) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), MaxBuildingGridIndex);
            int gridZTo = Mathf.Min((int)((position.z + maxDistance + searchBuffer) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), MaxBuildingGridIndex);

            float sqrMaxDistance = maxDistance * maxDistance;
            var manager = BuildingManager.instance;

            for (int z = gridZFrom; z <= gridZTo && !doneScanning; ++z)
            {
                for (int x = gridXFrom; x <= gridXTo && !doneScanning; ++x)
                {
                    ushort buildingId = manager.m_buildingGrid[z * BuildingManager.BUILDINGGRID_RESOLUTION + x];
                    uint safetyCounter = 0;

                    while (buildingId != 0)
                    {
                        ref var building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
                        var info = building.Info;

                        if (IsSearchCandidate(info, building.m_flags, combinedFlags, requiredFlags, service, subService)
                            && (prefabFilter == null || prefabFilter(info)))
                        {
                            // Distance computed once and reused below.
                            float sqrDistance = Vector3.SqrMagnitude(position - building.m_position);

                            // Performance: a building that is too far or of the wrong type is rejected without the opening-hours
                            // and capacity checks – but only when IsBuildingWorking would have no side effect for it (it can
                            // create the work time entry of the building or of its park schedule source). Same result and
                            // same entries as checking every building.
                            bool canSkip = sqrDistance >= sqrMaxDistance || !TypeMatchCheck(buildingId, commercialBuildingType, parkBuildingType);
                            if (!canSkip || !SkippingHasNoSideEffect(buildingId))
                            {
                                if (TryAcceptCandidate(buildingId, sqrDistance, sqrMaxDistance, requiredOpenUntil, commercialBuildingType, parkBuildingType))
                                {
                                    candidates.Add(buildingId);
                                    if (candidates.Count >= maxCandidates)
                                    {
                                        doneScanning = true;
                                    }
                                }
                            }
                        }

                        buildingId = building.m_nextGridBuilding;
                        if (++safetyCounter >= BuildingManager.MAX_BUILDING_COUNT)
                        {
                            break;
                        }
                    }
                }
            }

            if (candidates.Count == 0)
            {
                return 0;
            }

            int idx = new Randomizer((uint)position.GetHashCode()).Int32((uint)candidates.Count);
            return candidates[idx];
        }

        /// <summary>Finds an active cafeteria building that matches the specified criteria.</summary>
        /// <param name="searchAreaCenterBuilding">The building ID that represents the search area center point.</param>
        /// <param name="maxDistance">The maximum distance for search, the search area radius.</param>
        /// <param name="requiredOpenUntil">The required time until the building should be open.</param>
        /// <returns>An ID of the first found building, or 0 if none found.</returns>
        public ushort FindActiveCafeteria(ushort searchAreaCenterBuilding, float maxDistance, DateTime requiredOpenUntil = default)
        {
            if (searchAreaCenterBuilding == 0)
            {
                return 0;
            }
            var currentBuilding = BuildingManager.instance.m_buildings.m_buffer[searchAreaCenterBuilding];
            var position = currentBuilding.m_position;
            if (position == Vector3.zero)
            {
                return 0;
            }

            const Building.Flags restrictedFlags = Building.Flags.Deleted | Building.Flags.Evacuating | Building.Flags.Flooded | Building.Flags.Collapsed
                | Building.Flags.BurnedDown;

            const Building.Flags requiredFlags = Building.Flags.Created | Building.Flags.Completed | Building.Flags.Active;
            const Building.Flags combinedFlags = requiredFlags | restrictedFlags;

            int gridXFrom = Mathf.Max((int)((position.x - maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), 0);
            int gridZFrom = Mathf.Max((int)((position.z - maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), 0);
            int gridXTo = Mathf.Min((int)((position.x + maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), MaxBuildingGridIndex);
            int gridZTo = Mathf.Min((int)((position.z + maxDistance) / BuildingManager.BUILDINGGRID_CELL_SIZE + BuildingGridMiddle), MaxBuildingGridIndex);

            float sqrMaxDistance = maxDistance * maxDistance;
            for (int z = gridZFrom; z <= gridZTo; ++z)
            {
                for (int x = gridXFrom; x <= gridXTo; ++x)
                {
                    ushort buildingId = BuildingManager.instance.m_buildingGrid[z * BuildingManager.BUILDINGGRID_RESOLUTION + x];
                    uint counter = 0;
                    while (buildingId != 0)
                    {
                        var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
                        bool isWorking = IsBuildingWorking(buildingId);
                        bool remainsOpenForMeal = requiredOpenUntil == default || IsBuildingOpenAt(buildingId, requiredOpenUntil);
                        bool hasCapacity = BuildingManagerConnection.BuildingCanBeVisited(buildingId);
                        if (building.Info.GetAI() is CampusBuildingAI && building.Info.name.Contains("Cafeteria")
                            && BuildingManagerConnection.CheckSameCampusArea(searchAreaCenterBuilding, buildingId)
                            && isWorking && remainsOpenForMeal && hasCapacity
                            && (building.m_flags & combinedFlags) == requiredFlags)
                        {
                            float sqrDistance = Vector3.SqrMagnitude(position - building.m_position);
                            if (sqrDistance < sqrMaxDistance)
                            {
                                return buildingId;
                            }
                        }

                        buildingId = building.m_nextGridBuilding;
                        if (++counter >= BuildingManager.MAX_BUILDING_COUNT)
                        {
                            break;
                        }
                    }
                }
            }

            return 0;
        }

        /// <summary>
        /// Determines whether a commerical building will receive goods delivery once a week or not
        /// </summary>
        /// <returns>
        ///   <c>true</c> if the building will receive goods delivery once a week;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public bool WeeklyCommericalDeliveries() => config.WeeklyCommericalDeliveries;

        private static bool TypeMatchCheck(ushort buildingId, CommercialBuildingType commercialBuildingType, ParkBuildingType parkBuildingType)
        {
            if (commercialBuildingType != CommercialBuildingType.None)
            {
                if (!CommercialBuildingTypesManager.CommercialBuildingTypeExist(buildingId))
                {
                    return false;
                }

                return (CommercialBuildingTypesManager.GetCommercialBuildingType(buildingId) & commercialBuildingType) == commercialBuildingType;
            }

            if (parkBuildingType != ParkBuildingType.None)
            {
                if (!ParkBuildingTypesManager.ParkBuildingTypeExist(buildingId))
                {
                    return false;
                }

                return ParkBuildingTypesManager.GetParkBuildingType(buildingId) == parkBuildingType;
            }

            return true;
        }

        private static int GetAllowedConstructingUpradingCount(int currentBuildingCount)
        {
            if (currentBuildingCount < ConstructionRestrictionThreshold1)
            {
                return ConstructionRestrictionStep1;
            }

            if (currentBuildingCount < ConstructionRestrictionThreshold2)
            {
                return ConstructionRestrictionStep1 + currentBuildingCount / ConstructionRestrictionScale2;
            }

            if (currentBuildingCount < ConstructionRestrictionThreshold3)
            {
                return ConstructionRestrictionStep2 + currentBuildingCount / ConstructionRestrictionScale3;
            }

            return MaximumBuildingsInConstruction;
        }

        private bool IsBuildingCompletedOrMissing(ushort buildingId) => buildingManager.BuildingHasFlags(buildingId, Building.Flags.Completed | Building.Flags.Deleted, includeZero: true);

        private void UpdateLightState()
        {
            if (lightStateCheckCounter > 0)
            {
                --lightStateCheckCounter;
                return;
            }

            ushort step = lightCheckStep;
            lightCheckStep = (ushort)((step + 1) & StepMask);
            lightStateCheckCounter = lightStateCheckFramesInterval;

            UpdateLightState(step, updateBuilding: true);
        }

        private void UpdateReachingTroubles(uint step)
        {
            ushort first = (ushort)(step * BuildingStepSize);
            ushort last = (ushort)((step + 1) * BuildingStepSize - 1);

            for (ushort i = first; i <= last; ++i)
            {
                ref byte trouble = ref reachingTroubles[i];
                if (trouble > 0)
                {
                    --trouble;
                    buildingManager.UpdateBuildingColors(i);
                }
            }
        }

        private void UpdateLightState(ushort step, bool updateBuilding)
        {
            ushort first = (ushort)(step * BuildingStepSize);
            ushort last = (ushort)((step + 1) * BuildingStepSize - 1);

            for (ushort i = first; i <= last; ++i)
            {
                if (!buildingManager.BuildingHasFlags(i, Building.Flags.Created))
                {
                    continue;
                }

                buildingManager.GetBuildingService(i, out var service, out var _);
                bool lightsOn = !ShouldSwitchBuildingLightsOff(i, service);
                if (lightsOn == lightStates[i])
                {
                    continue;
                }

                lightStates[i] = lightsOn;
                if (updateBuilding)
                {
                    buildingManager.UpdateBuildingColors(i);
                    if (!lightsOn && service != ItemClass.Service.Residential)
                    {
                        buildingManager.DeactivateVisually(i);
                    }
                }
            }
        }

        private bool ShouldSwitchBuildingLightsOff(ushort buildingId, ItemClass.Service service)
        {
            switch (service)
            {
                case ItemClass.Service.None:
                    return false;

                case ItemClass.Service.Residential:
                case ItemClass.Service.HealthCare when BuildingManagerConnection.IsCimCareBuilding(buildingId):
                    if (buildingManager.GetBuildingHeight(buildingId) > config.SwitchOffLightsMaxHeight)
                    {
                        return false;
                    }
                    float currentHour = timeInfo.CurrentHour;
                    return currentHour < Math.Min(config.WakeUpHour, EarliestWakeUp) || currentHour >= config.GoToSleepHour;

                case ItemClass.Service.Office:
                case ItemClass.Service.Commercial:
                case ItemClass.Service.Monument:
                    if (buildingManager.GetBuildingHeight(buildingId) > config.SwitchOffLightsMaxHeight)
                    {
                        return false;
                    }

                    goto default;

                case ItemClass.Service.ServicePoint:
                    return false;

                default:
                    return !IsBuildingWorking(buildingId);
            }
        }

        private static bool IsWithinServiceHours(float currentHour, float startHour, float endHour)
        {
            if (endHour - startHour >= 24f)
            {
                return true;
            }

            if (endHour < 24f)
            {
                return currentHour >= startHour && currentHour <= endHour;
            }

            return currentHour >= startHour || currentHour <= endHour - 24f;
        }

        private bool AffectsWorkTime(DistrictPolicies.Policies policy) =>
               policy == DistrictPolicies.Policies.NoLoudNoises
            || policy == DistrictPolicies.Policies.AdvancedAutomation
            || policy == DistrictPolicies.Policies.NightTours;

        private bool AffectsBuilding(DistrictPolicies.Policies policy, BuildingInfo buildingInfo) => policy switch
        {
            DistrictPolicies.Policies.NightTours => buildingInfo.m_buildingAI is ParkGateAI,
            DistrictPolicies.Policies.NoLoudNoises => buildingInfo.m_class.m_subService == ItemClass.SubService.CommercialLeisure,
            DistrictPolicies.Policies.AdvancedAutomation => buildingInfo.m_class.m_subService == ItemClass.SubService.PlayerIndustryFarming || buildingInfo.m_class.m_subService == ItemClass.SubService.PlayerIndustryForestry,
            _ => false,
        };

        private bool TryGetParkMainGate(byte parkId, out ushort mainGateId)
        {
            mainGateId = 0;

            if (parkId == 0)
            {
                return false;
            }

            var park = Singleton<DistrictManager>.instance.m_parks.m_buffer[parkId];

            if (!park.IsPark)
            {
                return false;
            }

            mainGateId = park.m_mainGate;

            return mainGateId != 0;
        }

        private void RefreshBuildings(DistrictPolicies.Policies policy, byte areaId, bool isPark)
        {
            var districtManager = Singleton<DistrictManager>.instance;
            var buildings = Singleton<BuildingManager>.instance.m_buildings;

            for (int index = 1; index < buildings.m_size; index++)
            {
                ref var building = ref buildings.m_buffer[index];

                if ((building.m_flags & Building.Flags.Created) == 0)
                {
                    continue;
                }

                var info = building.Info;

                if (info == null)
                {
                    continue;
                }

                if (!AffectsBuilding(policy, info))
                {
                    continue;
                }

                if (isPark ? districtManager.GetPark(building.m_position) != areaId : districtManager.GetDistrict(building.m_position) != areaId)
                {
                    continue;
                }

                UpdateBuildingWorkTimeByPolicy((ushort)index);
            }
        }

        private void HandlePolicyAreaChange(ushort buildingId, Vector3 position, bool isPark)
        {
            byte currentArea = isPark ? DistrictManager.instance.GetPark(position) : DistrictManager.instance.GetDistrict(position);

            lock (policyAreaByBuilding)
            {
                if (policyAreaByBuilding.TryGetValue(buildingId, out byte previousArea) && previousArea == currentArea)
                {
                    return;
                }

                policyAreaByBuilding[buildingId] = currentArea;
            }

            UpdateBuildingWorkTimeByPolicy(buildingId);
        }

        private ushort GetParkScheduleSource(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return buildingId;
            }

            var buildings = Singleton<BuildingManager>.instance.m_buildings;
            ref var building = ref buildings.m_buffer[buildingId];

            var info = building.Info;
            if (info == null)
            {
                return buildingId;
            }

            // Explicitly include gates without relying on AI inheritance.
            if (info.m_buildingAI is not ParkBuildingAI && info.m_buildingAI is not ParkGateAI)
            {
                return buildingId;
            }

            byte parkId = GetParkArea(building);
            if (parkId == 0)
            {
                return buildingId;
            }

            ushort mainGateId = Singleton<DistrictManager>.instance.m_parks.m_buffer[parkId].m_mainGate;

            if (mainGateId == 0 || mainGateId == buildingId || mainGateId >= buildings.m_buffer.Length)
            {
                return buildingId;
            }

            ref var mainGate = ref buildings.m_buffer[mainGateId];

            if ((mainGate.m_flags & Building.Flags.Created) == 0 || mainGate.Info == null || mainGate.Info.m_buildingAI is not ParkGateAI || GetParkArea(mainGate) != parkId)
            {
                return buildingId;
            }

            return mainGateId;
        }

        private byte GetParkArea(Building data)
        {
            var instance = Singleton<DistrictManager>.instance;
            byte b = instance.GetPark(data.m_position);
            if (b != 0)
            {
                if (!instance.m_parks.m_buffer[b].IsPark)
                {
                    b = 0;
                }
            }
            return b;
        }

        private static bool IsSearchCandidate(BuildingInfo info, Building.Flags flags, Building.Flags combinedFlags, Building.Flags requiredFlags,
            ItemClass.Service service, ItemClass.SubService subService)
        {
            if (info?.m_class == null || (flags & combinedFlags) != requiredFlags)
            {
                return false;
            }

            return info.m_class.m_service == service && (subService == ItemClass.SubService.None || info.m_class.m_subService == subService);
        }

        // True when IsBuildingWorking(buildingId) would not create any work time entry – the same order of checks:
        // no work time needed -> nothing; park sub-building -> its schedule source; otherwise the entry must already exist.
        private bool SkippingHasNoSideEffect(ushort buildingId, int depth = 0)
        {
            if (!BuildingWorkTimeManager.ShouldHaveBuildingWorkTime(buildingId))
            {
                return true;
            }

            ushort scheduleSourceId = GetParkScheduleSource(buildingId);
            if (scheduleSourceId != buildingId)
            {
                return depth < 4 && SkippingHasNoSideEffect(scheduleSourceId, depth + 1);
            }

            return BuildingWorkTimeManager.BuildingsWorkTime.ContainsKey(buildingId);
        }

        // Opening hours, required open time, free places, distance and type – in the original order.
        private bool TryAcceptCandidate(ushort buildingId, float sqrDistance, float sqrMaxDistance, DateTime requiredOpenUntil, CommercialBuildingType commercialBuildingType, ParkBuildingType parkBuildingType)
        {
            bool isWorking = IsBuildingWorking(buildingId);
            if (!isWorking)
            {
                if (config.AdvancedLoggingMode)
                {
                    Log.Debug(LogCategory.Advanced, timeInfo.Now, $"Building {buildingId} rejected: Not working.");
                }

                return false;
            }

            if (requiredOpenUntil != default && !IsBuildingOpenAt(buildingId, requiredOpenUntil))
            {
                if (config.AdvancedLoggingMode)
                {
                    Log.Debug(LogCategory.Advanced, timeInfo.Now, $"Building {buildingId} rejected: closes before the meal ends at {requiredOpenUntil:dd.MM.yy HH:mm}");
                }

                return false;
            }

            if (sqrDistance >= sqrMaxDistance)
            {
                if (config.AdvancedLoggingMode)
                {
                    Log.Debug(LogCategory.Advanced, timeInfo.Now, $"Building {buildingId} rejected: Too far ({Mathf.Sqrt(sqrDistance)}m).");
                }

                return false;
            }

            if (!TypeMatchCheck(buildingId, commercialBuildingType, parkBuildingType))
            {
                if (config.AdvancedLoggingMode)
                {
                    Log.Debug(LogCategory.Advanced, timeInfo.Now, $"Building {buildingId} rejected: Type mismatch.");
                }

                return false;
            }

            if (!BuildingManagerConnection.BuildingCanBeVisited(buildingId))
            {
                if (config.AdvancedLoggingMode)
                {
                    Log.Debug(LogCategory.Advanced, timeInfo.Now, $"Building {buildingId} rejected: does not have enough capacity.");
                }

                return false;
            }

            return true;
        }
    }
}
