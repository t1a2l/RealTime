// CitizenSchedule.cs

namespace RealTime.CustomAI
{
    using System;
    using RealTime.Core;
    using RealTime.Managers;
    using static Constants;

    /// <summary>A container struct that holds information about the detailed resident citizen state.
    /// Note that this struct is intentionally made mutable to increase performance.</summary>
    internal struct CitizenSchedule
    {
        /// <summary>The size of the buffer in bytes to store the data.</summary>
        public const int DataRecordSize = 8;

        /// <summary>The citizen's current state.</summary>
        public ResidentState CurrentState;

        /// <summary>The meal type of the currently active EatMeal state, if any.</summary>
        public MealType CurrentMealType;

        /// <summary>The citizen's schedule hint.</summary>
        public ScheduleHint Hint;

        /// <summary>The ID of the building where an event takes place, if the citizen schedules to attend one.</summary>
        public ushort EventBuilding;

        /// <summary>The citizen's work status.</summary>
        public WorkStatus WorkStatus;

        /// <summary>The citizen's school status.</summary>
        public SchoolStatus SchoolStatus;

        /// <summary>The citizen find visit place attempts.</summary>
        public int FindVisitPlaceAttempts;

        /// <summary>The number of days the citizen will be on vacation (including the current day).</summary>
        public byte VacationDaysLeft;

        /// <summary>The ID of the citizen's work building. If it doesn't equal the game's value, the work shift data needs to be updated.</summary>
        public ushort WorkBuilding;

        /// <summary>The ID of the citizen's school building. If it doesn't equal the game's value, the school data needs to be updated.</summary>
        public ushort SchoolBuilding;

        /// <summary>The time when citizen started their last journey.</summary>
        public DateTime DepartureTime;

        /// <summary>Gets the number of tries for night visits.</summary>
        public bool TriedNightVisit;

        /// <summary> The maximum travel time (in hours) that can be stored for a citizen. This is used to limit the travel time value and prevent overflow during serialization.</summary>
        private const float TravelTimeMultiplier = ushort.MaxValue / MaxTravelTime;

        /// <summary>Gets the citizen's next scheduled state.</summary>
        public ResidentState ScheduledState { get; private set; }

        /// <summary>Gets the citizen's previous scheduled state.</summary>
        public ResidentState LastScheduledState { get; private set; }

        /// <summary>Gets the time when the citizen will perform the next state change.</summary>
        public DateTime ScheduledStateTime { get; private set; }

        /// <summary>
        /// The activity the citizen is currently traveling to execute (GoShopping, GoToRelax, GoToMeal, GoToVisit, etc.).
        /// Cleared on arrival or when the mission is aborted.
        /// </summary>
        public ResidentState ActiveTravelState { get; private set; }

        /// <summary>Gets the meals that the citizen has consumed today.</summary>
        public DailyMealFlags MealsConsumedToday { get; private set; }

        /// <summary>Gets the day of the citizen's meal history.</summary>
        public int MealHistoryDay { get; private set; }

        /// <summary>Gets the number of snacks that the citizen has consumed today.</summary>
        public int SnacksEatenToday { get; private set; }

        /// <summary>Gets the time when the citizen last had a snack.</summary>
        public DateTime LastSnackTime { get; private set; }

        /// <summary>Gets the citizen's next scheduled meal type.</summary>
        public MealType ScheduledMealType { get; private set; }

        /// <summary>Gets the citizen's previous scheduled meal type.</summary>
        public MealType LastScheduledMealType { get; private set; }

        /// <summary>Gets the time when the citizen will finish to eat.</summary>
        public DateTime ScheduledMealEndTime { get; private set; }

        /// <summary>Gets the previous time when the citizen will finish to eat.</summary>
        public DateTime LastScheduledMealEndTime { get; private set; }

        /// <summary>
        /// Gets the travel time (in hours) from citizen's home to the work building. The maximum value is
        /// determined by the <see cref="MaxTravelTime"/> constant.
        /// </summary>
        public float TravelTimeToWork { get; private set; }

        /// <summary>
        /// Gets the travel time (in hours) from citizen's home to the school building. The maximum value is
        /// determined by the <see cref="MaxTravelTime"/> constant.
        /// </summary>
        public float TravelTimeToSchool { get; private set; }

        /// <summary>Gets the citizen's work shift.</summary>
        public WorkShift WorkShift { get; private set; }

        /// <summary>Gets the time when the citizen's work shift starts.</summary>
        public float WorkShiftStartTime { get; private set; }

        /// <summary>Gets the time when the citizen's work shift ends.</summary>
        public float WorkShiftEndTime { get; private set; }

        /// <summary>The citizen's work shift index. only applicable if <see cref="WorkShift.Assigned"/> is used.</summary>
        public int ShiftIndex { get; private set; }

        /// <summary>Gets the citizen's school class.</summary>
        public SchoolClass SchoolClass { get; private set; }

        /// <summary>Gets the time when the citizen's school class starts.</summary>
        public float SchoolClassStartTime { get; private set; }

        /// <summary>Gets the time when the citizen's school class ends.</summary>
        public float SchoolClassEndTime { get; private set; }

        /// <summary>Gets the last scheduled visit type</summary>
        public VisitType LastScheduledVisitType { get; private set; }

        /// <summary>Gets the citizen's weekly hobby type.</summary>
        public HobbyType HobbyType { get; private set; }

        /// <summary>Gets the building where the citizen does their hobby (0 if not found yet).</summary>
        public ushort HobbyBuilding { get; private set; }

        /// <summary>Gets the days of the week of the hobby, one bit per <see cref="DayOfWeek"/>.</summary>
        public byte HobbyDays { get; private set; }

        /// <summary>Gets the hour of the day when the hobby session starts.</summary>
        public float HobbyStartHour { get; private set; }

        /// <summary>Gets a value indicating whether the citizen has a weekly hobby.</summary>
        public readonly bool HasHobby => HobbyType != HobbyType.None && HobbyType != HobbyType.NoHobby;

        /// <summary>Gets the number of meals eaten out today.</summary>
        public readonly byte MealsEatenOutToday
        {
            get
            {
                byte count = 0;
                if ((MealsConsumedToday & DailyMealFlags.Breakfast) != 0)
                {
                    count++;
                }

                if ((MealsConsumedToday & DailyMealFlags.Lunch) != 0)
                {
                    count++;
                }

                if ((MealsConsumedToday & DailyMealFlags.Supper) != 0)
                {
                    count++;
                }

                return count;
            }
        }

        /// <summary>Updates the travel time that the citizen needs to read the work building.</summary>
        /// <param name="arrivalTime">
        /// The arrival time at the work building. Must be great than <see cref="DepartureTime"/>.
        /// </param>
        public void UpdateTravelTimeToWork(DateTime arrivalTime)
        {
            if (arrivalTime < DepartureTime || DepartureTime == default)
            {
                return;
            }

            float onTheWayHours = (float)(arrivalTime - DepartureTime).TotalHours;
            if (onTheWayHours > MaxTravelTime)
            {
                onTheWayHours = MaxTravelTime;
            }

            TravelTimeToWork = TravelTimeToWork == 0 ? onTheWayHours : (TravelTimeToWork + onTheWayHours) / 2;
        }

        /// <summary>Updates the travel time that the citizen needs to read the school building.</summary>
        /// <param name="arrivalTime">
        /// The arrival time at the school building. Must be great than <see cref="DepartureTime"/>.
        /// </param>
        public void UpdateTravelTimeToSchool(DateTime arrivalTime)
        {
            if (arrivalTime < DepartureTime || DepartureTime == default)
            {
                return;
            }

            float onTheWayHours = (float)(arrivalTime - DepartureTime).TotalHours;
            if (onTheWayHours > MaxTravelTime)
            {
                onTheWayHours = MaxTravelTime;
            }

            TravelTimeToSchool = TravelTimeToSchool == 0 ? onTheWayHours : (TravelTimeToSchool + onTheWayHours) / 2;
        }

        /// <summary>Updates the work shift data for this citizen's schedule.</summary>
        /// <param name="workShift">The citizen's work shift.</param>
        /// <param name="startTime">The work shift start time.</param>
        /// <param name="endTime">The work shift end time.</param>
        /// <param name="worksOnWeekends">if <c>true</c>, the citizen works on weekends.</param>
        public void UpdateWorkShift(WorkShift workShift, int shiftIndex, float startTime, float endTime)
        {
            WorkShift = workShift;
            ShiftIndex = workShift == WorkShift.Assigned ? shiftIndex : -1;
            WorkShiftStartTime = startTime;
            WorkShiftEndTime = endTime;
        }

        /// <summary>Updates the school class data for this citizen's schedule.</summary>
        /// <param name="schoolClass">The citizen's school class.</param>
        /// <param name="startTime">The school class start time.</param>
        /// <param name="endTime">The school class end time.</param>
        public void UpdateSchoolClass(SchoolClass schoolClass, float startTime, float endTime)
        {
            SchoolClass = schoolClass;
            SchoolClassStartTime = startTime;
            SchoolClassEndTime = endTime;
        }

        /// <summary>Schedules next actions for the citizen with a specified action time.</summary>
        /// <param name="nextState">The next scheduled citizen's state.</param>
        /// <param name="nextStateTime">The time when the scheduled state must change.</param>
        /// <param name="mealType">The next scheduled meal type.</param>
        /// <param name="mealEndTime">The next scheduled meal end time.</param>
        public void Schedule(ResidentState nextState, DateTime nextStateTime, MealType scheduledMealType = MealType.None, DateTime mealEndTime = default)
        {
            LastScheduledState = ScheduledState;
            ScheduledState = nextState;
            ScheduledStateTime = nextStateTime;
            LastScheduledMealType = ScheduledMealType;
            ScheduledMealType = scheduledMealType;
            LastScheduledMealEndTime = ScheduledMealEndTime;
            ScheduledMealEndTime = mealEndTime;
        }

        /// <summary>Schedules next actions for the citizen with no action time (ASAP).</summary>
        /// <param name="nextState">The next scheduled citizen's state.</param>
        /// <param name="scheduledMealType">The next scheduled meal type.</param>
        /// <param name="mealEndTime">The next scheduled meal end time.</param>
        public void Schedule(ResidentState nextState, MealType scheduledMealType = MealType.None, DateTime mealEndTime = default)
        {
            // Note: not calling the overload to avoid additional method call - this method will be called frequently
            LastScheduledState = ScheduledState;
            ScheduledState = nextState;
            ScheduledStateTime = default;
            LastScheduledMealType = ScheduledMealType;
            ScheduledMealType = scheduledMealType;
            LastScheduledMealEndTime = ScheduledMealEndTime;
            ScheduledMealEndTime = mealEndTime;
        }

        /// <summary>Reset the ScheduledStateTime.</summary>
        public void ResetScheduledStateTime() => ScheduledStateTime = default;

        /// <summary>Update the ScheduledMealType if it is none.</summary>
        /// <param name="scheduledMealType">The next scheduled meal type.</param>
        public void UpdateMealType(MealType scheduledMealType) => ScheduledMealType = scheduledMealType;

        /// <summary>Updates the schedule state for a citizen from CitizenScheduleSerializer.</summary>
        /// <param name="scheduledState">The citizen's schedule state.</param>
        /// <param name="lastScheduledState">The citizen's last scheduled state.</param>
        /// <param name="scheduledStateTime">The citizen's scheduled state time.</param>
        /// <param name="lastScheduledMealType">The citizen's last scheduled meal type.</param>
        /// <param name="scheduledMealType">The citizen's scheduled meal type.</param>
        /// <param name="lastScheduledMealDuration">The citizen's last scheduled meal duration.</param>
        /// <param name="scheduledMealDuration">The citizen's scheduled meal duration.</param>
        /// <param name="activeTravelState">The activity the citizen is currently traveling to execute.</param>
        public void UpdateScheduleState(ResidentState scheduledState, ResidentState lastScheduledState, DateTime scheduledStateTime, MealType lastScheduledMealType, MealType scheduledMealType, DateTime lastScheduledMealDuration, DateTime scheduledMealDuration, ResidentState activeTravelState)
        {
            ScheduledState = scheduledState;
            LastScheduledState = lastScheduledState;
            ScheduledStateTime = scheduledStateTime; 
            LastScheduledMealType = lastScheduledMealType;
            ScheduledMealType = scheduledMealType;
            LastScheduledMealEndTime = lastScheduledMealDuration;
            ScheduledMealEndTime = scheduledMealDuration;
            ActiveTravelState = activeTravelState;
        }

        /// <summary>Updates the travel time to work for this citizen.</summary>
        /// <param name="travelTimeToWork">The citizen's schedule state.</param>
        public void UpdateTravelTimeToWork(float travelTimeToWork) => TravelTimeToWork = travelTimeToWork;

        /// <summary>Updates the travel time to school for this citizen.</summary>
        /// <param name="travelTimeToSchool">The citizen's schedule state.</param>
        public void UpdateTravelTimeToSchool(float travelTimeToSchool) => TravelTimeToSchool = travelTimeToSchool;

        /// <summary>Reads this instance from the specified source buffer.</summary>
        /// <param name="source">The source buffer. Must have length of <see cref="DataRecordSize"/> elements.</param>
        /// <param name="referenceTime">The reference time (in ticks) to use for time deserialization.</param>
        public void Read(byte[] source, long referenceTime, ushort workBuilding)
        {
            WorkShift = (WorkShift)(source[0] & 0xF);
            WorkStatus = (WorkStatus)(source[0] >> 4);
            ScheduledState = (ResidentState)(source[1] & 0xF);

            if(ScheduledState == ResidentState.GoToBreakfast || ScheduledState == ResidentState.GoToLunch)
            {
                ScheduledState = ResidentState.GoToMeal;
            }

            if (ScheduledState == ResidentState.Breakfast || ScheduledState == ResidentState.Lunch)
            {
                ScheduledState = ResidentState.EatMeal;
            }

            VacationDaysLeft = (byte)(source[1] >> 4);

            int minutes = source[2] + (source[3] << 8);
            ScheduledStateTime = minutes == 0 ? default : new DateTime(minutes * TimeSpan.TicksPerMinute + referenceTime);

            int travelTime = source[4] + (source[5] << 8);
            TravelTimeToWork = travelTime / TravelTimeMultiplier;

            SchoolClass = (SchoolClass)(source[6] & 0xF);
            SchoolStatus = (SchoolStatus)(source[6] >> 4);

            FindVisitPlaceAttempts = source[7] & 0xF;

            if (WorkShift != WorkShift.Unemployed && WorkShift != WorkShift.Event && workBuilding != 0)
            {
                UpdateWorkShiftHours(WorkShift, -1, workBuilding);
            }
            if(SchoolClass != SchoolClass.NoSchool)
            {
                UpdateSchoolClassHours(SchoolClass);
            }
        }

        /// <summary>Updates the work shift hours for this citizen's schedule.</summary>
        /// <param name="workShift">The work shift to update.</param>
        /// <param name="shiftIndex">The index of the shift.</param>
        /// <param name="workBuildingId">The ID of the work building.</param>
        public void UpdateWorkShiftHours(WorkShift workShift, int shiftIndex, ushort workBuildingId)
        {
            var workBuildingInfo = BuildingManager.instance.m_buildings.m_buffer[workBuildingId].Info;

            BuildingWorkTimeManager.WorkTime workTime;

            if (!BuildingWorkTimeManager.BuildingWorkTimeExist(workBuildingId))
            {
                if (!BuildingWorkTimeManager.ShouldHaveBuildingWorkTime(workBuildingId))
                {
                    return;
                }
                workTime = BuildingWorkTimeManager.CreateBuildingWorkTime(workBuildingId, workBuildingInfo);
            }
            else
            {
                workTime = BuildingWorkTimeManager.GetBuildingWorkTime(workBuildingId);
            }

            float workBegin;
            float workEnd;

            if (workShift == WorkShift.Unemployed)
            {
                UpdateWorkShift(workShift, -1, 0, 0);
            }

            if (workShift == WorkShift.Assigned)
            {
                if (shiftIndex < 0 || workTime.WorkShifts == null || shiftIndex >= workTime.WorkShifts.Length)
                {
                    UpdateWorkShift(workShift, -1, WorkShiftStartTime, WorkShiftEndTime);
                    return;
                }

                workTime.WorkShifts[shiftIndex].GetShiftHours(out workBegin, out workEnd);
                UpdateWorkShift(workShift, shiftIndex, workBegin, workEnd);
                return;
            }

            // legacy support for work shifts - if the work shift is not assigned, the shift hours will be determined by the default rules based on the building service and work shift type
            shiftIndex = workShift switch
            {
                WorkShift.First or WorkShift.ContinuousDay => 0,
                WorkShift.Second or WorkShift.ContinuousNight => 1,
                WorkShift.Night => 2,
                _ => 0,
            };
            workTime.WorkShifts[shiftIndex].GetShiftHours(out workBegin, out workEnd);
            UpdateWorkShift(workShift, shiftIndex, workBegin, workEnd);
        }

        /// <summary>Updates the school class hours for this citizen's schedule.</summary>
        /// <param name="schoolClass">The school class to update.</param>
        public void UpdateSchoolClassHours(SchoolClass schoolClass)
        {
            var config = RealTimeMod.configProvider.Configuration;

            float schoolBegin = config.SchoolBegin;
            float schoolEnd = config.SchoolEnd;

            switch (schoolClass)
            {
                case SchoolClass.DayClass:
                    schoolBegin = config.SchoolBegin;
                    schoolEnd = config.SchoolEnd;
                    break;

                case SchoolClass.NightClass:
                    schoolBegin = config.SchoolEnd;
                    schoolEnd = 20;
                    break;
            }

            UpdateSchoolClass(schoolClass, schoolBegin, schoolEnd);
        }

        /// <summary>Updates the hobby data for this citizen's schedule.</summary>
        /// <param name="hobbyType">The citizen's hobby type.</param>
        /// <param name="hobbyBuilding">The building where the citizen does their hobby.</param>
        /// <param name="hobbyDays">The days of the week of the hobby, one bit per <see cref="DayOfWeek"/>.</param>
        /// <param name="hobbyStartHour">The hour of the day when the hobby session starts.</param>
        public void UpdateHobby(HobbyType hobbyType, ushort hobbyBuilding, byte hobbyDays, float hobbyStartHour)
        {
            HobbyType = hobbyType;
            HobbyBuilding = hobbyBuilding;
            HobbyDays = hobbyDays;
            HobbyStartHour = hobbyStartHour;
        }

        /// <summary>Updates the hobby building for this citizen's schedule.</summary>
        /// <param name="hobbyBuilding">The building where the citizen does their hobby.</param>
        public void UpdateHobbyBuilding(ushort hobbyBuilding) => HobbyBuilding = hobbyBuilding;

        /// <summary>Checks if the citizen has a hobby session on the specified day of the week.</summary>
        /// <param name="day">The day of the week.</param>
        /// <returns>True if the citizen has a hobby session on that day.</returns>
        public readonly bool HasHobbyOn(DayOfWeek day) => HasHobby && (HobbyDays & (1 << (int)day)) != 0;

        /// <summary>Updates the last scheduled visit type.</summary>
        /// <param name="lastScheduledVisitType">The visit type to update.</param>
        public void UpdateLastScheduledVisitType(VisitType lastScheduledVisitType) => LastScheduledVisitType = lastScheduledVisitType;

        /// <summary>Updates the meal data for this citizen's schedule.</summary>
        /// <param name="mealsConsumedToday">The meals consumed today.</param>
        /// <param name="mealHistoryDay">The meal history day.</param>
        /// <param name="snacksEatenToday">The number of snacks eaten today.</param>
        /// <param name="lastSnackTime">The time of the last snack.</param>
        public void UpdateMealData(DailyMealFlags mealsConsumedToday, int mealHistoryDay, int snacksEatenToday, DateTime lastSnackTime)
        {
            MealsConsumedToday = mealsConsumedToday;
            MealHistoryDay = mealHistoryDay;

            SnacksEatenToday = snacksEatenToday;
            LastSnackTime = lastSnackTime;
        }

        /// <summary>Resets the daily meals consumed if the current day has changed.</summary>
        /// <param name="currentDay">The current day.</param>
        public void ResetDailyMealsIfNeeded(int currentDay)
        {
            if (MealHistoryDay == currentDay)
            {
                return;
            }

            MealHistoryDay = currentDay;
            MealsConsumedToday = DailyMealFlags.None;
            SnacksEatenToday = 0;
            LastSnackTime = default;
        }

        /// <summary>Checks if the citizen has a specific meal scheduled or consumed today.</summary>
        /// <param name="mealType">The type of meal to check.</param>
        /// <returns>True if the citizen has the specified meal scheduled or consumed today; otherwise, false.</returns>
        public readonly bool HasMealScheduledOrConsumedToday(MealType mealType)
        {
            if (mealType == MealType.None)
            {
                return true;
            }

            if (mealType == MealType.Other)
            {
                return false;
            }

            if (ScheduledMealType == mealType)
            {
                return true;
            }

            var flag = mealType switch
            {
                MealType.Breakfast => DailyMealFlags.Breakfast,
                MealType.Lunch => DailyMealFlags.Lunch,
                MealType.Supper => DailyMealFlags.Supper,
                _ => DailyMealFlags.None,
            };

            return flag != DailyMealFlags.None && (MealsConsumedToday & flag) != DailyMealFlags.None;
        }

        /// <summary>Marks a specific meal as consumed for today.</summary>
        /// <param name="mealType">The type of meal to mark as consumed.</param>
        /// <returns>True if the meal was successfully marked as consumed; otherwise, false.</returns>
        public void TryMarkMealConsumedToday(MealType mealType)
        {
            var flag = mealType switch
            {
                MealType.Breakfast => DailyMealFlags.Breakfast,
                MealType.Lunch => DailyMealFlags.Lunch,
                MealType.Supper => DailyMealFlags.Supper,
                _ => DailyMealFlags.None,
            };

            if (flag == DailyMealFlags.None || (MealsConsumedToday & flag) != DailyMealFlags.None)
            {
                return;
            }

            MealsConsumedToday |= flag;
        }

        /// <summary>Calculates the adjusted meal chance based on the number of meals eaten out today.</summary>
        /// <param name="baseChance">The base chance of eating out.</param>
        /// <returns>The adjusted chance of eating out.</returns>
        public readonly uint GetAdjustedMealChance(uint baseChance)
        {
            if (baseChance == 0)
            {
                return 0;
            }

            return MealsEatenOutToday switch
            {
                0 => baseChance,
                1 => baseChance / 2,
                2 => baseChance / 4,
                _ => 0u,
            };
        }

        /// <summary>Checks if the citizen can have a snack at the given time.</summary>
        /// <param name="now">The current time.</param>
        /// <returns>True if the citizen can have a snack; otherwise, false.</returns>
        public readonly bool CanHaveSnack(DateTime now)
        {
            if (SnacksEatenToday >= 2)
            {
                return false;
            }

            if (LastSnackTime == default)
            {
                return true;
            }

            return (now - LastSnackTime).TotalHours >= 4.0;
        }

        /// <summary>Marks a snack as consumed for today and updates the last snack time.</summary>
        /// <param name="now">The current time.</param>
        public void MarkSnackConsumed(DateTime now)
        {
            SnacksEatenToday++;
            LastSnackTime = now;
        }

        /// <summary>
        /// Begins traveling to execute a specific activity.
        /// </summary>
        public void BeginTravel(ResidentState travelState) => ActiveTravelState = travelState;

        /// <summary>
        /// Clears the active travel state after arrival or abort.
        /// </summary>
        public void ClearActiveTravelState() => ActiveTravelState = ResidentState.Unknown;
    }
}
