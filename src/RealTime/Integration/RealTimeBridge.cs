namespace RealTime.Integration
{
    using RealTime.Config;
    using RealTime.CustomAI;
    using RealTime.GameConnection;
    using SkyTools.Tools;
    using UnityEngine;

    public static class RealTimeBridge
    {
        /// <summary>How far ahead (in game hours) a scheduled activity makes a citizen unavailable.</summary>
        private const float AvailabilityLookAheadHours = 2f;

        /// <summary>Gets or sets the mod configuration.</summary>
        public static RealTimeConfig RealTimeConfig { get; set; }

        /// <summary>Gets or sets the time information.</summary>
        public static TimeInfo TimeInfo { get; set; }

        /// <summary>Gets or sets the custom AI object for residents.</summary>
        internal static RealTimeResidentAI<ResidentAI, Citizen> RealTimeResidentAI { get; set; }

        /// <summary>The integration contract version; also confirms the API is present.</summary>
        /// v1: + get school operation hours
        /// v2: + is citizen available, get citizen work hours
        public const int ApiVersion = 2;

        /// <summary>Returns <see cref="ApiVersion"/>.</summary>
        /// <remarks>Reflection contract: "GetApiVersion() : int32".</remarks>
        public static int GetApiVersion() => ApiVersion;

        /// <summary>
        /// Gets school operation hours.
        /// </summary>
        /// <param name="schoolStartHour">The school start hour.</param>
        /// <param name="schoolEndHour">The school end hour.</param>
        public static void GetSchoolOperationHours(out float schoolStartHour, out float schoolEndHour)
        {
            schoolStartHour = RealTimeConfig.SchoolBegin;
            schoolEndHour = RealTimeConfig.SchoolEnd;
            Debug.Log("RealTime schoolStartHour: " + schoolStartHour + ", schoolEndHour: " + schoolEndHour);
        }

        /// <summary>
        /// Determines whether weekend detection is enabled based on configuration settings.
        /// </summary>
        /// <returns>true if weekend detection is enabled; otherwise, false.</returns>
        public static bool IsWeekendEnabled() => RealTimeConfig.IsWeekendEnabled;

        /// <summary>
        /// Determines whether the current date is considered a weekend based on configuration settings.
        /// </summary>
        /// <returns>true if weekend detection is enabled and the current date is a weekend; otherwise, false.</returns>
        public static bool IsWeekend() => RealTimeConfig.IsWeekendEnabled && TimeInfo.Now.IsWeekend();

        /// <summary>
        /// Determines whether a resident is free to be taken by another mod (family trips, carpools, pickups).
        /// A citizen is available when it is awake time, the citizen is not at, or on the way to, work or school,
        /// is not travelling or evacuating, and has nothing scheduled within the next few game hours.
        /// </summary>
        /// <remarks>Reflection contract: "IsCitizenAvailable(uint32) : bool".</remarks>
        /// <param name="citizenId">The ID of the citizen to check.</param>
        /// <returns>true if RealTime has no plans for the citizen right now; otherwise, false.</returns>
        public static bool IsCitizenAvailable(uint citizenId)
        {
            if (citizenId == 0 || RealTimeResidentAI == null || TimeInfo == null)
            {
                return false;
            }

            var citizens = CitizenManager.instance.m_citizens.m_buffer;
            if (citizenId >= citizens.Length)
            {
                return false;
            }

            var flags = citizens[citizenId].m_flags;
            if ((flags & Citizen.Flags.Created) == 0 || (flags & (Citizen.Flags.DummyTraffic | Citizen.Flags.Tourist | Citizen.Flags.MovingIn | Citizen.Flags.Evacuating)) != 0)
            {
                return false;
            }

            // Sleeping hours
            if (TimeInfo.IsNightTime)
            {
                return false;
            }

            var schedule = RealTimeResidentAI.GetCitizenSchedule(citizenId);

            switch (schedule.CurrentState)
            {
                case ResidentState.Ignored:
                case ResidentState.GoToWork:
                case ResidentState.AtWork:
                case ResidentState.GoToSchool:
                case ResidentState.AtSchool:
                case ResidentState.GoToHobby:
                case ResidentState.AtHobby:
                case ResidentState.Evacuating:
                case ResidentState.GoToShelter:
                case ResidentState.InShelter:
                    return false;
            }

            // Already on the way somewhere
            if (schedule.ActiveTravelState != ResidentState.Unknown)
            {
                return false;
            }

            // An upcoming scheduled activity (work, school, meal, visit...) that starts soon
            if (schedule.ScheduledState != ResidentState.Unknown && schedule.ScheduledStateTime <= TimeInfo.Now.AddHours(AvailabilityLookAheadHours))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Gets the work shift hours of a worker, or the class hours of a student.
        /// </summary>
        /// <remarks>Reflection contract: "GetCitizenWorkHours(uint32, out float, out float) : bool".
        /// The end hour can be smaller than the start hour for night shifts that end on the next day.</remarks>
        /// <param name="citizenId">The ID of the citizen.</param>
        /// <param name="startHour">The work shift or class start hour (0-24).</param>
        /// <param name="endHour">The work shift or class end hour (0-24).</param>
        /// <returns>true if the citizen has a work shift or a school class; otherwise, false.</returns>
        public static bool GetCitizenWorkHours(uint citizenId, out float startHour, out float endHour)
        {
            startHour = 0;
            endHour = 0;

            if (citizenId == 0 || RealTimeResidentAI == null)
            {
                return false;
            }

            var citizens = CitizenManager.instance.m_citizens.m_buffer;
            if (citizenId >= citizens.Length || (citizens[citizenId].m_flags & Citizen.Flags.Created) == 0)
            {
                return false;
            }

            var schedule = RealTimeResidentAI.GetCitizenSchedule(citizenId);

            if ((citizens[citizenId].m_flags & Citizen.Flags.Student) != 0)
            {
                if (schedule.SchoolBuilding == 0 || schedule.SchoolClass == SchoolClass.NoSchool)
                {
                    return false;
                }

                startHour = schedule.SchoolClassStartTime;
                endHour = schedule.SchoolClassEndTime;
                return true;
            }

            if (schedule.WorkBuilding == 0 || schedule.WorkShift == WorkShift.Unemployed)
            {
                return false;
            }

            startHour = schedule.WorkShiftStartTime;
            endHour = schedule.WorkShiftEndTime;
            return true;
        }
    }
}
