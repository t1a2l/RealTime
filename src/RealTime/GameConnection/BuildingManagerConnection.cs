// BuildingManagerConnection.cs

namespace RealTime.GameConnection
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using ColossalFramework;
    using RealTime.CustomAI;
    using UnityEngine;

    /// <summary>
    /// A default implementation of the <see cref="IBuildingManagerConnection"/> interface.
    /// </summary>
    /// <seealso cref="IBuildingManagerConnection" />
    internal sealed class BuildingManagerConnection : IBuildingManagerConnection
    {
        private static readonly string[] Hotel_Names =
        [
            "Hotel",
            "hotel",
            "Crescent",
            "Obsidian",
            "Yggdrasil",
            "K207",
            "Rental",
            "Inn",
            "Babylon"
        ];

        private static readonly string[] CarParkingBuildings =
        [
            "parking",
            "garage",
            "car park",
            "Parking",
            "Car Port",
            "Garage",
            "Car Park"
        ];

        private static readonly PrefabCache HotelCache = new();

        private static readonly PrefabCache LeisureActivityCache = new();

        // Checked in order against the prefab name (lowercase, letters only), so "comedyclub" is matched before "nightclub".
        private static readonly KeyValuePair<string, LeisureActivity>[] LeisureActivityNames =
        [
            new("comedy", LeisureActivity.LaughingAtJokes),
            new("karaoke", LeisureActivity.SingingKaraoke),
            new("nightclub", LeisureActivity.Partying),
            new("beachbar", LeisureActivity.Partying),
            new("pub", LeisureActivity.HavingDrink),
            new("bowling", LeisureActivity.Bowling),
            new("arcade", LeisureActivity.PlayingArcadeGames),
            new("pool", LeisureActivity.Swimming),
            new("gym", LeisureActivity.WorkingOut),
            new("beauty", LeisureActivity.GettingPampered),
            new("salon", LeisureActivity.GettingPampered),
            new("cafe", LeisureActivity.HavingCoffee),
            new("restaurant", LeisureActivity.DiningOut),
            new("terrace", LeisureActivity.DiningOut),
        ];

        /// <summary>Gets the class type of the building with specified ID.</summary>
        /// <param name="buildingId">The ID of the building to get the class type of.</param>
        /// <returns>
        /// The class type of the building with the specified ID, or
        /// <see cref="null" /> if <paramref name="buildingId" /> is 0.
        /// </returns>
        public ItemClass GetBuildingClass(ushort buildingId) =>
            buildingId == 0
                ? null
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class ?? null;

        /// <summary>Gets the service type of the building with specified ID.</summary>
        /// <param name="buildingId">The ID of the building to get the service type of.</param>
        /// <returns>
        /// The service type of the building with the specified ID, or
        /// <see cref="ItemClass.Service.None" /> if <paramref name="buildingId" /> is 0.
        /// </returns>
        public ItemClass.Service GetBuildingService(ushort buildingId) =>
            buildingId == 0
                ? ItemClass.Service.None
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class?.m_service ?? ItemClass.Service.None;

        /// <summary>Gets the sub-service type of the building with specified ID.</summary>
        /// <param name="buildingId">The ID of the building to get the sub-service type of.</param>
        /// <returns>
        /// The sub-service type of the building with the specified ID, or
        /// <see cref="ItemClass.SubService.None" /> if <paramref name="buildingId" /> is 0.
        /// </returns>
        public ItemClass.SubService GetBuildingSubService(ushort buildingId) =>
            buildingId == 0
                ? ItemClass.SubService.None
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class?.m_subService ?? ItemClass.SubService.None;

        /// <summary>Gets the level of the building with specified ID.</summary>
        /// <param name="buildingId">The ID of the building to get the level of.</param>
        /// <returns>
        /// The level of the building with the specified ID, or
        /// <see cref="ItemClass.Level.None" /> if <paramref name="buildingId" /> is 0.
        /// </returns>
        public ItemClass.Level GetBuildingLevel(ushort buildingId) =>
            buildingId == 0
                ? ItemClass.Level.None
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class?.m_level ?? ItemClass.Level.None;

        /// <summary>Gets the service and sub-service types of the building with specified ID.</summary>
        /// <param name="buildingId">The ID of the building to get the service and sub-service types of.</param>
        /// <param name="service">The service type of the building with the specified ID, or
        /// <see cref="ItemClass.Service.None"/> if <paramref name="buildingId"/> is 0.</param>
        /// <param name="subService">The sub-service type of the building with the specified ID, or
        /// <see cref="ItemClass.SubService.None"/> if <paramref name="buildingId"/> is 0.</param>
        public void GetBuildingService(ushort buildingId, out ItemClass.Service service, out ItemClass.SubService subService)
        {
            if (buildingId == 0)
            {
                service = ItemClass.Service.None;
                subService = ItemClass.SubService.None;
                return;
            }

            var itemClass = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_class;
            if (itemClass == null)
            {
                service = ItemClass.Service.None;
                subService = ItemClass.SubService.None;
                return;
            }

            service = itemClass.m_service;
            subService = itemClass.m_subService;
            
        }

        /// <summary>Gets the citizen unit ID for the building with specified ID.</summary>
        /// <param name="buildingId">The building ID to search the citizen unit for.</param>
        /// <returns>The ID of the building's citizen unit, or 0 if none.</returns>
        public uint GetCitizenUnit(ushort buildingId) =>
            buildingId == 0
                ? 0
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].m_citizenUnits;

        /// <summary>
        /// Gets a value indicating whether the building with specified ID has particular flags.
        /// The single <see cref="Building.Flags.None"/> value can also be checked for.
        /// </summary>
        /// <param name="buildingId">The ID of the building to check the flags of.</param>
        /// <param name="flags">The building flags to check.</param>
        /// <param name="includeZero"><c>true</c> if a building without any flags can also be considered.</param>
        /// <returns>
        /// <c>true</c> if the building with the specified ID has the specified <paramref name="flags"/>;
        /// otherwise, <c>false</c>.
        /// </returns>
        public bool BuildingHasFlags(ushort buildingId, Building.Flags flags, bool includeZero = false)
        {
            if (buildingId == 0)
            {
                return false;
            }

            var buildingFlags = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_flags;
            return (buildingFlags & flags) != 0 || includeZero && buildingFlags == Building.Flags.None;
        }

        /// <summary>
        /// Gets the distance in game units between two buildings with specified IDs.
        /// </summary>
        /// <param name="building1">The ID of the first building.</param>
        /// <param name="building2">The ID of the second building.</param>
        /// <returns>
        /// A distance between the buildings with specified IDs, 0 when any of the IDs is 0.
        /// </returns>
        public float GetDistanceBetweenBuildings(ushort building1, ushort building2)
        {
            if (building1 == 0 || building2 == 0)
            {
                return 0;
            }

            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            return Vector3.Distance(buildings[building1].m_position, buildings[building2].m_position);
        }

        /// <summary>Modifies the building's material buffer.</summary>
        /// <param name="buildingId">The ID of the building to modify.</param>
        /// <param name="reason">The reason for modification.</param>
        /// <param name="delta">The amount to modify the buffer by.</param>
        public void ModifyMaterialBuffer(ushort buildingId, TransferManager.TransferReason reason, int delta)
        {
            if (buildingId == 0 || delta == 0)
            {
                return;
            }

            ref var building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
            building.Info?.m_buildingAI.ModifyMaterialBuffer(buildingId, ref building, reason, ref delta);
        }

        /// <summary>Gets the ID of an event that takes place in the building with specified ID.</summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>An ID of an event that takes place in the building, or 0 if none.</returns>
        public ushort GetEvent(ushort buildingId) =>
            buildingId == 0
                ? (ushort)0
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].m_eventIndex;

        /// <summary>
        /// Gets an ID of a random building in the city that belongs to any of the specified <paramref name="services" />.
        /// </summary>
        /// <param name="services">A collection of <see cref="ItemClass.Service" /> that specifies in which services to
        /// search the random building in.</param>
        /// <returns>An ID of a building; or 0 if none found.</returns>
        /// <remarks>
        /// NOTE: this method creates objects on the heap. To avoid memory pressure, don't call it on
        /// every simulation step.
        /// </remarks>
        public ushort GetRandomBuilding(IEnumerable<ItemClass.Service> services)
        {
            // No memory pressure here because this method will not be called on each simulation step
            var buildings = new List<FastList<ushort>>();

            int totalCount = 0;
            foreach (var serviceBuildings in services
                .Select(s => BuildingManager.instance.GetServiceBuildings(s))
                .Where(b => b != null))
            {
                totalCount += serviceBuildings.m_size;
                buildings.Add(serviceBuildings);
            }

            if (totalCount == 0)
            {
                return 0;
            }

            int buildingNumber = SimulationManager.instance.m_randomizer.Int32((uint)totalCount);
            totalCount = 0;
            foreach (var serviceBuildings in buildings)
            {
                if (buildingNumber < totalCount + serviceBuildings.m_size)
                {
                    return serviceBuildings[buildingNumber - totalCount];
                }

                totalCount += serviceBuildings.m_size;
            }

            return 0;
        }

        /// <summary>
        /// Sets the outgoing problem timer value for the building with specified ID.
        /// </summary>
        /// <param name="buildingId">The ID of building to set the problem timer for.</param>
        /// <param name="value">The outgoing problem timer value to set.</param>
        public void SetOutgoingProblemTimer(ushort buildingId, byte value)
        {
            if (buildingId != 0)
            {
                BuildingManager.instance.m_buildings.m_buffer[buildingId].m_outgoingProblemTimer = value;
            }
        }

        /// <summary>
        /// Sets the workers problem timer value for the building with specified ID.
        /// </summary>
        /// <param name="buildingId">The ID of building to set the problem timer for.</param>
        /// <param name="value">The workers problem timer value to set.</param>
        public void SetWorkersProblemTimer(ushort buildingId, byte value)
        {
            if (buildingId != 0)
            {
                BuildingManager.instance.m_buildings.m_buffer[buildingId].m_workerProblemTimer = value;
            }
        }

        /// <summary>Gets the class name of the building with specified ID.</summary>
        /// <param name="buildingId">The building ID to get the class name of.</param>
        /// <returns>
        /// A string representation of the building class, or null if none found.
        /// </returns>
        public string GetBuildingClassName(ushort buildingId) =>
            buildingId == 0
                ? string.Empty
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.name ?? string.Empty;

        /// <summary>Gets the localized name of a building with specified ID.</summary>
        /// <param name="buildingId">The building ID to get the name of.</param>
        /// <returns>A localized building name string, or null if none found.</returns>
        public string GetBuildingName(ushort buildingId) =>
            buildingId == 0
                ? string.Empty
                : BuildingManager.instance.GetBuildingName(buildingId, InstanceID.Empty);

        /// <summary>Gets the maximum possible buildings count.</summary>
        /// <returns>The maximum possible buildings count.</returns>
        public int GetMaxBuildingsCount() => BuildingManager.instance.m_buildings.m_buffer.Length;

        /// <summary>Gets the current buildings count in the city.</summary>
        /// <returns>The current buildings count.</returns>
        public int GeBuildingsCount() => (int)BuildingManager.instance.m_buildings.ItemCount();

        /// <summary>Updates the building colors in the game by re-rendering the building.</summary>
        /// <param name="buildingId">The ID of the building to update.</param>
        public void UpdateBuildingColors(ushort buildingId)
        {
            if (buildingId > 0
                && (BuildingManager.instance.m_buildings.m_buffer[buildingId].m_flags & Building.Flags.Created) != 0)
            {
                BuildingManager.instance.UpdateBuildingColors(buildingId);
            }
        }

        /// <summary>Gets the building's height in game units.</summary>
        /// <param name="buildingId">The ID of the building.</param>
        /// <returns>The height of the building with the specified ID.</returns>
        public float GetBuildingHeight(ushort buildingId) =>
            buildingId == 0
                ? 0f
                : BuildingManager.instance.m_buildings.m_buffer[buildingId].Info?.m_size.y ?? 0f;

        /// <summary>
        /// Visually deactivates the building with specified ID without affecting its production or coverage.
        /// </summary>
        /// <param name="buildingId">The building ID.</param>
        public void DeactivateVisually(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return;
            }

            ref var building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
            building.Info?.m_buildingAI.BuildingDeactivated(buildingId, ref building);
        }

        /// <summary>
        /// Determines whether the area around the building with specified ID is currently being evacuated.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the area around the building with specified ID is currently being evacuated.; otherwise, <c>false</c>.
        /// </returns>
        public bool IsAreaEvacuating(ushort buildingId)
            => buildingId != 0 && DisasterManager.instance.IsEvacuating(BuildingManager.instance.m_buildings.m_buffer[buildingId].m_position);

        /// <summary>
        /// Determines whether the building with specified ID is a real unique building (not a stadium, not a concert area).
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is a real unique building; otherwise, <c>false</c>.
        /// </returns>
        public bool IsRealUniqueBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            if (buildingInfo?.m_class?.m_service != ItemClass.Service.Monument)
            {
                return false;
            }

            var monumentAI = buildingInfo.m_buildingAI as MonumentAI;
            return monumentAI != null
                && (monumentAI.m_supportEvents & (EventManager.EventType.Football | EventManager.EventType.Concert)) == 0;
        }

        /// <summary>
        /// Determines whether the AI class of the building with specified ID is of the specified type <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The type of the building AI to check for. It must be a <see cref="BuildingAI"/>.</typeparam>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the AI class of the building with the specified ID is of the type <typeparamref name="T"/>;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public bool IsBuildingAIOfType<T>(ushort buildingId)
            where T : BuildingAI
        {
            if (buildingId == 0)
            {
                return false;
            }

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            return buildingInfo?.m_buildingAI is T;
        }

        /// <summary>
        /// Determines whether the building with specified ID is of the specified service type and of the specified level.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <param name="buildingService">The service type to check the building for.</param>
        /// <param name="buildingLevel">The building level to check the building for.</param>
        /// <returns>
        ///   <c>true</c> if the building is of the specified service type and of the specified level;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public bool IsBuildingServiceLevel(ushort buildingId, ItemClass.Service buildingService, ItemClass.Level buildingLevel)
        {
            if (buildingId == 0)
            {
                return false;
            }

            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            if (buildingInfo == null)
            {
                return false;
            }

            return buildingInfo.GetService() == buildingService && buildingInfo.GetClassLevel() == buildingLevel;
        }

        /// <summary>
        /// Determines whether the building with specified ID is a hotel or not.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is a hotel;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsHotel(ushort buildingId)
        {
            if(buildingId == 0)
            {
                return false;
            }

            var info = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;

            if (info == null)
            {
                return false;
            }

            // Performance: the answer depends only on the prefab – computed once per prefab.
            if (HotelCache.TryGet(info, out byte cached))
            {
                return cached != 0;
            }

            bool result = IsHotelPrefab(info);
            HotelCache.Set(info, result ? (byte)1 : (byte)0);
            return result;
        }

        /// <summary>
        /// Determines whether the building with specified info is a hotel prefab or not.
        /// </summary>
        /// <param name="info">The building info to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is a hotel;
        ///   otherwise, <c>false</c>.
        /// </returns>
        private static bool IsHotelPrefab(BuildingInfo info)
        {
            if (info.m_class.m_service == ItemClass.Service.Hotel)
            {
                return true;
            }

            if (info.m_class.m_service == ItemClass.Service.Commercial && info.m_class.m_subService == ItemClass.SubService.CommercialTourist
                && Hotel_Names.Any(name => info.name.Contains(name)))
            {
                return true;
            }

            if (info.m_buildingAI.GetType().Name.Contains("AirportHotelAI") || info.m_buildingAI.GetType().Name.Contains("ParkHotelAI"))
            {
                return true;
            }

            if (info.m_buildingAI is HotelAI)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Gets the leisure activity of the commercial building with specified ID, based on its prefab name.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   The leisure activity of the building, <see cref="LeisureActivity.HavingFun"/> for commercial buildings
        ///   with an unknown prefab name, or <see cref="LeisureActivity.None"/> for non commercial buildings.
        /// </returns>
        public static LeisureActivity GetLeisureActivity(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return LeisureActivity.None;
            }

            return GetLeisureActivity(BuildingManager.instance.m_buildings.m_buffer[buildingId].Info);
        }

        /// <summary>
        /// Gets the leisure activity of the specified commercial building prefab, based on its prefab name.
        /// </summary>
        /// <param name="info">The building prefab.</param>
        /// <returns>
        ///   The leisure activity of the prefab, <see cref="LeisureActivity.HavingFun"/> for commercial prefabs
        ///   with an unknown name, or <see cref="LeisureActivity.None"/> for non commercial prefabs.
        /// </returns>
        public static LeisureActivity GetLeisureActivity(BuildingInfo info)
        {
            if (info == null || info.m_class.m_service != ItemClass.Service.Commercial)
            {
                return LeisureActivity.None;
            }

            // Performance: the answer depends only on the prefab – computed once per prefab.
            if (LeisureActivityCache.TryGet(info, out byte cached))
            {
                return (LeisureActivity)cached;
            }

            var result = GetLeisureActivityFromPrefabName(info.name);
            LeisureActivityCache.Set(info, (byte)result);
            return result;
        }

        /// <summary>
        /// Gets the translation key of what a relaxing citizen does in the building with specified ID:
        /// a leisure activity for commercial buildings, or a park activity for parks.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>The translation key, or <c>null</c> when the building has no specific activity.</returns>
        public static string GetRelaxActivityKey(ushort buildingId)
        {
            var leisureActivity = GetLeisureActivity(buildingId);
            if (leisureActivity != LeisureActivity.None)
            {
                return "LeisureActivity." + leisureActivity;
            }

            if (buildingId != 0 && RealTime.Managers.ParkBuildingTypesManager.ParkBuildingTypeExist(buildingId))
            {
                var parkBuildingType = RealTime.Managers.ParkBuildingTypesManager.GetParkBuildingType(buildingId);
                if (parkBuildingType != ParkBuildingType.None)
                {
                    return "ParkActivity." + parkBuildingType;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets the leisure activity that matches the specified prefab name.
        /// </summary>
        /// <param name="prefabName">The prefab name (not the building name the player can change).</param>
        /// <returns>The matching leisure activity, or <see cref="LeisureActivity.HavingFun"/> when no name matches.</returns>
        private static LeisureActivity GetLeisureActivityFromPrefabName(string prefabName)
        {
            string name = NormalizePrefabName(prefabName);

            for (int i = 0; i < LeisureActivityNames.Length; i++)
            {
                if (name.Contains(LeisureActivityNames[i].Key))
                {
                    return LeisureActivityNames[i].Value;
                }
            }

            return LeisureActivity.HavingFun;
        }

        /// <summary>
        /// Lowercases the prefab name and keeps only the letters, so "NightClub", "night_club" and "Night Club 02" are the same.
        /// </summary>
        /// <param name="prefabName">The prefab name.</param>
        /// <returns>The normalized prefab name.</returns>
        public static string NormalizePrefabName(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName))
            {
                return string.Empty;
            }

            var result = new System.Text.StringBuilder(prefabName.Length);
            foreach (char c in prefabName)
            {
                if (char.IsLetter(c))
                {
                    result.Append(char.ToLowerInvariant(c));
                }
            }

            return result.ToString();
        }

        /// <summary>
        /// Determines whether the building with specified ID is a none tourist commercial building or not.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is a none tourist commercial building;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsAllowedCommercialBuildingType(ushort buildingId)
        {
            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];

            if (IsHotel(buildingId))
            {
                return false;
            }

            if (building.Info.m_buildingAI is not CommercialBuildingAI)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the building with specified ID is an allowed park building or not.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building is an allowed park building;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsAllowedParkBuildingType(ushort buildingId)
        {
            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];

            if (building.Info.m_buildingAI is not ParkAI && building.Info.m_buildingAI is not ParkBuildingAI)
            {
                return false;
            }

            if (building.Info.m_class.m_service == ItemClass.Service.Beautification && CarParkingBuildings.Any(name => building.Info.name.Contains(name)))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the building with specified ID is the main building of an Airport area, a Campus area, an Industrial
        /// area, a park area or a race start area.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is the main building of an Industrial or a Campus area;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsAreaMainBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            var buildingInfo = building.Info;

            if (buildingInfo == null)
            {
                return false;
            }

            var buildinAI = buildingInfo?.m_buildingAI;

            if(buildinAI is ParkGateAI)
            {
                var DistrictInstance = Singleton<DistrictManager>.instance;
                byte parkId = DistrictInstance.GetPark(building.m_position);
                return Singleton<DistrictManager>.instance.m_parks.m_buffer[parkId].IsPark && DistrictInstance.m_parks.m_buffer[parkId].m_mainGate == buildingId;
            }

            return buildinAI is AirportEntranceAI || buildinAI is MainCampusBuildingAI || buildinAI is MainIndustryBuildingAI || buildinAI is RaceStartBuildingAI;
        }

        /// <summary>
        /// Determines whether the building with specified ID is a warehouse or a warehouse station or none of them.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is a warehouse or a warehouse station or none of them;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsWarehouseBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            var buildingInfo = building.Info;
            var buildinAI = buildingInfo?.m_buildingAI;
            if (buildinAI is WarehouseAI || buildinAI is WarehouseStationAI)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Determines whether the building with specified ID is a unique factory or not.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is a unique factory or not;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsUniqueFactoryBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            var building = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            var buildingInfo = building.Info;
            var buildinAI = buildingInfo?.m_buildingAI;
            if (buildinAI is UniqueFactoryAI)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Determines whether the building with specified ID is a residental building of an Industrial or a Campus area.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is a residental building of an Industrial or a Campus area;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsAreaResidentalBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            // Here we need to check if the mod is active
            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            var buildingAI = buildingInfo?.m_buildingAI;
            if (buildingAI is AuxiliaryBuildingAI && buildingAI.GetType().Name.Contains("BarracksAI") || buildingAI is CampusBuildingAI && buildingAI.GetType().Name.Contains("DormsAI"))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether the building with specified ID is a residental building of senior citizens or orphans.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is a residental building of senior citizens or orphans;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsCimCareBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            // Here we need to check if the mod is active
            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            var buildinAI = buildingInfo?.m_buildingAI;
            if (buildinAI.GetType().Name.Contains("NursingHomeAI") || buildinAI.GetType().Name.Contains("OrphanageAI"))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether the building with specified ID is a recreational care building.
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>
        ///   <c>true</c> if the building with the specified ID is a recreational care building;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool IsRecreationalCareBuilding(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return false;
            }

            // Here we need to check if the mod is active
            var buildingInfo = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            var buildinAI = buildingInfo?.m_buildingAI;
            if (buildinAI is SaunaAI)
            {
                return true;
            }

            return false;
        }

        /// <summary>Checks if a policy is active for a district or a park where the building with specified ID is located. Returns <see cref="DistrictPolicies.Policies.None"/>
        /// if the specified district ID is 0 or invalid.</summary>
        /// <param name="buildingId">The ID of the building to check the policy for.</param>
        /// <param name="policy">The policy to check.</param>
        /// <returns><c>true</c> if the policy is active; otherwise, <c>false</c>.</returns>
        public static bool IsPolicyActive(ushort buildingId, DistrictPolicies.Policies policy)
        {
            if (buildingId == 0 || policy == DistrictPolicies.Policies.None)
            {
                return false;
            }

            var position = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_position;
            var policyType = (DistrictPolicies.Types)((int)policy >> 5);

            if (policyType == DistrictPolicies.Types.Park)
            {
                byte parkId = DistrictManager.instance.GetPark(position);
                return parkId != 0 && DistrictManager.instance.IsParkPolicySet(policy, parkId);
            }

            byte districtId = DistrictManager.instance.GetDistrict(position);

            return districtId != 0 && DistrictManager.instance.IsDistrictPolicySet(policy, districtId);
        }

        /// <summary>
        /// Determines whether building A and building B belong to the same campus.
        /// </summary>
        /// <param name="currentBuilding">Building A.</param>
        /// <param name="visitBuilding">Building B.</param>
        /// <returns>
        ///   <c>true</c> if the two buildings belong to the same campus;
        ///   otherwise, <c>false</c>.
        /// </returns>
        public static bool CheckSameCampusArea(ushort currentBuildingId, ushort visitBuildingId)
        {
            if(currentBuildingId == 0 || visitBuildingId == 0)
            {
                return false;
            }
            var currentBuilding = BuildingManager.instance.m_buildings.m_buffer[currentBuildingId];
            var visitBuilding = BuildingManager.instance.m_buildings.m_buffer[visitBuildingId];
            if (currentBuilding.Info == null || visitBuilding.Info == null)
            {
                return false;
            }

            var currentBuildingAI = currentBuilding.Info.m_buildingAI as CampusBuildingAI;
            var visitBuildingAI = visitBuilding.Info.m_buildingAI as CampusBuildingAI;

            if (currentBuildingAI == null || visitBuildingAI == null)
            {
                return false;
            }

            if (currentBuilding.m_position == Vector3.zero || visitBuilding.m_position == Vector3.zero)
            {
                return false;
            }

            var instance = Singleton<DistrictManager>.instance;

            byte b1 = instance.GetPark(currentBuilding.m_position);
            byte b2 = instance.GetPark(visitBuilding.m_position);
            if (b1 != 0)
            {
                if (!instance.m_parks.m_buffer[b1].IsCampus)
                {
                    b1 = 0;
                }
                else if (currentBuildingAI.m_campusType == DistrictPark.ParkType.GenericCampus || currentBuildingAI.m_campusType != instance.m_parks.m_buffer[b1].m_parkType)
                {
                    b1 = 0;
                }
            }
            if (b2 != 0)
            {
                if (!instance.m_parks.m_buffer[b2].IsCampus)
                {
                    b2 = 0;
                }
                else if (visitBuildingAI.m_campusType == DistrictPark.ParkType.GenericCampus || visitBuildingAI.m_campusType != instance.m_parks.m_buffer[b2].m_parkType)
                {
                    b2 = 0;
                }
            }
            if (b1 != 0 && b2 != 0 && b1 == b2)
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Get the number of workers currently working in the specified <paramref name="buildingId"/>
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>the number of workers in the specified building</returns>
        public int GetWorkersInBuilding(ushort buildingId)
        {
            int count = 0;
            uint[] workforce = GetBuildingWorkForce(buildingId);
            for (int i = 0; i < workforce.Length; i++)
            {
                var citizen = CitizenManager.instance.m_citizens.m_buffer[workforce[i]];

                // check if student
                bool isStudent = (citizen.m_flags & Citizen.Flags.Student) != 0 || Citizen.GetAgeGroup(citizen.m_age) == Citizen.AgeGroup.Child || Citizen.GetAgeGroup(citizen.m_age) == Citizen.AgeGroup.Teen;

                // if at work and not a student and current building is the work building
                if (citizen.CurrentLocation == Citizen.Location.Work && citizen.m_workBuilding == buildingId && !isStudent)
                {
                    count++;
                }
            }
            // support buildings that does not have workers at all
            if (workforce.Length == 0)
            {
                return 1;
            }
            return count;
        }

        /// <summary>
        /// Get an array of workers that belong to specified <paramref name="buildingId"/>
        /// </summary>
        /// <param name="buildingId">The building ID to check.</param>
        /// <returns>an array of workers that belong to the specified building</returns>
        public uint[] GetBuildingWorkForce(ushort buildingId)
        {
            var workforce = new List<uint>();
            var buildingData = BuildingManager.instance.m_buildings.m_buffer[buildingId];
            var instance = Singleton<CitizenManager>.instance;
            uint num = buildingData.m_citizenUnits;
            int num2 = 0;
            while (num != 0)
            {
                if ((instance.m_units.m_buffer[num].m_flags & CitizenUnit.Flags.Work) != 0)
                {
                    if (instance.m_units.m_buffer[num].m_citizen0 != 0)
                    {
                        workforce.Add(instance.m_units.m_buffer[num].m_citizen0);
                    }
                    if (instance.m_units.m_buffer[num].m_citizen1 != 0)
                    {
                        workforce.Add(instance.m_units.m_buffer[num].m_citizen1);
                    }
                    if (instance.m_units.m_buffer[num].m_citizen2 != 0)
                    {
                        workforce.Add(instance.m_units.m_buffer[num].m_citizen2);
                    }
                    if (instance.m_units.m_buffer[num].m_citizen3 != 0)
                    {
                        workforce.Add(instance.m_units.m_buffer[num].m_citizen3);
                    }
                    if (instance.m_units.m_buffer[num].m_citizen4 != 0)
                    {
                        workforce.Add(instance.m_units.m_buffer[num].m_citizen4);
                    }
                }
                num = instance.m_units.m_buffer[num].m_nextUnit;
                if (++num2 > Singleton<CitizenManager>.instance.m_units.m_size)
                {
                    CODebugBase<LogChannel>.Error(LogChannel.Core, "Invalid list detected!\n" + Environment.StackTrace);
                    break;
                }
            }
            return workforce.ToArray();
        }

        public static bool BuildingCanBeVisited(ushort buildingId)
        {
            var citizenUnitBuffer = Singleton<CitizenManager>.instance.m_units.m_buffer;
            uint currentUnitId = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_citizenUnits;
            int unitBufferSize = citizenUnitBuffer.Length;

            uint counter = 0;
            while (currentUnitId != 0)
            {
                ref var currentUnit = ref citizenUnitBuffer[currentUnitId];
                if ((currentUnit.m_flags & CitizenUnit.Flags.Visit) != 0
                    && (currentUnit.m_citizen0 == 0
                        || currentUnit.m_citizen1 == 0
                        || currentUnit.m_citizen2 == 0
                        || currentUnit.m_citizen3 == 0
                        || currentUnit.m_citizen4 == 0))
                {
                    return true;
                }

                currentUnitId = currentUnit.m_nextUnit;
                if (++counter >= unitBufferSize)
                {
                    break;
                }
            }

            return false;
        }

    }
}
