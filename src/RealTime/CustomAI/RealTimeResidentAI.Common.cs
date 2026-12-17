// RealTimeResidentAI.Common.cs

namespace RealTime.CustomAI
{
    using System;
    using System.Collections.Generic;
    using ColossalFramework;
    using RealTime.Managers;
    using SkyTools.Tools;
    using static Constants;

    internal sealed partial class RealTimeResidentAI<TAI, TCitizen>
    {
        private DateTime todayWakeUp;

        private readonly uint[] familyBuffer = new uint[4];

        private enum ScheduleAction
        {
            Ignore,
            ProcessTransition,
            ProcessState,
        }

        private void ProcessCitizenDead(TAI instance, uint citizenId, ref TCitizen citizen)
        {
            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);
            switch (CitizenProxy.GetLocation(ref citizen))
            {
                case Citizen.Location.Home when currentBuilding != 0:
                    CitizenProxy.SetWorkplace(ref citizen, citizenId, 0);
                    CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
                    break;

                case Citizen.Location.Work when currentBuilding != 0:
                    CitizenProxy.SetHome(ref citizen, citizenId, 0);
                    CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
                    break;

                case Citizen.Location.Visit when currentBuilding != 0:
                    CitizenProxy.SetHome(ref citizen, citizenId, 0);
                    CitizenProxy.SetWorkplace(ref citizen, citizenId, 0);

                    if (BuildingMgr.GetBuildingService(CitizenProxy.GetVisitBuilding(ref citizen)) == ItemClass.Service.HealthCare)
                    {
                        return;
                    }

                    break;

                case Citizen.Location.Moving when CitizenProxy.GetVehicle(ref citizen) != 0:
                    CitizenProxy.SetHome(ref citizen, citizenId, 0);
                    CitizenProxy.SetWorkplace(ref citizen, citizenId, 0);
                    CitizenProxy.SetVisitPlace(ref citizen, citizenId, 0);
                    return;

                default:
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is released because of death");
                    residentSchedules[citizenId] = default;
                    CitizenMgr.ReleaseCitizen(citizenId);
                    return;
            }

            residentAI.FindHospital(instance, citizenId, currentBuilding, TransferManager.TransferReason.Dead);
            Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is dead, body should get serviced");
        }

        private bool ProcessCitizenArrested(ref TCitizen citizen)
        {
            switch (CitizenProxy.GetLocation(ref citizen))
            {
                case Citizen.Location.Moving:
                    return false;
                case Citizen.Location.Visit
                    when BuildingMgr.GetBuildingService(CitizenProxy.GetVisitBuilding(ref citizen)) == ItemClass.Service.PoliceDepartment
                    && BuildingMgr.GetBuildingSubService(CitizenProxy.GetVisitBuilding(ref citizen)) != ItemClass.SubService.PoliceDepartmentBank:
                    return true;
            }

            CitizenProxy.SetArrested(ref citizen, isArrested: false);
            return false;
        }

        private bool ProcessCitizenSick(TAI instance, uint citizenId, ref TCitizen citizen)
        {
            var currentLocation = CitizenProxy.GetLocation(ref citizen);
            if (currentLocation == Citizen.Location.Moving)
            {
                return false;
            }

            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);

            if (currentLocation != Citizen.Location.Home && currentBuilding == 0)
            {
                Log.Debug(LogCategory.State, $"Teleporting {GetCitizenDesc(citizenId, ref citizen)} back home because they are sick but no building is specified");
                CitizenProxy.SetLocation(ref citizen, Citizen.Location.Home);
                return true;
            }

            if (currentLocation != Citizen.Location.Home && CitizenProxy.GetVehicle(ref citizen) != 0)
            {
                return true;
            }

            if (currentLocation == Citizen.Location.Home && CitizenProxy.GetHealth(ref citizen) >= SickRestAtHomeMinHealth)
            {
                if (Random.ShouldOccur(SickRecoverAtHomeChance))
                {
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} was sick, but got better after resting at home");
                    CitizenProxy.SetSick(ref citizen, isSick: false);
                    return false;
                }

                if (!Random.ShouldOccur(SickSeekCareAtHomeChance))
                {
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is sick and resting at home");
                    return true;
                }
            }

            if (currentLocation == Citizen.Location.Visit)
            {
                ushort visitBuilding = CitizenProxy.GetVisitBuilding(ref citizen);
                switch (BuildingMgr.GetBuildingService(visitBuilding))
                {
                    case ItemClass.Service.HealthCare:
                        UpdateSickStateOnVisitingHealthcare(citizenId, visitBuilding, ref citizen);
                        return true;

                    case ItemClass.Service.Disaster when !BuildingMgr.BuildingHasFlags(visitBuilding, Building.Flags.Downgrading):
                        return true;
                }
            }

            if ((currentLocation == Citizen.Location.Work || currentLocation == Citizen.Location.Visit)
                && ProcessCitizenSickAwayFromHome(instance, citizenId, ref citizen, currentBuilding))
            {
                return true;
            }

            Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is sick, trying to get to a hospital");
            residentAI.FindHospital(instance, citizenId, currentBuilding, TransferManager.TransferReason.Sick);
            return true;
        }

        private void TryGetSickAtWorkOrSchool(ref CitizenSchedule schedule, uint citizenId, ref TCitizen citizen)
        {
            if (schedule.CurrentState != ResidentState.AtWork && schedule.CurrentState != ResidentState.AtSchool
                || CitizenProxy.GetLocation(ref citizen) != Citizen.Location.Work
                || CitizenProxy.IsSick(ref citizen)
                || !Random.ShouldOccurPrecise(SickAtWorkOrSchoolChance)
                || !Singleton<UnlockManager>.instance.Unlocked(ItemClass.Service.HealthCare))
            {
                return;
            }

            CitizenProxy.SetSick(ref citizen, isSick: true);
            Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} got sick at {schedule.CurrentState}");
        }

        private bool ProcessCitizenSickAwayFromHome(TAI instance, uint citizenId, ref TCitizen citizen, ushort currentBuilding)
        {
            // Returning false lets the vanilla logic call for an ambulance (or helicopter).
            int choice = Random.GetRandomValue(99u);
            if (choice < SickGoHomeChance && CitizenProxy.GetHomeBuilding(ref citizen) != 0)
            {
                Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is sick away from home and goes home early");
                DoScheduledHome(ref residentSchedules[citizenId], instance, citizenId, ref citizen);
                return true;
            }

            if (choice < SickGoHomeChance + SickWalkToClinicChance && Singleton<UnlockManager>.instance.Unlocked(ItemClass.Service.HealthCare))
            {
                Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is sick away from home and walks to a nearby clinic");
                TransferMgr.AddOutgoingOfferFromBuilding(citizenId, currentBuilding, TransferManager.TransferReason.Sick);
                return true;
            }

            return false;
        }

        private void DoScheduledEvacuation(ref CitizenSchedule schedule, TAI instance, uint citizenId, ref TCitizen citizen)
        {
            schedule.Schedule(ResidentState.Unknown);
            ushort building = CitizenProxy.GetCurrentBuilding(ref citizen);
            if (building == 0)
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is trying to find a shelter from current position");
                TransferMgr.AddOutgoingOfferFromCurrentPosition(citizenId, residentAI.GetEvacuationReason(instance, 0));
            }
            else
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is trying to find a shelter from {building}");
                residentAI.FindEvacuationPlace(instance, citizenId, building, residentAI.GetEvacuationReason(instance, building));
            }
        }

        private bool ProcessCitizenInShelter(ref CitizenSchedule schedule, ref TCitizen citizen, bool noReschedule)
        {
            ushort shelter = CitizenProxy.GetVisitBuilding(ref citizen);
            if (BuildingMgr.BuildingHasFlags(shelter, Building.Flags.Downgrading))
            {
                CitizenProxy.RemoveFlags(ref citizen, Citizen.Flags.Evacuating);
                return true;
            }

            if (schedule.ScheduledState != ResidentState.Unknown && !noReschedule)
            {
                schedule.Schedule(ResidentState.Unknown);
            }

            return false;
        }

        private ScheduleAction UpdateCitizenState(uint citizenId, ref TCitizen citizen, ref CitizenSchedule schedule)
        {
            if (schedule.CurrentState == ResidentState.Ignored)
            {
                return ScheduleAction.Ignore;
            }

            if (CitizenProxy.HasFlags(ref citizen, Citizen.Flags.DummyTraffic))
            {
                schedule.CurrentState = ResidentState.Ignored;
                Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} CurrentState is {schedule.CurrentState}");
                return ScheduleAction.Ignore;
            }

            var location = CitizenProxy.GetLocation(ref citizen);
            Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} location is {location}");
            if (location == Citizen.Location.Moving)
            {
                if (CitizenMgr.InstanceHasFlags(
                    CitizenProxy.GetInstance(ref citizen),
                    CitizenInstance.Flags.OnTour | CitizenInstance.Flags.TargetIsNode,
                    all: true))
                {
                    schedule.Hint = ScheduleHint.OnTour;
                }

                schedule.CurrentState = ResidentState.InTransition;
                Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} location is {location} and CurrentState is {schedule.CurrentState}");
                return ScheduleAction.ProcessTransition;
            }

            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);
            if (currentBuilding == 0)
            {
                schedule.CurrentState = ResidentState.Unknown;
                Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} currentBuilding is {currentBuilding} and CurrentState is {schedule.CurrentState}");
                return ScheduleAction.ProcessState;
            }

            if (BuildingMgr.BuildingHasFlags(currentBuilding, Building.Flags.Evacuating))
            {
                schedule.CurrentState = ResidentState.Evacuating;
                Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} is Evacuating, CurrentState is {schedule.CurrentState}");
                return ScheduleAction.ProcessState;
            }

            var buildingService = BuildingMgr.GetBuildingService(currentBuilding);
            Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} current building is {currentBuilding} with service {buildingService}");
            Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} last scheduled state is {schedule.LastScheduledState}");
            switch (location)
            {
                case Citizen.Location.Home:
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} location is {location}");
                    schedule.CurrentState = ResidentState.AtHome;
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} CurrentState is {schedule.CurrentState}");
                    return ScheduleAction.ProcessState;

                case Citizen.Location.Work:
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} location is {location}");
                    if (CitizenProxy.GetVisitBuilding(ref citizen) == currentBuilding && schedule.WorkStatus != WorkStatus.Working)
                    {
                        // A citizen may visit their own work building (e.g. shopping),
                        // but the game sets the location to 'work' even if the citizen visits the building.
                        Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} visits {currentBuilding} which is also their work building but they are visiting it");
                        goto case Citizen.Location.Visit;
                    }

                    switch (buildingService)
                    {
                        case ItemClass.Service.Electricity:
                        case ItemClass.Service.Water:
                        case ItemClass.Service.HealthCare:
                        case ItemClass.Service.PoliceDepartment:
                        case ItemClass.Service.FireDepartment:
                        case ItemClass.Service.Disaster:
                            if (BuildingMgr.IsAreaEvacuating(currentBuilding))
                            {
                                schedule.CurrentState = ResidentState.InShelter;
                                Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} is Evacuating, CurrentState is {schedule.CurrentState}");
                                return ScheduleAction.ProcessState;
                            }

                            break;
                    }

                    if (CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Student))
                    {
                        schedule.CurrentState = ResidentState.AtSchool;
                        Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} is at school");
                    }
                    else
                    {
                        schedule.CurrentState = ResidentState.AtWork;
                        Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} is at work");
                    }
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} CurrentState is {schedule.CurrentState}");
                    return ScheduleAction.ProcessState;

                case Citizen.Location.Visit:
                    // Do not infer Shopping/Relaxing/EatMeal/Bank/PostOffice from LastScheduledState here.
                    // Those transitions are committed in RegisterCitizenArrival based on ActiveTravelState.
                    // Just set a generic visiting state.
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} at Visit, building {currentBuilding}, ActiveTravelState={schedule.ActiveTravelState}, CurrentState(before)={schedule.CurrentState}");
                    if (schedule.CurrentState == ResidentState.Unknown || schedule.CurrentState == ResidentState.Ignored)
                    {
                        schedule.CurrentState = ResidentState.Visiting;
                        Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} CurrentState set to Visiting (fallback)");
                    }
                    else
                    {
                        Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} CurrentState kept as {schedule.CurrentState}");
                    } 
                    return ScheduleAction.ProcessState;
            }

            return ScheduleAction.Ignore;
        }

        private bool UpdateCitizenSchedule(ref CitizenSchedule schedule, uint citizenId, ref TCitizen citizen)
        {
            ushort workBuilding = 0, schoolBuilding = 0;
            // If the game changed the work/school building, we have to update the work shifts class time first
            if (CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Student))
            {
                schoolBuilding = CitizenProxy.GetWorkOrSchoolBuilding(ref citizen);
                if (schedule.SchoolBuilding != schoolBuilding)
                {
                    schedule.SchoolBuilding = schoolBuilding;
                    schoolBehavior.UpdateSchoolClass(ref schedule, CitizenProxy.GetAge(ref citizen));
                    if (schedule.CurrentState == ResidentState.AtSchool && schedule.ScheduledStateTime == default)
                    {
                        // When enabling for an existing game, the citizens that are studying have no schedule yet
                        schedule.Schedule(ResidentState.Unknown, TimeInfo.Now.FutureHour(schedule.SchoolClassEndTime));
                    }
                    else if (schedule.SchoolBuilding == 0 && (schedule.ScheduledState == ResidentState.GoToSchool || schedule.SchoolStatus == SchoolStatus.Studying))
                    {
                        // This is for the case when the citizen stop studying while in school
                        schedule.Schedule(ResidentState.Unknown);
                    }
                    else if (schedule.SchoolBuilding != 0 && schedule.ScheduledState == ResidentState.GoToSchool)
                    {
                        // This is for the case when the school was updated but the citizen is still going to school according to the old schedule
                        schedule.Schedule(ResidentState.Unknown);
                    }

                    schedule.WorkBuilding = 0;
                    Log.Debug(LogCategory.Schedule, $"Updated school class for citizen {citizenId}: school class {schedule.SchoolClass}, {schedule.SchoolClassStartTime} - {schedule.SchoolClassEndTime}");
                }
            }
            else
            {
                workBuilding = CitizenProxy.GetWorkOrSchoolBuilding(ref citizen);
                // workplace was changed or removed while working
                if (schedule.WorkBuilding != workBuilding || workBuilding == 0 && schedule.WorkShift != WorkShift.Unemployed)
                {
                    schedule.WorkBuilding = workBuilding;
                    int chosenWorkShiftIndex = SetWorkShiftIndex(workBuilding);
                    workBehavior.UpdateWorkShift(ref schedule, CitizenProxy.GetAge(ref citizen), chosenWorkShiftIndex);   
                    if (schedule.CurrentState == ResidentState.AtWork && schedule.ScheduledStateTime == default)
                    {
                        // When enabling for an existing game, the citizens that are working have no schedule yet
                        schedule.Schedule(ResidentState.Unknown, TimeInfo.Now.FutureHour(schedule.WorkShiftEndTime));
                    }
                    else if (schedule.WorkBuilding == 0 && (schedule.ScheduledState == ResidentState.GoToWork || schedule.WorkStatus == WorkStatus.Working))
                    {
                        // This is for the case when the citizen becomes unemployed while at work
                        schedule.Schedule(ResidentState.Unknown);
                    }
                    else if (schedule.WorkBuilding != 0 && schedule.ScheduledState == ResidentState.GoToWork)
                    {
                        // This is for the case when the workplace was updated but the citizen is still going to work according to the old schedule
                        schedule.Schedule(ResidentState.Unknown);
                    }

                    Log.Debug(LogCategory.Schedule, $"Updated work shift for citizen {citizenId}: work shift {schedule.ShiftIndex}, {schedule.WorkShiftStartTime} - {schedule.WorkShiftEndTime}");
                    schedule.SchoolBuilding = 0;
                    if (schedule.ScheduledState == ResidentState.GoToSchool)
                    {
                        // This is for the case when the citizen is going to school but the school was updated and the citizen is still going to school according to the old schedule
                        schedule.Schedule(ResidentState.Unknown);
                    }
                }
            }

            // citizen was an event worker and event has finished, fire worker
            if(schedule.WorkBuilding != 0 && schedule.WorkShift == WorkShift.Event && schedule.ScheduledState != ResidentState.GoToWork)
            {
                var buildingEvent = EventMgr.GetCityEvent(schedule.WorkBuilding);
                if(buildingEvent != null && TimeInfo.CurrentHour > schedule.WorkShiftEndTime)
                {
                    CitizenProxy.SetWorkplace(ref citizen, citizenId, 0);
                }
            }

            NormalizeVacationStatus(ref schedule, ref citizen);

            Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen {citizenId} CurrentState is {schedule.CurrentState}, ScheduledState is {schedule.ScheduledState}, ScheduledStateTime is {schedule.ScheduledStateTime:dd.MM.yy HH:mm}");

            if (schedule.ScheduledState != ResidentState.Unknown)
            {
                return false;
            }

            if (CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Student))
            {
                if (schedule.SchoolStatus == SchoolStatus.Studying)
                {
                    schedule.SchoolStatus = SchoolStatus.None;
                }
            }
            else
            {
                if (schedule.WorkStatus == WorkStatus.Working)
                {
                    schedule.WorkStatus = WorkStatus.None;
                }
            }

            Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Scheduling for {GetCitizenDesc(citizenId, ref citizen)}...");

            var nextActivityTime = todayWakeUp;
            if(CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Student))
            {
                schedule.WorkStatus = WorkStatus.None;
                if (schedule.CurrentState != ResidentState.AtSchool && schoolBuilding != 0 && schedule.SchoolStatus != SchoolStatus.OnVacation)
                {
                    if (ScheduleSchool(ref schedule, ref citizen))
                    {
                        return true;
                    }

                    if (schedule.ScheduledStateTime > nextActivityTime)
                    {
                        nextActivityTime = schedule.ScheduledStateTime;
                    }
                }
            }
            else
            {
                schedule.SchoolStatus = SchoolStatus.None;
                if (schedule.CurrentState != ResidentState.AtWork && workBuilding != 0 && schedule.WorkStatus != WorkStatus.OnVacation)
                {
                    if (ScheduleWork(ref schedule, ref citizen))
                    {
                        return true;
                    }

                    if (schedule.ScheduledStateTime > nextActivityTime)
                    {
                        nextActivityTime = schedule.ScheduledStateTime;
                    }
                }
            }

            if (ScheduleHobby(ref schedule, citizenId, ref citizen))
            {
                return true;
            }

            if (ShouldStayHomeUntilMorning(ref schedule))
            {
                schedule.Schedule(ResidentState.Unknown, GetNextWakeUpTime());
                return true;
            }

            if (TryScheduleVisit(ref schedule, citizenId, ref citizen))
            {
                return true;
            }

            if (schedule.CurrentState == ResidentState.AtHome)
            {
                if (Random.ShouldOccur(StayHomeAllDayChance))
                {
                    if (nextActivityTime < TimeInfo.Now)
                    {
                        nextActivityTime = todayWakeUp.FutureHour(Config.WakeUpHour);
                    }
                }
                else
                {
                    nextActivityTime = default;
                }

                if (nextActivityTime <= TimeInfo.Now)
                {
                    Log.Debug(LogCategory.Schedule, "  - Schedule idle until next scheduling run");
                }
                else
                {
                    Log.Debug(LogCategory.Schedule, $"  - Schedule idle until {nextActivityTime}");
                }

                schedule.Schedule(ResidentState.Unknown, nextActivityTime);
            }
            else
            {
                Log.Debug(LogCategory.Schedule, "  - Schedule moving home");
                schedule.Schedule(ResidentState.GoHome);
            }

            return true;
        }

        private void ExecuteCitizenSchedule(ref CitizenSchedule schedule, TAI instance, uint citizenId, ref TCitizen citizen, bool noReschedule)
        {
            if (ProcessCurrentState(ref schedule, instance, citizenId, ref citizen, noReschedule)
                && schedule.ScheduledState == ResidentState.Unknown
                && !noReschedule)
            {
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} will re-schedule now");

                // If the state processing changed the schedule, we need to update it
                UpdateCitizenSchedule(ref schedule, citizenId, ref citizen);
            }

            if (TimeInfo.Now < schedule.ScheduledStateTime)
            {
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} ScheduledStateTime is {schedule.ScheduledStateTime:dd.MM.yy HH:mm}");
                return;
            }

            if (schedule.CurrentState == ResidentState.AtHome
                && schedule.ScheduledState != ResidentState.GoToShelter
                && IsCitizenVirtual(instance, ref citizen, ShouldRealizeCitizen))
            {
                Log.Debug(LogCategory.Simulation, $" *** Citizen {citizenId} is virtual this time");
                schedule.Schedule(ResidentState.Unknown);
                return;
            }           

            bool executed = false;
            switch (schedule.ScheduledState)
            {
                case ResidentState.GoHome when schedule.CurrentState != ResidentState.AtHome:
                    DoScheduledHome(ref schedule, instance, citizenId, ref citizen);
                    return;

                case ResidentState.GoToWork when schedule.CurrentState != ResidentState.AtWork:
                    DoScheduledWork(ref schedule, instance, citizenId, ref citizen);
                    return;

                case ResidentState.GoToSchool when schedule.CurrentState != ResidentState.AtSchool:
                    DoScheduledSchool(ref schedule, instance, citizenId, ref citizen);
                    return;

                case ResidentState.GoToMeal when schedule.CurrentState != ResidentState.EatMeal:
                    executed = DoScheduledMeal(ref schedule, instance, citizenId, ref citizen);
                    break;

                case ResidentState.GoShopping:
                    executed = DoScheduledShopping(ref schedule, instance, citizenId, ref citizen);
                    break;

                case ResidentState.GoToRelax:
                    executed = DoScheduledRelaxing(ref schedule, instance, citizenId, ref citizen);
                    break;

                case ResidentState.GoToBank:
                    executed = DoScheduledBankVisit(ref schedule, instance, citizenId, ref citizen);
                    break;

                case ResidentState.GoToPostOffice:
                    executed = DoScheduledPostOfficeVisit(ref schedule, instance, citizenId, ref citizen);
                    break;

                case ResidentState.GoToHobby when schedule.CurrentState != ResidentState.AtHobby:
                    executed = DoScheduledHobby(ref schedule, instance, citizenId, ref citizen);
                    break;

                case ResidentState.GoToShelter when schedule.CurrentState != ResidentState.InShelter:
                    DoScheduledEvacuation(ref schedule, instance, citizenId, ref citizen);
                    return;

                default:
                    return;
            }

            if (!executed)
            {
                if(schedule.Hint == ScheduleHint.WorkOrSchoolRelatedMeal && (schedule.CurrentState == ResidentState.AtSchool || schedule.CurrentState == ResidentState.AtWork))
                {
                    DateTime endTime = default;
                    if(schedule.CurrentState == ResidentState.AtSchool)
                    {
                        endTime = TimeInfo.Now.FutureHour(schedule.SchoolClassEndTime);
                    }
                    else if (schedule.CurrentState == ResidentState.AtWork)
                    {
                        endTime = TimeInfo.Now.FutureHour(schedule.WorkShiftEndTime);
                    }
                    schedule.Hint = ScheduleHint.None;
                    schedule.Schedule(ResidentState.Unknown, endTime);
                    Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} at work/school but unable to go to eat, staying at work/school until endtime");
                    return;
                }

                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} failed to execute scheduled state {schedule.ScheduledState}, rescheduling");
                schedule.Schedule(ResidentState.Unknown);
                if(schedule.CurrentState == ResidentState.AtSchool || schedule.CurrentState == ResidentState.AtWork || schedule.CurrentState == ResidentState.InShelter)
                {
                    Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is at school/work/shelter, going home");
                    DoScheduledHome(ref schedule, instance, citizenId, ref citizen);
                }
            }
        }

        private bool ProcessCurrentState(ref CitizenSchedule schedule, TAI instance, uint citizenId, ref TCitizen citizen, bool noReschedule)
        {
            switch (schedule.CurrentState)
            {
                case ResidentState.AtHome:
                    return RescheduleAtHome(ref schedule, citizenId, ref citizen, noReschedule);

                case ResidentState.Shopping:
                    return ProcessCitizenShopping(ref schedule, citizenId, ref citizen, noReschedule);

                case ResidentState.Relaxing:
                    return ProcessCitizenRelaxing(ref schedule, citizenId, ref citizen, noReschedule);

                case ResidentState.AtBank:
                case ResidentState.AtPostOffice:
                case ResidentState.Visiting:
                    return ProcessCitizenVisit(ref schedule, instance, citizenId, ref citizen, noReschedule);

                case ResidentState.InShelter:
                    return ProcessCitizenInShelter(ref schedule, ref citizen, noReschedule);
            }

            return false;
        }

        private bool ShouldRealizeCitizen(TAI ai) => residentAI.DoRandomMove(ai);

        private void UpdateSickStateOnVisitingHealthcare(uint citizenId, ushort buildingId, ref TCitizen citizen)
        {
            var citizenAge = CitizenProxy.GetAge(ref citizen);
            if ((citizenAge == Citizen.AgeGroup.Child || citizenAge == Citizen.AgeGroup.Teen) && BuildingMgr.IsBuildingAIOfType<ChildcareAI>(buildingId)
                || citizenAge == Citizen.AgeGroup.Senior && BuildingMgr.IsBuildingAIOfType<EldercareAI>(buildingId))
            {
                if (CitizenProxy.GetHealth(ref citizen) > Random.GetRandomValue(100u))
                {
                    Log.Debug(LogCategory.State, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} was sick, but got healed in a child or elder care building");
                    CitizenProxy.SetSick(ref citizen, isSick: false);
                }
            }
        }

        private int SetWorkShiftIndex(ushort workBuildingId)
        {
            if (workBuildingId == 0)
            {
                return -1;
            }

            var workTime = GetOrCreateWorkTime(workBuildingId);

            if (workTime.WorkShifts == null || workTime.WorkShifts.Length == 0)
            {
                return -1;
            }

            return GetBalancedShiftIndex(workBuildingId, workTime);
        }

        private int GetBalancedShiftIndex(ushort workBuildingId, BuildingWorkTimeManager.WorkTime workTime)
        {
            uint[] workForce = buildingAI.GetBuildingWorkForce(workBuildingId);

            int[] citizenPerShift = new int[workTime.WorkShifts.Length];

            foreach (uint citizenId in workForce)
            {
                var schedule = GetCitizenSchedule(citizenId);

                if (schedule.WorkShift == WorkShift.Assigned && schedule.ShiftIndex >= 0 && schedule.ShiftIndex < citizenPerShift.Length)
                {
                    citizenPerShift[schedule.ShiftIndex]++;
                }
            }

            int leastPopulatedIndex = 0;

            for (int i = 1; i < citizenPerShift.Length; i++)
            {
                if (citizenPerShift[i] < citizenPerShift[leastPopulatedIndex])
                {
                    leastPopulatedIndex = i;
                }
            }

            return leastPopulatedIndex;
        }

        private BuildingWorkTimeManager.WorkTime GetOrCreateWorkTime(ushort workBuildingId)
        {
            if (!BuildingWorkTimeManager.BuildingWorkTimeExist(workBuildingId))
            {
                if (!BuildingWorkTimeManager.ShouldHaveBuildingWorkTime(workBuildingId))
                {
                    return default;
                }
                return BuildingWorkTimeManager.CreateBuildingWorkTime(workBuildingId, BuildingManager.instance.m_buildings.m_buffer[workBuildingId].Info);
            }
            else
            {
                return BuildingWorkTimeManager.GetBuildingWorkTime(workBuildingId);
            }
        }

        private void ProcessVacation(uint citizenId)
        {
            ref var schedule = ref residentSchedules[citizenId];
            var citizen = CitizenManager.instance.m_citizens.m_buffer[citizenId];

            if (IsOnVacation(schedule))
            {
                ProcessExistingVacation(citizenId, ref schedule);
                return;
            }

            if (!CanGoOnVacation(citizenId))
            {
                Log.Debug(LogCategory.State, $"The citizen {citizenId} cannot go on vacation");
                return;
            }

            StartVacation(citizenId, ref schedule, ref citizen);
        }

        private void ProcessExistingVacation(uint citizenId, ref CitizenSchedule schedule)
        {
            if (schedule.VacationDaysLeft == 0)
            {
                EndVacation(citizenId, ref schedule);
                Log.Debug(LogCategory.State, $"The citizen {citizenId} has finished their vacation");
                return;
            }

            if (!IsVacationWindow())
            {
                Log.Debug(LogCategory.State, $"Citizen {citizenId}'s vacation cannot end because the current time is outside the midnight-to-2am window.");
                return;
            }

            --schedule.VacationDaysLeft;
            Log.Debug(LogCategory.State, $"The citizen {citizenId} has {schedule.VacationDaysLeft} vacation days left");

            if (schedule.VacationDaysLeft == 0)
            {
                EndVacation(citizenId, ref schedule);
                Log.Debug(LogCategory.State, $"The citizen {citizenId} has finished their vacation");
            }
        }

        private bool CanGoOnVacation(uint citizenId)
        {
            if (!IsVacationWindow())
            {
                Log.Debug(LogCategory.State, $"Citizen {citizenId} cannot go on vacation because the current time is outside the midnight-to-2am window.");
                return false;
            }

            ref var schedule = ref residentSchedules[citizenId];
            var citizen = CitizenManager.instance.m_citizens.m_buffer[citizenId];

            bool isStudent = (citizen.m_flags & Citizen.Flags.Student) != 0;

            if (isStudent)
            {
                return CanStudentGoOnVacation(citizenId, ref schedule);
            }

            return CanWorkerGoOnVacation(citizenId, ref schedule);
        }

        private void StartVacation(uint citizenId, ref CitizenSchedule schedule, ref Citizen citizen)
        {
            int days = 1 + Random.GetRandomValue(Config.MaxVacationLength - 1);

            schedule.VacationDaysLeft = (byte)days;

            if ((citizen.m_flags & Citizen.Flags.Student) != 0)
            {
                schedule.SchoolStatus = SchoolStatus.OnVacation;

                Log.Debug(LogCategory.State, $"Student citizen {citizenId} is on vacation for {days} days.");
            }
            else
            {
                schedule.WorkStatus = WorkStatus.OnVacation;

                Log.Debug(LogCategory.State, $"Worker citizen {citizenId} is on vacation for {days} days.");
            }

            TryStartFamilyVacation(citizenId, days);
        }

        private void TryStartFamilyVacation(uint citizenId, int days)
        {
            if (!Random.ShouldOccur(FamilyVacationChance))
            {
                Log.Debug(LogCategory.State, $"Citizen {citizenId} is going on vacation alone.");
                return;
            }

            if (!CitizenMgr.TryGetFamily(citizenId, familyBuffer))
            {
                Log.Debug(LogCategory.State, $"Citizen {citizenId} has no family available for a group vacation.");
                return;
            }

            for (int i = 0; i < familyBuffer.Length; i++)
            {
                uint familyMemberId = familyBuffer[i];

                if (familyMemberId == 0 || familyMemberId == citizenId)
                {
                    continue;
                }

                if (!CanGoOnVacation(familyMemberId))
                {
                    Log.Debug(LogCategory.State, $"Family member {familyMemberId} cannot join the vacation.");
                    continue;
                }

                ref var familySchedule = ref residentSchedules[familyMemberId];

                ref var familyCitizen = ref CitizenManager.instance.m_citizens.m_buffer[familyMemberId];

                if ((familyCitizen.m_flags & Citizen.Flags.Student) != 0)
                {
                    familySchedule.SchoolStatus = SchoolStatus.OnVacation;
                }
                else
                {
                    familySchedule.WorkStatus = WorkStatus.OnVacation;
                }

                familySchedule.VacationDaysLeft = (byte)days;
                Log.Debug(LogCategory.State, $"Family member {familyMemberId} joins citizen {citizenId} on vacation for {days} days.");
            }
        }

        private void EndVacation(uint citizenId, ref CitizenSchedule schedule)
        {
            bool endedSchoolVacation = schedule.SchoolStatus == SchoolStatus.OnVacation;

            bool endedWorkVacation = schedule.WorkStatus == WorkStatus.OnVacation;

            if (endedSchoolVacation)
            {
                schedule.SchoolStatus = SchoolStatus.None;
            }

            if (endedWorkVacation)
            {
                schedule.WorkStatus = WorkStatus.None;
            }

            schedule.VacationDaysLeft = 0;

            Log.Debug(LogCategory.State, $"Citizen {citizenId} returned from vacation.");
        }

        private bool IsVacationWindow()
        {
            float hour = TimeInfo.CurrentHour;
            return hour >= 0f && hour < 2f;
        }

        private static bool IsOnVacation(CitizenSchedule schedule) => schedule.SchoolStatus == SchoolStatus.OnVacation || schedule.WorkStatus == WorkStatus.OnVacation;

        private bool CanStudentGoOnVacation(uint citizenId, ref CitizenSchedule schedule)
        {
            if (schedule.SchoolBuilding == 0)
            {
                Log.Debug(LogCategory.State, $"Student citizen {citizenId} cannot go on vacation because they have no school building");
                return false;
            }

            Log.Debug(LogCategory.State, $"Student citizen {citizenId} can go on vacation only if they are not at school or eating a meal");
            return schedule.CurrentState != ResidentState.AtSchool && schedule.CurrentState != ResidentState.EatMeal;
        }

        private bool CanWorkerGoOnVacation(uint citizenId, ref CitizenSchedule schedule)
        {
            if (schedule.WorkBuilding == 0)
            {
                Log.Debug(LogCategory.State, $"Worker citizen {citizenId} cannot go on vacation because they have no work building");
                return false;
            }

            Log.Debug(LogCategory.State, $"Worker citizen {citizenId} can go on vacation only if they are not at work or eating a meal");
            return schedule.CurrentState != ResidentState.AtWork && schedule.CurrentState != ResidentState.EatMeal;
        }

        private void NormalizeVacationStatus( ref CitizenSchedule schedule, ref TCitizen citizen)
        {
            bool isStudent = CitizenProxy.HasFlags(ref citizen, Citizen.Flags.Student);

            if (isStudent)
            {
                if (schedule.WorkStatus == WorkStatus.OnVacation)
                {
                    schedule.WorkStatus = WorkStatus.None;
                    schedule.SchoolStatus = SchoolStatus.OnVacation;
                }
                return;
            }

            if (schedule.SchoolStatus == SchoolStatus.OnVacation)
            {
                schedule.SchoolStatus = SchoolStatus.None;
                schedule.WorkStatus = WorkStatus.OnVacation;
            }
        }

        private bool ShouldStayHomeUntilMorning(ref CitizenSchedule schedule)
        {
            if (schedule.CurrentState != ResidentState.AtHome)
            {
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen should not stay home until morning because they are not at home (CurrentState is {schedule.CurrentState})");
                return false;
            }

            if (!TimeInfo.IsNightTime)
            {
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen should not stay home until morning because it is not night time");
                return false;
            }

            if (!schedule.TriedNightVisit)
            {
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen should not stay home until morning because they have not yet tried to go out for a visit");
                return false;
            }

            Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen should stay home until morning because they are at home, it's night time, and they have already tried to go out for a visit and they are not scheduled to go to work or school");

            // Do not prevent a citizen from leaving for
            // work or school that is starting soon.
            return schedule.ScheduledState != ResidentState.GoToWork && schedule.ScheduledState != ResidentState.GoToSchool;
        }

        private DateTime GetNextWakeUpTime()
        {
            var tomorrow = TimeInfo.Now.Date.AddDays(1);
            return tomorrow.AddHours(Config.WakeUpHour);
        }

        private bool TryScheduleVisit(ref CitizenSchedule schedule, uint citizenId, ref TCitizen citizen)
        {
            Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen {citizenId} is trying to schedule a visit");

            List<VisitType> visitTypes =
            [
                VisitType.Shopping,
                VisitType.Relaxing,
                VisitType.Meal,
                VisitType.Bank,
                VisitType.PostOffice
            ];

            ShuffleVisitTypes(visitTypes, schedule.LastScheduledVisitType);

            foreach (var visitType in visitTypes)
            {
                if (TryScheduleVisitType(ref schedule, citizenId, ref citizen, visitType))
                {
                    schedule.UpdateLastScheduledVisitType(visitType);
                    Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen {citizenId} scheduled a visit of type {visitType}");
                    return true;
                }
            }

            if (schedule.CurrentState == ResidentState.AtHome && TimeInfo.IsNightTime)
            {
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"Citizen {citizenId} is at home and it's night time, marking that they have tried to go out for a visit");
                schedule.TriedNightVisit = true;
            }

            return false;
        }

        private bool TryScheduleVisitType(ref CitizenSchedule schedule, uint citizenId, ref TCitizen citizen, VisitType visitType) => visitType switch
        {
            VisitType.Shopping => ScheduleShopping(ref schedule, ref citizen, localOnly: false),
            VisitType.Relaxing => ScheduleRelaxing(ref schedule, citizenId, ref citizen),
            VisitType.Meal => ScheduleMeal(ref schedule, ref citizen),
            VisitType.Bank => ScheduleBankVisit(ref schedule, citizenId, ref citizen),
            VisitType.PostOffice => SchedulePostOfficeVisit(ref schedule, citizenId, ref citizen),
            VisitType.None => false,
            _ => false,
        };

        private void ShuffleVisitTypes(List<VisitType> visitTypes, VisitType previousType)
        {
            // Move the previous type toward the end,
            // then shuffle the remaining types.
            visitTypes.Remove(previousType);
            visitTypes.Add(previousType);

            int shuffleCount = visitTypes.Count - 1;

            for (int i = shuffleCount - 1; i > 0; i--)
            {
                int j = SimulationManager.instance.m_randomizer.Int32((uint)(i + 1));
                (visitTypes[i], visitTypes[j]) = (visitTypes[j], visitTypes[i]);
            }
        }
    }
}
