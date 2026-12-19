// CityEventBase.cs

namespace RealTime.Events
{
    using System;
    using System.Collections.Generic;
    using RealTime.Simulation;

    /// <summary>A base class for a city event.</summary>
    /// <seealso cref="ICityEvent"/>
    internal abstract class CityEventBase : ICityEvent
    {
        /// <summary>Gets the start time of this city event.</summary>
        public DateTime StartTime { get; private set; }

        /// <summary>Gets the end time of this city event.</summary>
        public DateTime EndTime => StartTime.AddMinutes(HoursToMinutes(GetDuration()));

        /// <summary>Gets the start time of the preparation phase.</summary>
        public DateTime PrepareStartTime => StartTime.AddMinutes(-HoursToMinutes(GetPrepareDuration()));

        /// <summary>Gets the end time of the disorganizing phase.</summary>
        public DateTime DisorganizeEndTime => EndTime.AddMinutes(HoursToMinutes(GetDisorganizeDuration()));

        /// <summary>Gets the building ID this city event takes place in.</summary>
        public ushort BuildingId { get; private set; }

        /// <summary>Gets the localized name of the building this city event takes place in.</summary>
        public string BuildingName { get; private set; }

        /// <summary>
        /// Gets the event color.
        /// </summary>
        public abstract EventColor Color { get; }

        /// <summary>Accepts an event attendee with specified properties.</summary>
        /// <param name="age">The attendee age.</param>
        /// <param name="gender">The attendee gender.</param>
        /// <param name="education">The attendee education.</param>
        /// <param name="wealth">The attendee wealth.</param>
        /// <param name="wellbeing">The attendee wellbeing.</param>
        /// <param name="happiness">The attendee happiness.</param>
        /// <param name="randomizer">A reference to the game's randomizer.</param>
        /// <param name="buildingClass">The class of the building the event is taking place in.</param>
        /// <param name="targetBuilding">The building ID where the citizen can attend the event.</param>
        /// <returns>
        /// <c>true</c> if the event attendee with specified properties is accepted and can attend
        /// this city event; otherwise, <c>false</c>.
        /// </returns>
        public virtual bool TryAcceptAttendee(
            Citizen.AgeGroup age,
            Citizen.Gender gender,
            Citizen.Education education,
            Citizen.Wealth wealth,
            Citizen.Wellbeing wellbeing,
            Citizen.Happiness happiness,
            IRandomizer randomizer,
            ItemClass buildingClass,
            out ushort targetBuilding)
        {
            targetBuilding = BuildingId;
            return true;
        }

        /// <summary>
        /// Configures this event to take place in the specified building and at the specified start time.
        /// </summary>
        /// <param name="buildingId">The building ID this city event should take place in.</param>
        /// <param name="buildingName">
        /// The localized name of the building this city event should take place in.
        /// </param>
        /// <param name="startTime">The city event start time.</param>
        public virtual void Configure(ushort buildingId, string buildingName, DateTime startTime)
        {
            BuildingId = buildingId;
            BuildingName = buildingName ?? string.Empty;
            StartTime = RoundToMinute(startTime);
        }

        /// <summary>
        /// Rounds a time to the nearest whole minute. Game frames and float hours give times like 15:59:57,
        /// which would show as 15:59 instead of 16:00.
        /// </summary>
        /// <param name="time">The time to round.</param>
        /// <returns>The time rounded to the nearest minute.</returns>
        public static DateTime RoundToMinute(DateTime time)
        {
            long ticks = (time.Ticks + TimeSpan.TicksPerMinute / 2) / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute;
            return new DateTime(ticks, time.Kind);
        }

        private static double HoursToMinutes(float hours) => Math.Round(hours * 60d);

        /// <summary>
        /// Calculates the citizen's maximum budget for visiting a city event. It depends on the
        /// citizen's wealth.
        /// </summary>
        /// ///
        /// <param name="wealth">The citizen's wealth.</param>
        /// <param name="randomizer">A reference to the game's randomizer.</param>
        /// <returns>The citizen's budget for attending an event.</returns>
        protected static float GetCitizenBudgetForEvent(Citizen.Wealth wealth, IRandomizer randomizer) => wealth switch
        {
            Citizen.Wealth.Low => 30f + randomizer.GetRandomValue(60),
            Citizen.Wealth.Medium => 80f + randomizer.GetRandomValue(80),
            Citizen.Wealth.High => 120f + randomizer.GetRandomValue(320),
            _ => 0,
        };

        /// <summary>When overridden in derived classes, calculates the city event duration.</summary>
        /// ///
        /// <returns>This city event duration in hours.</returns>
        protected abstract float GetDuration();

        /// <summary> Gets the list of building IDs that are attending this city event, including the building ID this event takes place in.</summary>
        /// <returns>A set of building IDs attending this city event.</returns>
        public virtual HashSet<ushort> GetAttendanceBuildings() => [BuildingId];

        /// <summary> Gets the duration of the preparation phase.</summary>
        /// <returns>The preparation duration in hours.</returns>
        protected virtual float GetPrepareDuration() => 0f;

        /// <summary> Gets the duration of the disorganizing phase.</summary>
        /// <returns>The disorganizing duration in hours.</returns>
        protected virtual float GetDisorganizeDuration() => 0f;

        /// <summary> Gets the duration of the preparation phase.</summary>
        /// <returns>The preparation duration in hours.</returns>
        public TimeSpan PrepareLead => TimeSpan.FromHours(GetPrepareDuration());

        /// <summary> Gets the total duration of the city event.</summary>
        /// <returns>The total duration in hours.</returns>
        public TimeSpan TotalSpan => TimeSpan.FromHours(GetPrepareDuration() + GetDuration() + GetDisorganizeDuration());

        /// <summary>Refresh attendance buildings.</summary>
        public virtual void RefreshAttendanceBuildings()
        {
        }
    }
}
