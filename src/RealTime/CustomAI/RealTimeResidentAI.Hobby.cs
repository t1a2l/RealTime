// RealTimeResidentAI.Hobby.cs

namespace RealTime.CustomAI
{
    using System;
    using RealTime.GameConnection;
    using RealTime.Managers;
    using SkyTools.Tools;
    using static Constants;

    internal sealed partial class RealTimeResidentAI<TAI, TCitizen>
    {
        private static readonly Func<BuildingInfo, bool> IsGymPrefab = info => BuildingManagerConnection.GetLeisureActivity(info) == LeisureActivity.WorkingOut;

        private static readonly Func<BuildingInfo, bool> IsLibraryPrefab = info => info.m_buildingAI is LibraryAI;

        /// <summary>Decides once if the resident has a weekly hobby, its type, days and start hour.
        /// The hobby building is searched later during the day, when buildings are open.</summary>
        /// <param name="citizenId">The citizen ID.</param>
        private void TryAssignHobby(uint citizenId)
        {
            ref var schedule = ref residentSchedules[citizenId];
            if (schedule.HobbyType != HobbyType.None)
            {
                return;
            }

            var citizen = CitizenManager.instance.m_citizens.m_buffer[citizenId];
            if ((citizen.m_flags & (Citizen.Flags.DummyTraffic | Citizen.Flags.Tourist)) != 0 || citizen.m_homeBuilding == 0)
            {
                return;
            }

            if (!Random.ShouldOccur(HobbyChance))
            {
                schedule.UpdateHobby(HobbyType.NoHobby, 0, 0, 0);
                Log.Debug(LogCategory.Schedule, $"Citizen {citizenId} has no hobby");
                return;
            }

            var age = Citizen.GetAgeGroup(citizen.m_age);
            var hobbyType = PickHobbyType(age);
            bool weekdaysOnly = age == Citizen.AgeGroup.Child || age == Citizen.AgeGroup.Teen;
            byte hobbyDays = PickHobbyDays(weekdaysOnly);
            float hobbyStartHour = PickHobbyStartHour(age);

            schedule.UpdateHobby(hobbyType, 0, hobbyDays, hobbyStartHour);
            Log.Debug(LogCategory.Schedule, $"Citizen {citizenId} got the hobby {hobbyType}, days mask {hobbyDays}, start hour {hobbyStartHour}");
        }

        private HobbyType PickHobbyType(Citizen.AgeGroup age)
        {
            // Sport, Fitness, Study weights by age
            uint sport, fitness;
            switch (age)
            {
                case Citizen.AgeGroup.Child:
                    sport = 60;
                    fitness = 0;
                    break;

                case Citizen.AgeGroup.Teen:
                    sport = 50;
                    fitness = 20;
                    break;

                case Citizen.AgeGroup.Senior:
                    sport = 20;
                    fitness = 30;
                    break;

                default:
                    sport = 30;
                    fitness = 50;
                    break;
            }

            int value = Random.GetRandomValue(100);
            if (value < sport)
            {
                return HobbyType.Sport;
            }

            return value < sport + fitness ? HobbyType.Fitness : HobbyType.Study;
        }

        private byte PickHobbyDays(bool weekdaysOnly)
        {
            int count = 2 + Random.GetRandomValue(2);
            int mask = 0;
            int added = 0;
            int safety = 0;

            while (added < count && ++safety < 50)
            {
                // DayOfWeek: Sunday = 0, Monday = 1 ... Saturday = 6
                int day = weekdaysOnly ? 1 + Random.GetRandomValue(5) : Random.GetRandomValue(7);
                int bit = 1 << day;
                if ((mask & bit) == 0)
                {
                    mask |= bit;
                    added++;
                }
            }

            return (byte)mask;
        }

        private float PickHobbyStartHour(Citizen.AgeGroup age)
        {
            // Half hour steps
            float halfHours = age switch
            {
                Citizen.AgeGroup.Child or Citizen.AgeGroup.Teen => Random.GetRandomValue(3), // 16:00 - 17:00
                Citizen.AgeGroup.Senior => Random.GetRandomValue(4),                        // 9:30 - 11:00
                _ => Random.GetRandomValue(5),                                              // 18:00 - 20:00
            };

            float firstHour = age switch
            {
                Citizen.AgeGroup.Child or Citizen.AgeGroup.Teen => 16f,
                Citizen.AgeGroup.Senior => 9.5f,
                _ => 18f,
            };

            return firstHour + halfHours * 0.5f;
        }

        private ushort FindHobbyBuilding(ushort searchAreaCenterBuilding, HobbyType hobbyType) => hobbyType switch
        {
            HobbyType.Sport => buildingAI.FindActiveBuilding(
                searchAreaCenterBuilding,
                LeisureSearchDistance,
                ItemClass.Service.Beautification,
                ItemClass.SubService.None,
                CommercialBuildingType.None,
                ParkBuildingType.Sports,
                default,
                50),

            HobbyType.Fitness => buildingAI.FindActiveBuilding(
                searchAreaCenterBuilding,
                LeisureSearchDistance,
                ItemClass.Service.Commercial,
                ItemClass.SubService.None,
                CommercialBuildingType.Entertainment,
                ParkBuildingType.None,
                default,
                50,
                IsGymPrefab),

            HobbyType.Study => buildingAI.FindActiveBuilding(
                searchAreaCenterBuilding,
                LeisureSearchDistance,
                ItemClass.Service.Education,
                ItemClass.SubService.None,
                CommercialBuildingType.None,
                ParkBuildingType.None,
                default,
                50,
                IsLibraryPrefab),

            _ => 0,
        };

        private bool IsHobbyBuildingValid(ushort buildingId, HobbyType hobbyType)
        {
            if (buildingId == 0 || !BuildingMgr.BuildingHasFlags(buildingId, Building.Flags.Created))
            {
                return false;
            }

            var info = BuildingManager.instance.m_buildings.m_buffer[buildingId].Info;
            if (info == null)
            {
                return false;
            }

            return hobbyType switch
            {
                HobbyType.Sport => info.m_class.m_service == ItemClass.Service.Beautification
                    && ParkBuildingTypesManager.ParkBuildingTypeExist(buildingId)
                    && ParkBuildingTypesManager.GetParkBuildingType(buildingId) == ParkBuildingType.Sports,
                HobbyType.Fitness => IsGymPrefab(info),
                HobbyType.Study => IsLibraryPrefab(info),
                _ => false,
            };
        }

        private bool ScheduleHobby(ref CitizenSchedule schedule, uint citizenId, ref TCitizen citizen)
        {
            if (!schedule.HasHobby || IsOnVacation(schedule) || CitizenProxy.IsSick(ref citizen))
            {
                return false;
            }

            var now = TimeInfo.Now;

            // The hobby building is searched during the day, when buildings are open.
            // If nothing is found, the hobby is dropped and decided again on the next day.
            if (schedule.HobbyBuilding == 0)
            {
                if (TimeInfo.CurrentHour < HobbySearchEarliestHour || TimeInfo.CurrentHour > HobbySearchLatestHour)
                {
                    return false;
                }

                ushort hobbyBuilding = FindHobbyBuilding(CitizenProxy.GetHomeBuilding(ref citizen), schedule.HobbyType);
                if (hobbyBuilding == 0)
                {
                    Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} found no building for the hobby {schedule.HobbyType}");
                    schedule.UpdateHobby(HobbyType.None, 0, 0, 0);
                    return false;
                }

                schedule.UpdateHobbyBuilding(hobbyBuilding);
                Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} will do the hobby {schedule.HobbyType} at building {hobbyBuilding}");
            }

            if (!schedule.HasHobbyOn(now.DayOfWeek))
            {
                return false;
            }

            var startTime = now.Date.AddHours(schedule.HobbyStartHour);
            if (now > startTime.AddHours(HobbyLateStartHours))
            {
                return false;
            }

            // Skip some sessions, decided once per day (no random re-roll on every scheduling run)
            if ((citizenId + (uint)now.DayOfYear * 7919u) % 100u < HobbySkipChance)
            {
                return false;
            }

            if (schedule.HobbyType == HobbyType.Sport && WeatherInfo.IsBadWeather)
            {
                return false;
            }

            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);
            var departureTime = startTime.AddHours(-travelBehavior.GetEstimatedTravelTime(currentBuilding, schedule.HobbyBuilding));
            if ((departureTime - now).TotalHours > HobbyPrepareHours)
            {
                return false;
            }

            if (departureTime <= now)
            {
                schedule.Schedule(ResidentState.GoToHobby);
            }
            else
            {
                schedule.Schedule(ResidentState.GoToHobby, departureTime);
            }

            Log.Debug(LogCategory.Schedule, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} will go to the hobby {schedule.HobbyType} at {departureTime:dd.MM.yy HH:mm}");
            return true;
        }

        private bool DoScheduledHobby(ref CitizenSchedule schedule, TAI instance, uint citizenId, ref TCitizen citizen)
        {
            ushort hobbyBuilding = schedule.HobbyBuilding;

            if (!IsHobbyBuildingValid(hobbyBuilding, schedule.HobbyType))
            {
                hobbyBuilding = FindHobbyBuilding(CitizenProxy.GetHomeBuilding(ref citizen), schedule.HobbyType);
                if (hobbyBuilding == 0)
                {
                    Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} hobby building is gone and no other was found, dropping the hobby {schedule.HobbyType}");
                    schedule.UpdateHobby(HobbyType.None, 0, 0, 0);
                    return false;
                }

                schedule.UpdateHobbyBuilding(hobbyBuilding);
            }

            if (!buildingAI.IsBuildingWorking(hobbyBuilding))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} wanted to go to the hobby {schedule.HobbyType}, but building {hobbyBuilding} is closed");
                return false;
            }

            ushort currentBuilding = CitizenProxy.GetCurrentBuilding(ref citizen);
            if (!StartMovingToVisitBuilding(instance, citizenId, ref citizen, hobbyBuilding))
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} wanted to go to the hobby {schedule.HobbyType} at {hobbyBuilding}, but can't");
                return false;
            }

            if (currentBuilding == hobbyBuilding)
            {
                StartHobbySession(ref schedule, citizenId);
            }
            else
            {
                Log.Debug(LogCategory.Movement, TimeInfo.Now, $"{GetCitizenDesc(citizenId, ref citizen)} is going to the hobby {schedule.HobbyType} at {hobbyBuilding}");
            }

            return true;
        }

        private void StartHobbySession(ref CitizenSchedule schedule, uint citizenId)
        {
            var endTime = TimeInfo.Now.Date.AddHours(schedule.HobbyStartHour + HobbySessionHours);
            var minimumEndTime = TimeInfo.Now.AddHours(HobbyMinimumSessionHours);
            if (endTime < minimumEndTime)
            {
                endTime = minimumEndTime;
            }

            schedule.CurrentState = ResidentState.AtHobby;
            schedule.CurrentMealType = MealType.None;
            schedule.Schedule(ResidentState.Unknown, endTime);
            Log.Debug(LogCategory.State, TimeInfo.Now, $"Citizen {citizenId} started the hobby {schedule.HobbyType}, CurrentState = AtHobby until {endTime:dd.MM.yy HH:mm}");
        }
    }
}
