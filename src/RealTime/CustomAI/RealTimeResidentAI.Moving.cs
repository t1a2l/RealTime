// RealTimeResidentAI.Moving.cs

namespace RealTime.CustomAI
{
    using System;
    using SkyTools.Tools;
    using static Constants;

    internal sealed partial class RealTimeResidentAI<TAI, TCitizen>
    {
        private bool ProcessCitizenMoving(ref CitizenSchedule schedule, uint citizenId, ref TCitizen citizen)
        {
            ushort instanceId = CitizenProxy.GetInstance(ref citizen);
            ushort vehicleId = CitizenProxy.GetVehicle(ref citizen);
            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"ProcessCitizenMoving - {GetCitizenDesc(citizenId, ref citizen)} instanceId is {instanceId} and vehicleId is {vehicleId}");

            if (instanceId == 0)
            {
                if (vehicleId == 0)
                {
                    if (CitizenProxy.GetVisitBuilding(ref citizen) != 0)
                    {
                        CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
                    }

                    if (CitizenProxy.HasFlags(ref citizen, Citizen.Flags.MovingIn))
                    {
                        CitizenMgr.ReleaseCitizen(citizenId);
                        schedule = default;
                    }
                    else
                    {
                        Log.Debug(LogCategory.State, $"Teleporting {GetCitizenDesc(citizenId, ref citizen)} back home because instance is 0 and vehicle id is 0");
                        CitizenProxy.SetLocation(ref citizen, Citizen.Location.Home);
                        CitizenProxy.SetArrested(ref citizen, isArrested: false);
                        schedule.ClearActiveTravelState();
                        schedule.CurrentState = ResidentState.AtHome;
                        schedule.Schedule(ResidentState.Unknown);
                    }
                }

                return true;
            }

            bool isEvacuating = CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Evacuating);
            if (vehicleId == 0 && !isEvacuating && CitizenMgr.IsAreaEvacuating(instanceId))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} was on the way, but the area evacuates. Finding an evacuation place.");
                schedule.CurrentState = ResidentState.Evacuating;
                return false;
            }

            if (isEvacuating)
            {
                return true;
            }

            if (schedule.Hint == ScheduleHint.OnTour)
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} quits a tour");
                schedule.Schedule(ResidentState.Unknown);
                schedule.Hint = ScheduleHint.None;
                return false;
            }

            ushort targetBuilding = CitizenMgr.GetTargetBuilding(instanceId);
            ushort workOrSchoolBuilding = CitizenProxy.GetWorkOrSchoolBuilding(ref citizen);

            bool headingToSchoolOrWork = targetBuilding == workOrSchoolBuilding;
            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} targetBuilding is {targetBuilding} and workOrSchoolBuilding is {workOrSchoolBuilding} and headingToSchoolOrWork is {headingToSchoolOrWork}");
            if (vehicleId != 0 && schedule.DepartureTime != default)
            {
                float maxTravelTime = headingToSchoolOrWork ? abandonCarRideToWorkDurationThreshold : abandonCarRideDurationThreshold;

                if ((TimeInfo.Now - schedule.DepartureTime).TotalHours > maxTravelTime)
                {
                    buildingAI.RegisterReachingTrouble(targetBuilding);
                    if (targetBuilding == CitizenProxy.GetHomeBuilding(ref citizen))
                    {
                        Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} target building is home building");
                        return true;
                    }

                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} cancels the trip because of traffic jam");
                    schedule.Schedule(ResidentState.GoToRelax);
                    schedule.Hint = ScheduleHint.RelaxNearbyOnly;
                    return false;
                }
            }

            if (headingToSchoolOrWork)
            {
                return true;
            }

            var targetService = BuildingMgr.GetBuildingService(targetBuilding);
            if (targetService == ItemClass.Service.Beautification && WeatherInfo.IsBadWeather)
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} cancels the trip to a park due to bad weather");
                schedule.Schedule(ResidentState.GoHome);
                return false;
            }

            if (!buildingAI.IsBuildingWorking(targetBuilding))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} cancels the trip to a building because it is closed");
                schedule.Schedule(ResidentState.GoToRelax);
                schedule.Hint = ScheduleHint.RelaxNearbyOnly;
                return false;
            }

            return true;
        }

        private ushort MoveToCommercialBuilding(TAI instance, uint citizenId, ref TCitizen citizen, float distance, CommercialBuildingType buildingType, DateTime requiredOpenUntil)
        {
            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);
            if (currentBuilding == 0)
            {
                return 0;
            }

            ushort foundBuilding = buildingAI.FindActiveBuilding(
                currentBuilding,
                distance,
                ItemClass.Service.Commercial,
                ItemClass.SubService.None,
                buildingType,
                ParkBuildingType.None,
                requiredOpenUntil,
                50);

            if (foundBuilding == 0)
            {
                Log.Debug(LogCategory.Movement, $"MoveToCommercialBuilding - Citizen {citizenId} didn't find any visitable commercial buildings nearby");
                return 0;
            }

            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"MoveToCommercialBuilding - Citizen {citizenId} moving to visit commercial building {foundBuilding}");
            if (StartMovingToVisitBuilding(instance, citizenId, ref citizen, foundBuilding))
            {
                ushort homeBuilding = CitizenProxy.GetHomeBuilding(ref citizen);
                uint homeUnit = BuildingMgr.GetCitizenUnit(homeBuilding);
                uint citizenUnit = CitizenProxy.GetContainingUnit(ref citizen, citizenId, homeUnit, CitizenUnit.Flags.Home);
                if (citizenUnit != 0)
                {
                    CitizenMgr.ModifyUnitGoods(citizenUnit, ShoppingGoodsAmount);
                }

                return foundBuilding;
            }

            return 0;
        }

        private ushort MoveToCafeteriaBuilding(TAI instance, uint citizenId, ref TCitizen citizen, float distance, DateTime requiredOpenUntil)
        {
            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);
            if (currentBuilding == 0)
            {
                return 0;
            }

            ushort foundBuilding = buildingAI.FindActiveCafeteria(currentBuilding, distance, requiredOpenUntil);
            if (foundBuilding == 0)
            {
                Log.Debug(LogCategory.Movement, $"MoveToCafeteriaBuilding - Citizen {citizenId} didn't find any cafeteria buildings nearby");
            }

            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"MoveToCafeteriaBuilding - Citizen {citizenId} moving to visit cafeteria building {foundBuilding} to eat");
            return StartMovingToVisitBuilding(instance, citizenId, ref citizen, foundBuilding) ? foundBuilding : (ushort)0;
        }

        private ushort MoveToLeisureBuilding(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding)
        {
            ushort leisureBuilding = buildingAI.FindActiveBuilding(
                currentBuilding,
                LeisureSearchDistance,
                ItemClass.Service.Commercial,
                ItemClass.SubService.CommercialLeisure,
                CommercialBuildingType.Entertainment,
                ParkBuildingType.None,
                default,
                50);

            Log.Debug(LogCategory.Movement, TimeInfo.Now, $"MoveToLeisureBuilding - Citizen {citizenId} moving to visit leisure building {leisureBuilding}");
            return StartMovingToVisitBuilding(instance, citizenId, ref citizen, leisureBuilding) ? leisureBuilding : (ushort)0;
        }

        private bool StartMovingToVisitBuilding(TAI instance, uint citizenId, ref TCitizen citizen, ushort visitBuilding)
        {
            if (visitBuilding == 0)
            {
                Log.Debug(LogCategory.Movement, $"Citizen {citizenId} visitBuilding is 0");
                return false;
            }

            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);

            if (currentBuilding == visitBuilding)
            {
                Log.Debug(LogCategory.Movement, $"Citizen {citizenId} visitBuilding and currentBuilding are the same. Setting visit place as current location.");
                CitizenProxy.SetVisitPlace(ref citizen, citizenId, visitBuilding);
                CitizenProxy.SetLocation(ref citizen, Citizen.Location.Visit);
                return true;
            }

            CitizenProxy.SetVisitPlace(ref citizen, citizenId, visitBuilding);
            if (CitizenProxy.GetVisitBuilding(ref citizen) == 0)
            {
                Log.Debug(LogCategory.Movement, $"Citizen {GetCitizenDesc(citizenId, ref citizen)} wanted to go to visitBuilding but it is full");
                return false;
            }

            if (!residentAI.StartMoving(instance, citizenId, ref citizen, currentBuilding, visitBuilding))
            {
                CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
                if(currentBuilding == 0)
                {
                    Log.Debug(LogCategory.Movement, $"Citizen {GetCitizenDesc(citizenId, ref citizen)} wanted to StartMoving but currentBuilding is 0");
                }
                else
                {
                    Log.Debug(LogCategory.Movement, $"Citizen {GetCitizenDesc(citizenId, ref citizen)} wanted to StartMoving but failed to Create a citizen instance");
                }  
                return false;
            }

            return true;
        }
    }
}
