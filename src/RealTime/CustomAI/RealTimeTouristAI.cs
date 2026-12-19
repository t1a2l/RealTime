// RealTimeTouristAI.cs

namespace RealTime.CustomAI
{
    using System;
    using ColossalFramework;
    using ColossalFramework.Math;
    using RealTime.Config;
    using RealTime.Events;
    using RealTime.GameConnection;
    using RealTime.Managers;
    using SkyTools.Tools;
    using static Constants;

    /// <summary>
    /// A class incorporating the custom logic for the tourists that visit the city.
    /// </summary>
    /// <typeparam name="TAI">The type of the tourist AI.</typeparam>
    /// <typeparam name="TCitizen">The type of the citizen objects.</typeparam>
    /// <seealso cref="RealTimeHumanAIBase{TCitizen}" />
    /// <remarks>
    /// Initializes a new instance of the <see cref="RealTimeTouristAI{TAI, TCitizen}"/> class.
    /// </remarks>
    ///
    /// <param name="config">The configuration to run with.</param>
    /// <param name="connections">A <see cref="GameConnections{T}"/> instance that provides the game connection implementation.</param>
    /// <param name="touristAI">A connection to game's tourist AI.</param>
    /// <param name="eventManager">The custom event manager.</param>
    /// <param name="spareTimeBehavior">A behavior that provides simulation info for the citizens spare time.</param>
    ///
    /// <exception cref="ArgumentNullException">Thrown when any argument is null.</exception>
    internal sealed class RealTimeTouristAI<TAI, TCitizen>(
        RealTimeConfig config,
        GameConnections<TCitizen> connections,
        TouristAIConnection<TAI, TCitizen> touristAI,
        IRealTimeEventManager eventManager,
        ISpareTimeBehavior spareTimeBehavior,
        IRealTimeBuildingAI buildingAI,
        IMealBehavior mealBehavior) : RealTimeHumanAIBase<TCitizen>(config, connections, eventManager)
        where TAI : class
        where TCitizen : struct
    {
        private readonly TouristAIConnection<TAI, TCitizen> touristAI = touristAI ?? throw new ArgumentNullException(nameof(touristAI));
        private readonly ISpareTimeBehavior spareTimeBehavior = spareTimeBehavior ?? throw new ArgumentNullException(nameof(spareTimeBehavior));
        private readonly IRealTimeBuildingAI buildingAI = buildingAI ?? throw new ArgumentNullException(nameof(buildingAI));
        private readonly IMealBehavior mealBehavior = mealBehavior ?? throw new ArgumentNullException(nameof(mealBehavior));

        internal readonly struct TouristStateInfo(TouristState state, MealType mealType, DateTime until)
        {
            public TouristState State { get; } = state;

            public MealType MealType { get; } = mealType;

            public DateTime Until { get; } = until;   // default = no end time
        }

        public bool TryGetTouristState(uint citizenId, out TouristStateInfo info)
        {
            var touristData = TouristManager.GetTouristData(citizenId);
            if (touristData.CurrentState == TouristState.Unknown)
            {
                info = default;
                return false;
            }

            // on the way: report where the tourist is going, like the "going to" states
            if (touristData.CurrentState == TouristState.InTransition && touristData.ActiveTravelState != TouristState.Unknown)
            {
                touristData.CurrentState = touristData.ActiveTravelState;
            }

            info = touristData.CurrentState switch
            {
                TouristState.GoToMeal => new TouristStateInfo(touristData.CurrentState, touristData.Type, default),
                TouristState.EatMeal => new TouristStateInfo(touristData.CurrentState, touristData.Type, touristData.End),
                _ => new TouristStateInfo(touristData.CurrentState, MealType.None, default),
            };
            return true;
        }

        /// <summary>
        /// The entry method of the custom AI.
        /// </summary>
        ///
        /// <param name="instance">A reference to an object instance of the original AI.</param>
        /// <param name="citizenId">The ID of the citizen to process.</param>
        /// <param name="citizen">A <typeparamref name="TCitizen"/> reference to process.</param>
        public void UpdateLocation(TAI instance, uint citizenId, ref TCitizen citizen)
        {
            if (!EnsureCitizenCanBeProcessed(citizenId, ref citizen))
            {
                return;
            }

            if (CitizenProxy.IsDead(ref citizen) || CitizenProxy.IsSick(ref citizen))
            {
                CitizenMgr.ReleaseCitizen(citizenId);
                return;
            }

            switch (CitizenProxy.GetLocation(ref citizen))
            {
                case Citizen.Location.Home:
                case Citizen.Location.Work:
                    CitizenMgr.ReleaseCitizen(citizenId);
                    break;

                case Citizen.Location.Visit:
                    ProcessVisit(instance, citizenId, ref citizen);
                    break;

                case Citizen.Location.Hotel:
                    ProcessHotel(instance, citizenId, ref citizen);
                    break;

                case Citizen.Location.Moving:
                    ProcessMoving(instance, citizenId, ref citizen);
                    break;
            }
        }

        /// <summary>Notifies that a tourist has started a journey somewhere.</summary>
        /// <param name="citizenId">The citizen ID to process.</param>
        /// <param name="targetBuilding">The target building ID (0 if none).</param>
        public void RegisterTouristDeparture(uint citizenId, ushort targetBuilding)
        {
            if (targetBuilding == 0)
            {
                Log.Debug(LogCategory.Movement, $"The tourist {citizenId} has no specific building target (e.g., wandering, or some special cases)");
                return;
            }

            var touristData = TouristManager.GetTouristData(citizenId);
            Log.Debug(LogCategory.Movement, $"The tourist {citizenId} begin travel to {touristData.ActiveTravelState} and is going to {targetBuilding}");
            touristData.CurrentState = TouristState.InTransition;
            TouristManager.SetTouristData(citizenId, touristData);
        }

        /// <summary>Notifies that a tourist has arrived at their destination.</summary>
        /// <param name="citizenId">The citizen ID to process.</param>
        /// <param name="citizen">A <typeparamref name="TCitizen"/> reference to process.</param>
        public void RegisterTouristArrival(uint citizenId, ref TCitizen citizen)
        {
            var touristData = GetMealState(citizenId);
            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"The tourist {citizenId} active travel state is {touristData.ActiveTravelState}");

            switch (CitizenProxy.GetLocation(ref citizen))
            {
                case Citizen.Location.Hotel:
                    touristData.CurrentState = TouristState.AtHotel;
                    break;

                case Citizen.Location.Visit:
                    ushort visitBuilding = CitizenProxy.GetVisitBuilding(ref citizen);
                    switch (touristData.ActiveTravelState)
                    {
                        case TouristState.GoShopping:
                            touristData.CurrentState = TouristState.Shopping;
                            break;

                        case TouristState.GoToRelax:
                            // The activity (partying, bowling, playground...) is shown from the building type
                            touristData.CurrentState = TouristState.Relaxing;
                            break;

                        case TouristState.GoToBusinessMeeting:
                            touristData.CurrentState = TouristState.InBusinessMeeting;
                            break;

                        case TouristState.GoToShelter when BuildingMgr.GetBuildingService(visitBuilding) == ItemClass.Service.Disaster:
                            touristData.CurrentState = TouristState.InShelter;
                            break;

                        case TouristState.GoToMeal when touristData.Type != MealType.None && touristData.Building == visitBuilding:
                            touristData.ActiveTravelState = TouristState.Unknown;
                            TryStartMeal(citizenId, ref touristData);
                            Log.Debug(LogCategory.State, TimeInfo.Now, $"Tourist {citizenId} arrived at meal building {visitBuilding}, CurrentState = {touristData.CurrentState}");
                            return;

                        default:
                            // sent here by the game or another mod: classify by the building
                            touristData.CurrentState = GetTouristStateByBuilding(visitBuilding);
                            break;
                    }

                    Log.Debug(LogCategory.State, TimeInfo.Now, $"Tourist {citizenId} arrived at building {visitBuilding}, CurrentState = {touristData.CurrentState}");
                    break;

                case Citizen.Location.Moving:
                    return;
            }

            touristData.ActiveTravelState = TouristState.Unknown;
            TouristManager.SetTouristData(citizenId, touristData);
        }

        private void ProcessMoving(TAI instance, uint citizenId, ref TCitizen citizen)
        {
            ushort instanceId = CitizenProxy.GetInstance(ref citizen);
            ushort vehicleId = CitizenProxy.GetVehicle(ref citizen);

            if (instanceId == 0)
            {
                if (vehicleId == 0)
                {
                    CitizenMgr.ReleaseCitizen(citizenId);
                }

                return;
            }

            bool isEvacuating = CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Evacuating);
            if (vehicleId == 0 && !isEvacuating && CitizenMgr.IsAreaEvacuating(instanceId))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} was on the way, but the area evacuates. Searching for a shelter.");
                SetTouristState(citizenId, TouristState.Evacuating);
                SetTravelState(citizenId, TouristState.GoToShelter);
                TransferMgr.AddOutgoingOfferFromCurrentPosition(citizenId, touristAI.GetEvacuationReason(instance, 0));
                return;
            }

            if (isEvacuating)
            {
                return;
            }

            if (CitizenMgr.InstanceHasFlags(instanceId, CitizenInstance.Flags.TargetIsNode | CitizenInstance.Flags.OnTour, all: true))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} exits the guided tour.");
                FindRandomVisitPlace(instance, citizenId, ref citizen, TouristDoNothingProbability, 0);
                return;
            }

            ushort targetBuildingId = CitizenProxy.GetVisitBuilding(ref citizen);

            TouristState target;
            var relaxType = TouristRelaxType.Any;
            if (CitizenMgr.InstanceHasFlags(instanceId, CitizenInstance.Flags.TargetIsNode))
            {
                if (CitizenMgr.GetTargetNode(instanceId) != 0)
                {
                    target = TouristState.GoToRelax;
                }
                else
                {
                    return;
                }
            }
            else
            {
                if (targetBuildingId == 0)
                {
                    targetBuildingId = CitizenMgr.GetTargetBuilding(instanceId);
                }

                if (BuildingManagerConnection.IsHotel(targetBuildingId))
                {
                    return;
                }

                if (!buildingAI.IsBuildingWorking(targetBuildingId))
                {
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} was on the way, but the building got closed. find new building to visit");
                    FindRandomVisitPlace(instance, citizenId, ref citizen, TouristDoNothingProbability, 0);
                    return;
                }

                if (EventMgr.IsEventAttendanceWindow(targetBuildingId, TimeInfo.Now))
                {
                    return;
                }

                BuildingMgr.GetBuildingService(targetBuildingId, out var targetService, out var targetSubService);

                switch (targetService)
                {
                    case ItemClass.Service.Tourism:
                    case ItemClass.Service.Monument:
                        target = TouristState.GoToRelax;
                        break;

                    case ItemClass.Service.Beautification:
                        target = TouristState.GoToRelax;
                        relaxType = TouristRelaxType.Park;
                        break;

                    case ItemClass.Service.Office:
                        target = TouristState.GoToBusinessMeeting;
                        break;

                    case ItemClass.Service.Commercial:
                        if (!CommercialBuildingTypesManager.CommercialBuildingTypeExist(targetBuildingId))
                        {
                            return;
                        }

                        var type = CommercialBuildingTypesManager.GetCommercialBuildingType(targetBuildingId);
                        if ((type & (CommercialBuildingType.Shopping | CommercialBuildingType.Entertainment | CommercialBuildingType.Food)) == 0)
                        {
                            return;
                        }

                        // Random commercial intent, weighted by time/mood
                        target = PickRandomCommercialIntent(citizenId, ref citizen, TimeInfo.IsNightTime);
                        if (target == TouristState.GoToRelax && TimeInfo.IsNightTime)
                        {
                            relaxType = TouristRelaxType.LeisureBuilding;
                        }

                        // Validate building supports this intent
                        if (!BuildingSupportsIntent(target, type))
                        {
                            // Fallback to next-best match or hotel
                            target = ResolveFallbackTargetFromBuilding(targetSubService, type, ref relaxType);
                        }
                        break;

                    default:
                        return;
                }
            }

            if (GetTouristGoingOutChance(ref citizen, target, relaxType) > 0)
            {
                return;
            }

            HotelCheck(instance, citizenId, ref citizen, targetBuildingId);
        }

        private void ProcessVisit(TAI instance, uint citizenId, ref TCitizen citizen)
        {
            ushort visitBuilding = CitizenProxy.GetVisitBuilding(ref citizen);
            if (visitBuilding == 0)
            {
                CitizenMgr.ReleaseCitizen(citizenId);
                return;
            }

            if (BuildingMgr.BuildingHasFlags(visitBuilding, Building.Flags.Evacuating))
            {
                SetTouristState(citizenId, TouristState.Evacuating);
                SetTravelState(citizenId, TouristState.GoToShelter);
                touristAI.FindEvacuationPlace(instance, citizenId, visitBuilding, touristAI.GetEvacuationReason(instance, visitBuilding));
                return;
            }

            if (!buildingAI.IsBuildingWorking(visitBuilding))
            {
                HotelCheck(instance, citizenId, ref citizen, visitBuilding);
                return;
            }

            switch (BuildingMgr.GetBuildingService(visitBuilding))
            {
                case ItemClass.Service.Disaster:
                    if (BuildingMgr.BuildingHasFlags(visitBuilding, Building.Flags.Downgrading))
                    {
                        CitizenProxy.RemoveFlags(ref citizen, Citizen.Flags.Evacuating);
                        FindRandomVisitPlace(instance, citizenId, ref citizen, 0, visitBuilding);
                    }

                    return;
            }

            if (EventMgr.IsEventAttendanceWindow(visitBuilding, TimeInfo.Now))
            {
                var currentEvent = EventMgr.GetCityEvent(visitBuilding);
                if (currentEvent != null && currentEvent.StartTime < TimeInfo.Now && Random.ShouldOccur(TouristShoppingChance))
                {
                    BuildingMgr.ModifyMaterialBuffer(visitBuilding, TransferManager.TransferReason.Shopping, -ShoppingGoodsAmount);
                }

                return;
            }

            if (IsEating(citizenId, visitBuilding))
            {
                return;
            }

            if (Random.ShouldOccur(TouristEventChance) && !WeatherInfo.IsBadWeather)
            {
                ushort eventBuildingId = 0;
                var cityEvent = GetEventToAttend(citizenId, ref citizen, ref eventBuildingId);
                if (cityEvent != null && eventBuildingId != 0)
                {
                    SetTravelState(citizenId, TouristState.GoToRelax);
                    if(StartMovingToVisitBuilding(instance, citizenId, ref citizen, CitizenProxy.GetCurrentBuilding(ref citizen), eventBuildingId))
                    {
                        Log.Debug(LogCategory.Events, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} attending an event at {eventBuildingId}");
                        return;
                    }
                    else
                    {
                        ClearTravelState(citizenId);
                        Log.Debug(LogCategory.Events, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} wanted to go to an event at {eventBuildingId} but cant");
                    }
                }
                else
                {
                    Log.Debug(LogCategory.Events, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} wanted to go to an event but no valid event building was found");
                }
            }

            FindRandomVisitPlace(instance, citizenId, ref citizen, 0, visitBuilding);
        }

        private void ProcessHotel(TAI instance, uint citizenId, ref TCitizen citizen)
        {
            ushort hotelBuilding = CitizenProxy.GetHotelBuilding(ref citizen);
            if (hotelBuilding == 0)
            {
                CitizenMgr.ReleaseCitizen(citizenId);
                return;
            }

            if (BuildingMgr.BuildingHasFlags(hotelBuilding, Building.Flags.Evacuating))
            {
                SetTouristState(citizenId, TouristState.Evacuating);
                SetTravelState(citizenId, TouristState.GoToShelter);
                touristAI.FindEvacuationPlace(instance, citizenId, hotelBuilding, touristAI.GetEvacuationReason(instance, hotelBuilding));
                return;
            }

            // A guest that arrived at the hotel but still has a street instance stands at the door: send them inside
            ReleaseInstanceInHotel(citizenId, ref citizen);

            if(!Random.ShouldOccur(GetHotelLeaveChance()))
            {
                // Tourist is sleeping in a hotel
                return;
            }

            FindRandomVisitPlace(instance, citizenId, ref citizen, 0, hotelBuilding);
        }

        private void FindRandomVisitPlace(TAI instance, uint citizenId, ref TCitizen citizen, int doNothingProbability, ushort currentBuilding)
        {
            var target = touristAI.GetRandomTargetType(instance, doNothingProbability, ref citizen);
            var relaxType = TouristRelaxType.Any;
            var tourist_target = ConvertToTouristState(target, ref relaxType);
            tourist_target = AdjustTargetToTimeAndWeather(ref citizen, tourist_target, ref relaxType);

            var age = CitizenProxy.GetAge(ref citizen);

            if (CurrentBuildingSupportsTarget(currentBuilding, tourist_target, relaxType))
            {
                if (tourist_target == TouristState.GoToMeal)
                {
                    PlanMealEndPreview(citizenId, age, out var stayMealType);
                    if (stayMealType != MealType.None)
                    {
                        RecordPendingMeal(citizenId, currentBuilding, stayMealType);
                        var stayMealState = GetMealState(citizenId);
                        TryStartMeal(citizenId, ref stayMealState);
                        Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in building {currentBuilding} to eat {stayMealType}");
                        return;
                    }
                }

                var stayState = GetTouristStateInBuilding(tourist_target);
                if (stayState != TouristState.Unknown)
                {
                    SetTouristState(citizenId, stayState);
                }

                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in building {currentBuilding} for {tourist_target}");
                return;
            }

            switch (tourist_target)
            {
                case TouristState.LeavingCity:
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} decides to leave the city");
                    LeaveCity(instance, citizenId, ref citizen, currentBuilding);
                    break;

                case TouristState.GoShopping:
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in the city, goes shopping");
                    SetTravelState(citizenId, TouristState.GoShopping);
                    touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetShoppingReason(instance));
                    break;

                case TouristState.GoToRelax:
                    FindRelaxPlace(instance, citizenId, ref citizen, currentBuilding, relaxType);
                    break;

                case TouristState.GoToBusinessMeeting:
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in the city, goes to a business appointment");
                    SetTravelState(citizenId, TouristState.GoToBusinessMeeting);
                    touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetBusinessReason(instance));
                    break;

                case TouristState.GoToHotel:
                    HotelCheck(instance, citizenId, ref citizen, currentBuilding);
                    break;

                case TouristState.GoToMeal:
                    var plannedEnd = PlanMealEndPreview(citizenId, age, out var mealType);

                    if (mealType == MealType.None)
                    {
                        // no meal allowed right now (already eaten, snack limit, or failed snack roll)
                        relaxType = TimeInfo.IsNightTime ? TouristRelaxType.LeisureBuilding : TouristRelaxType.Any;
                        goto case TouristState.GoToRelax;
                    }

                    float searchDistance = mealType == MealType.Other ? LocalSearchDistance : LeisureSearchDistance;

                    ushort mealBuilding = buildingAI.FindActiveBuilding(
                        currentBuilding,
                        searchDistance,
                        ItemClass.Service.Commercial,
                        ItemClass.SubService.None,
                        CommercialBuildingType.Food,
                        ParkBuildingType.None,
                        plannedEnd,
                        50);

                    if (mealBuilding == 0)
                    {
                        goto case TouristState.GoToHotel;
                    }

                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} want to eat in {mealBuilding}");

                    RecordPendingMeal(citizenId, mealBuilding, mealType);
                    SetTravelState(citizenId, TouristState.GoToMeal);
                    if (!StartMovingToVisitBuilding(instance, citizenId, ref citizen, currentBuilding, mealBuilding))
                    {
                        ClearTravelState(citizenId);
                        var mealState = GetMealState(citizenId);
                        ClearCurrentMeal(citizenId, ref mealState);
                    }
                    break;
            }
        }

        private TouristState ConvertToTouristState(TouristAI.Target target, ref TouristRelaxType relaxType)
        {
            switch (target)
            {
                case TouristAI.Target.Shopping:
                    return TouristState.GoShopping;
                case TouristAI.Target.Entertainment:
                    return TouristState.GoToRelax;
                case TouristAI.Target.Business:
                    return TouristState.GoToBusinessMeeting;
                case TouristAI.Target.Nature:
                    relaxType = TouristRelaxType.Park;
                    return TouristState.GoToRelax;
                case TouristAI.Target.Nothing:
                    return TouristState.Unknown;
                case TouristAI.Target.Leaving:
                    return TouristState.LeavingCity;
                case TouristAI.Target.Hotel:
                    return TouristState.GoToHotel;
                default:
                    return TouristState.Unknown;
            }
        }

        private TouristState AdjustTargetToTimeAndWeather(ref TCitizen citizen, TouristState target, ref TouristRelaxType relaxType)
        {
            switch (target)
            {
                case TouristState.GoToRelax when relaxType == TouristRelaxType.Park:
                    break;

                case TouristState.GoToRelax:
                {
                    var age = CitizenProxy.GetAge(ref citizen);

                    if (Random.ShouldOccur(spareTimeBehavior.GetEatingOutChance(age)))
                    {
                        target = TouristState.GoToMeal;
                    }
                    else if (TimeInfo.IsNightTime)
                    {
                        relaxType = TouristRelaxType.LeisureBuilding;
                    }

                    break;
                }

                case TouristState.GoShopping:
                case TouristState.GoToBusinessMeeting:
                case TouristState.GoToMeal:
                    break;

                default:
                    return target;
            }

            uint goingOutChance = GetTouristGoingOutChance(ref citizen, target, relaxType);
            return Random.ShouldOccur(goingOutChance) ? target : TouristState.GoToHotel;
        }

        private uint GetTouristGoingOutChance(ref TCitizen citizen, TouristState target, TouristRelaxType relaxType)
        {
            var age = CitizenProxy.GetAge(ref citizen);
            switch (target)
            {
                case TouristState.GoShopping:
                    return spareTimeBehavior.GetShoppingChance(age);

                // Partying in a leisure building is not stopped by bad weather
                case TouristState.GoToRelax when WeatherInfo.IsBadWeather && relaxType != TouristRelaxType.LeisureBuilding:
                    return 0u;

                case TouristState.GoToRelax:
                    return spareTimeBehavior.GetRelaxingChance(age);

                case TouristState.GoToBusinessMeeting:
                    return spareTimeBehavior.GetBusinessAppointmentChance(age);

                case TouristState.GoToMeal:
                    return spareTimeBehavior.GetEatingOutChance(age);

                default:
                    return 100u;
            }
        }

        private bool TryTofindHotel(uint citizenId, ref TCitizen citizen)
        {
            ushort hotelBuilding = HotelManager.FindRandomHotel();
            if (hotelBuilding != 0)
            {
                CitizenProxy.SetHotel(ref citizen, citizenId, hotelBuilding, 0);
                return true;
            }
            return false;
        }

        private void HotelCheck(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding)
        {
            ushort hotelBuilding = CitizenProxy.GetHotelBuilding(ref citizen);
            if (hotelBuilding != 0 && CitizenProxy.GetLocation(ref citizen) == Citizen.Location.Hotel)
            {
                // Already in the hotel: stay there instead of starting a trip to the same building
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} is already in the hotel {hotelBuilding} and stays there");
                ClearTravelState(citizenId);
                SetTouristState(citizenId, TouristState.AtHotel);
                ReleaseInstanceInHotel(citizenId, ref citizen);
            }
            else if (hotelBuilding != 0)
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} has an hotel {hotelBuilding} and moves there because of time or weather");
                StartMovingToHotelBuilding(instance, citizenId, ref citizen, 0, hotelBuilding);
            }
            else
            {
                bool findHotel = TryTofindHotel(citizenId, ref citizen);
                if (findHotel)
                {
                    hotelBuilding = CitizenProxy.GetHotelBuilding(ref citizen);
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} found a hotel {hotelBuilding} and moves there because of time or weather");
                    StartMovingToHotelBuilding(instance, citizenId, ref citizen, currentBuilding, hotelBuilding);
                }
                else
                {
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} leaves the city because of time or weather and no hotel was found");
                    LeaveCity(instance, citizenId, ref citizen, currentBuilding);
                }
            }
        }

        private void LeaveCity(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding)
        {
            bool offerAlreadyPosted = TouristManager.GetTouristData(citizenId).ActiveTravelState == TouristState.LeavingCity;
            SetTravelState(citizenId, TouristState.LeavingCity);

            if (!offerAlreadyPosted)
            {
                touristAI.FindVisitPlace(instance, citizenId, 0, touristAI.GetLeavingReason(instance, citizenId, ref citizen));
                return;
            }

            // The leaving offer from the last update was never matched (the tourist is still here):
            // head to the nearest outgoing outside connection directly instead of posting it again.
            ushort sourceBuilding = currentBuilding != 0 ? currentBuilding : CitizenProxy.GetCurrentBuilding(ref citizen);
            ushort outsideConnection = FindNearestOutsideConnection(sourceBuilding);
            CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
            if (outsideConnection != 0 && touristAI.StartMoving(instance, citizenId, ref citizen, sourceBuilding, outsideConnection))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} leaving offer was not matched, heading to outside connection {outsideConnection}");
                return;
            }

            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} leaving offer was not matched and no outside connection could be reached, releasing the tourist");
            CitizenMgr.ReleaseCitizen(citizenId);
        }

        private static ushort FindNearestOutsideConnection(ushort sourceBuilding)
        {
            var buildingManager = Singleton<BuildingManager>.instance;
            var outsideConnections = buildingManager.GetOutsideConnections();
            var position = buildingManager.m_buildings.m_buffer[sourceBuilding].m_position;
            ushort result = 0;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < outsideConnections.m_size; ++i)
            {
                ushort connection = outsideConnections.m_buffer[i];
                ref var building = ref buildingManager.m_buildings.m_buffer[connection];
                if ((building.m_flags & Building.Flags.Outgoing) == 0)
                {
                    continue;
                }

                float distance = (building.m_position - position).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    result = connection;
                }
            }

            return result;
        }

        private bool StartMovingToVisitBuilding(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding, ushort visitBuilding)
        {
            if (visitBuilding == 0)
            {
                Log.Debug(LogCategory.Movement, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} visitBuilding is 0");
                return false;
            }

            if (currentBuilding == visitBuilding)
            {
                Log.Debug(LogCategory.Movement, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} visitBuilding and currentBuilding are the same. Setting visit place.");
                CitizenProxy.SetVisitPlace(ref citizen, citizenId, visitBuilding);
                CitizenProxy.SetLocation(ref citizen, Citizen.Location.Visit);
                RegisterTouristArrival(citizenId, ref citizen);
                return true;
            }

            CitizenProxy.SetVisitPlace(ref citizen, citizenId, visitBuilding);
            if (CitizenProxy.GetVisitBuilding(ref citizen) == 0)
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} wanted to go to visitBuilding but it is full");
                return false;
            }

            if (!touristAI.StartMoving(instance, citizenId, ref citizen, currentBuilding, visitBuilding))
            {
                CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
                if (currentBuilding == 0)
                {
                    Log.Debug(LogCategory.Movement, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} wanted to StartMoving but currentBuilding is 0");
                }
                else
                {
                    Log.Debug(LogCategory.Movement, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} wanted to StartMoving but failed to Create a citizen instance");
                }
                return false;
            }

            return true;
        }

        private void StartMovingToHotelBuilding(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding, ushort hotelBuilding)
        {
            SetTravelState(citizenId, TouristState.GoToHotel);
            if (!touristAI.StartMoving(instance, citizenId, ref citizen, currentBuilding, hotelBuilding))
            {
                ClearTravelState(citizenId);
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} is unable to move from building {currentBuilding} to the hotel {hotelBuilding}");
                return;
            }

            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} started moving from building {currentBuilding} to the hotel {hotelBuilding}");
        }

        private void ReleaseInstanceInHotel(uint citizenId, ref TCitizen citizen)
        {
            ushort instanceId = CitizenProxy.GetInstance(ref citizen);
            if (instanceId != 0 && CitizenProxy.GetLocation(ref citizen) == Citizen.Location.Hotel)
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} is in the hotel but still has instance {instanceId}, releasing it");
                Singleton<CitizenManager>.instance.ReleaseCitizenInstance(instanceId);
            }
        }

        private uint GetHotelLeaveChance() => TimeInfo.IsNightTime ? 0u : (uint)((TimeInfo.CurrentHour - Config.WakeUpHour) / 0.03f);

        private void FindRelaxPlace(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding, TouristRelaxType relaxType)
        {
            SetTravelState(citizenId, TouristState.GoToRelax);

            switch (relaxType)
            {
                // Like residents: a park nearby
                case TouristRelaxType.Park:
                    var parkBuildingType = ParkBuildingTypesManager.GetPreferredParkType(CitizenProxy.GetAge(ref citizen), Random);
                    ushort parkBuildingId = buildingAI.FindActiveBuilding(
                        currentBuilding,
                        LocalSearchDistance,
                        ItemClass.Service.Beautification,
                        ItemClass.SubService.None,
                        CommercialBuildingType.None,
                        parkBuildingType,
                        default,
                        50);

                    if (parkBuildingId == 0)
                    {
                        Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in the city, goes to a park");
                        touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetNatureReason(instance));
                        return;
                    }

                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in the city, goes to the park {parkBuildingId}");
                    if (!StartMovingToVisitBuilding(instance, citizenId, ref citizen, currentBuilding, parkBuildingId))
                    {
                        ClearTravelState(citizenId);
                    }

                    return;

                // Like residents: a leisure building at night
                case TouristRelaxType.LeisureBuilding:
                    ushort leisureBuilding = buildingAI.FindActiveBuilding(
                        currentBuilding,
                        LeisureSearchDistance,
                        ItemClass.Service.Commercial,
                        ItemClass.SubService.CommercialLeisure,
                        CommercialBuildingType.Entertainment,
                        ParkBuildingType.None,
                        default,
                        50);

                    if (leisureBuilding == 0)
                    {
                        ClearTravelState(citizenId);
                        HotelCheck(instance, citizenId, ref citizen, currentBuilding);
                        return;
                    }

                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} goes out to the leisure building {leisureBuilding}");
                    if (!StartMovingToVisitBuilding(instance, citizenId, ref citizen, currentBuilding, leisureBuilding))
                    {
                        ClearTravelState(citizenId);
                    }

                    return;

                default:
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {GetCitizenDesc(citizenId, ref citizen)} stays in the city, goes relaxing");
                    touristAI.FindVisitPlace(instance, citizenId, currentBuilding, touristAI.GetEntertainmentReason(instance));
                    return;
            }
        }

        private TouristState PickRandomCommercialIntent(uint citizenId, ref TCitizen citizen, bool isNightTime)
        {
            uint seed = citizenId ^ ((uint)TimeInfo.CurrentHour << 8) ^ (isNightTime ? 1u : 0u);
            var age = CitizenProxy.GetAge(ref citizen);
            var rand = new Randomizer(seed);

            // Daytime: Shopping 50%, Food 30%, Entertainment 20%
            // Nighttime: Food 35%, Party 35%, Shopping 30%
            int shoppingWeight = (int)spareTimeBehavior.GetShoppingChance(age);
            int foodWeight = (int)spareTimeBehavior.GetEatingOutChance(age);
            int entWeight = (int)spareTimeBehavior.GetRelaxingChance(age);

            if (isNightTime)
            {
                entWeight = Math.Max(entWeight, foodWeight); // Party gets boosted
            }

            int total = shoppingWeight + foodWeight + entWeight;
            int pick = rand.Int32((uint)total);

            if (pick < shoppingWeight)
            {
                return TouristState.GoShopping;
            }
            else if (pick < shoppingWeight + foodWeight)
            {
                return TouristState.GoToMeal;
            }
            else
            {
                return TouristState.GoToRelax;
            }
        }

        private bool BuildingSupportsIntent(TouristState intent, CommercialBuildingType type) => intent switch
        {
            TouristState.GoShopping => type.IsFlagSet(CommercialBuildingType.Shopping),
            TouristState.GoToMeal => type.IsFlagSet(CommercialBuildingType.Food),
            TouristState.GoToRelax => type.IsFlagSet(CommercialBuildingType.Entertainment),
            _ => false
        };

        private TouristState ResolveFallbackTargetFromBuilding(ItemClass.SubService subService, CommercialBuildingType type, ref TouristRelaxType relaxType)
        {
            if (subService == ItemClass.SubService.CommercialLeisure && type.IsFlagSet(CommercialBuildingType.Entertainment))
            {
                relaxType = TouristRelaxType.LeisureBuilding;
                return TouristState.GoToRelax;
            }

            if (type.IsFlagSet(CommercialBuildingType.Food))
            {
                return TouristState.GoToMeal;
            }

            if (type.IsFlagSet(CommercialBuildingType.Shopping))
            {
                return TouristState.GoShopping;
            }

            if (type.IsFlagSet(CommercialBuildingType.Entertainment))
            {
                return TouristState.GoToRelax;
            }

            return TouristState.Unknown;
        }

        private bool CurrentBuildingSupportsTarget(ushort buildingId, TouristState target, TouristRelaxType relaxType = TouristRelaxType.Any)
        {
            if (buildingId == 0)
            {
                return false;
            }

            if(CommercialBuildingTypesManager.CommercialBuildingTypeExist(buildingId))
            {
                var commercialBuildingType = CommercialBuildingTypesManager.GetCommercialBuildingType(buildingId);

                return target switch
                {
                    TouristState.GoShopping => commercialBuildingType.IsFlagSet(CommercialBuildingType.Shopping),
                    TouristState.GoToMeal => commercialBuildingType.IsFlagSet(CommercialBuildingType.Food),
                    TouristState.GoToRelax when relaxType == TouristRelaxType.LeisureBuilding =>
                        BuildingMgr.GetBuildingSubService(buildingId) == ItemClass.SubService.CommercialLeisure && commercialBuildingType.IsFlagSet(CommercialBuildingType.Entertainment),
                    TouristState.GoToRelax when relaxType == TouristRelaxType.Park => false,
                    TouristState.GoToRelax => commercialBuildingType.IsFlagSet(CommercialBuildingType.Entertainment),
                    _ => false
                };
            }

            if (ParkBuildingTypesManager.ParkBuildingTypeExist(buildingId))
            {
                var parkBuildingType = ParkBuildingTypesManager.GetParkBuildingType(buildingId);

                return target switch
                {
                    TouristState.GoToRelax => relaxType != TouristRelaxType.LeisureBuilding && parkBuildingType != ParkBuildingType.None,
                    _ => false
                };
            }

            return false;
        }

        private TouristManager.TouristData GetMealState(uint citizenId)
        {
            var state = TouristManager.GetTouristData(citizenId);
            int today = TimeInfo.Now.DayOfYear;

            if (state.Day != today)
            {
                // new day: reset history, but keep the current meal so a meal crossing midnight isn't cut
                state.Day = today;
                state.Consumed = DailyMealFlags.None;
                state.Snacks = 0;
                state.LastSnack = default;
            }

            return state;
        }

        private bool CanHaveMeal(ref TouristManager.TouristData state, MealType type) => type switch
        {
            MealType.Breakfast => (state.Consumed & DailyMealFlags.Breakfast) == 0,
            MealType.Lunch => (state.Consumed & DailyMealFlags.Lunch) == 0,
            MealType.Supper => (state.Consumed & DailyMealFlags.Supper) == 0,
            MealType.Other => state.Snacks < 2 && (state.LastSnack == default || (TimeInfo.Now - state.LastSnack).TotalHours >= 4.0),
            _ => false,
        };

        private void MarkMealConsumed(ref TouristManager.TouristData state, MealType type)
        {
            switch (type)
            {
                case MealType.Breakfast:
                    state.Consumed |= DailyMealFlags.Breakfast;
                    break;
                case MealType.Lunch:
                    state.Consumed |= DailyMealFlags.Lunch;
                    break;
                case MealType.Supper:
                    state.Consumed |= DailyMealFlags.Supper;
                    break;
                case MealType.Other:
                    state.Snacks++;
                    state.LastSnack = TimeInfo.Now;
                    break;
            }
        }

        // Pure: decides type and planned end. Writes nothing. default end = no meal.
        private DateTime PlanMealEndPreview(uint citizenId, Citizen.AgeGroup age, out MealType mealType)
        {
            mealBehavior.GetMealDataByTimeOfDay(TimeInfo.CurrentHour, out mealType, out _, out _);

            var state = GetMealState(citizenId);
            if (!CanHaveMeal(ref state, mealType))
            {
                mealType = MealType.None;
                return default;
            }

            if (mealType == MealType.Other && !Random.ShouldOccur(mealBehavior.GetSnackChance(age)))
            {
                mealType = MealType.None;
                return default;
            }

            return TimeInfo.Now.AddHours(mealBehavior.GetMealDuration(mealType));
        }

        private void RecordPendingMeal(uint citizenId, ushort building, MealType mealType)
        {
            if (mealType == MealType.None)
            {
                return;
            }

            var state = GetMealState(citizenId);
            state.Building = building;
            state.Type = mealType;
            state.End = default;
            TouristManager.SetTouristData(citizenId, state);
        }

        private bool IsEating(uint citizenId, ushort visitBuilding)
        {
            if (!TouristManager.TouristDataExist(citizenId))
            {
                return false;
            }

            var state = GetMealState(citizenId);
            if (state.Type == MealType.None || state.Building != visitBuilding)
            {
                return false;
            }

            if (!CurrentBuildingSupportsTarget(visitBuilding, TouristState.GoToMeal))
            {
                ClearCurrentMeal(citizenId, ref state);
                return false;
            }

            if (state.End == default)
            {
                // the meal was not started on arrival (e.g. loaded from an older save): start it now
                return TryStartMeal(citizenId, ref state);
            }

            if (TimeInfo.Now < state.End)
            {
                TouristManager.SetTouristData(citizenId, state);
                return true;
            }

            ClearCurrentMeal(citizenId, ref state);
            return false;
        }

        // start the meal and count it now, like MarkScheduledMealStarted
        private bool TryStartMeal(uint citizenId, ref TouristManager.TouristData state)
        {
            if (!CanHaveMeal(ref state, state.Type))
            {
                ClearCurrentMeal(citizenId, ref state);
                return false;
            }

            MarkMealConsumed(ref state, state.Type);
            state.CurrentState = TouristState.EatMeal;
            state.End = TimeInfo.Now.AddHours(mealBehavior.GetMealDuration(state.Type));
            TouristManager.SetTouristData(citizenId, state);
            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"Tourist {citizenId} started eating {state.Type}, will finish at {state.End:dd.MM.yy HH:mm}");
            return true;
        }

        private void ClearCurrentMeal(uint citizenId, ref TouristManager.TouristData state)
        {
            if (state.CurrentState is TouristState.GoToMeal or TouristState.EatMeal)
            {
                state.CurrentState = TouristState.Unknown;
            }

            state.Building = 0;
            state.Type = MealType.None;
            state.End = default;
            TouristManager.SetTouristData(citizenId, state);
        }

        private void SetTouristState(uint citizenId, TouristState touristState)
        {
            var touristData = TouristManager.GetTouristData(citizenId);
            if (touristData.CurrentState == touristState)
            {
                return;
            }

            touristData.CurrentState = touristState;
            TouristManager.SetTouristData(citizenId, touristData);
        }

        private void SetTravelState(uint citizenId, TouristState travelState)
        {
            var touristData = TouristManager.GetTouristData(citizenId);
            touristData.ActiveTravelState = travelState;
            TouristManager.SetTouristData(citizenId, touristData);
        }

        private void ClearTravelState(uint citizenId) => SetTravelState(citizenId, TouristState.Unknown);

        private TouristState GetTouristStateByBuilding(ushort building)
        {
            if (CommercialBuildingTypesManager.CommercialBuildingTypeExist(building))
            {
                var type = CommercialBuildingTypesManager.GetCommercialBuildingType(building);
                return type.IsFlagSet(CommercialBuildingType.Shopping) ? TouristState.Shopping
                    : TouristState.Relaxing;
            }

            if (ParkBuildingTypesManager.ParkBuildingTypeExist(building))
            {
                return TouristState.Relaxing;
            }

            return BuildingMgr.GetBuildingService(building) switch
            {
                ItemClass.Service.Office => TouristState.InBusinessMeeting,
                ItemClass.Service.Disaster => TouristState.InShelter,
                _ => TouristState.Relaxing,
            };
        }

        private static TouristState GetTouristStateInBuilding(TouristState target) => target switch
        {
            TouristState.GoShopping => TouristState.Shopping,
            TouristState.GoToRelax => TouristState.Relaxing,
            TouristState.GoToBusinessMeeting => TouristState.InBusinessMeeting,
            _ => TouristState.Unknown,
        };
    }
}
