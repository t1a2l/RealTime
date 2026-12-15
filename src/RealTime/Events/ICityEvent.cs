// ICityEvent.cs

namespace RealTime.Events
{
    using System;
    using System.Collections.Generic;
    using RealTime.Simulation;

    /// <summary>An interface for a city event that is taking place or being prepared.</summary>
    internal interface ICityEvent
    {
        /// <summary>Gets the start time of this city event.</summary>
        internal DateTime StartTime { get; }

        /// <summary>Gets the end time of this city event.</summary>
        internal DateTime EndTime { get; }

        /// <summary>Gets the time when the preparation phase starts.</summary>
        internal DateTime PrepareStartTime { get; }

        /// <summary>Gets the time when the disorganizing phase ends.</summary>
        internal DateTime DisorganizeEndTime { get; }

        /// <summary>Gets the building ID this city event takes place in.</summary>
        internal ushort BuildingId { get; }

        /// <summary>Gets the localized name of the building this city event takes place in.</summary>
        internal string BuildingName { get; }

        /// <summary>
        /// Gets the event color.
        /// </summary>
        internal EventColor Color { get; }

        /// <summary>
        /// Configures this event to take place in the specified building and at the specified start time.
        /// </summary>
        /// ///
        /// <param name="buildingId">The building ID this city event should take place in.</param>
        /// <param name="buildingName">The localized name of the building this city event should take place in.</param>
        /// <param name="startTime">The city event start time.</param>
        internal void Configure(ushort buildingId, string buildingName, DateTime startTime);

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
        internal bool TryAcceptAttendee(
            Citizen.AgeGroup age,
            Citizen.Gender gender,
            Citizen.Education education,
            Citizen.Wealth wealth,
            Citizen.Wellbeing wellbeing,
            Citizen.Happiness happiness,
            IRandomizer randomizer,
            ItemClass buildingClass,
            out ushort targetBuilding);

        /// <summary> Gets the list of building IDs that are attending this city event, including the building ID this event takes place in.</summary>
        /// <returns>A set of building IDs attending this city event.</returns>
        internal HashSet<ushort> GetAttendanceBuildings();

        /// <summary> Gets the duration of the preparation phase.</summary>
        /// <returns>The preparation duration in hours.</returns>
        internal TimeSpan PrepareLead { get; }

        /// <summary> Gets the total duration of the city event.</summary>
        /// <returns>The total duration in hours.</returns>
        internal TimeSpan TotalSpan { get; }

        /// <summary>Refresh attendance buildings.</summary>
        internal void RefreshAttendanceBuildings();
    }
}
