// IRealTimeEventManager.cs

namespace RealTime.Events
{
    using System;
    using System.Collections.Generic;

    /// <summary>An interface for the customized city events manager.</summary>
    internal interface IRealTimeEventManager
    {
        /// <summary>
        /// Gets the events that can be attended by the citizens when they start traveling to the event
        /// at the current game time.
        /// </summary>
        internal IReadOnlyList<ICityEvent> EventsToAttend { get; }

        /// <summary>
        /// Gets the <see cref="ICityEvent"/> instance of an ongoing or upcoming city event that takes place in a building
        /// with specified ID.
        /// </summary>
        /// <param name="buildingId">The ID of a building to search events for.</param>
        /// <returns>An <see cref="ICityEvent"/> instance of the first matching city event, or null if none found.</returns>
        internal ICityEvent GetCityEvent(ushort buildingId);

        /// <summary>Gets the state of a city event in the specified building.</summary>
        /// <param name="buildingId">The building ID to check events in.</param>
        /// <param name="latestStart">The latest start time of events to consider.</param>
        /// <returns>
        /// The state of an event that meets the specified criteria, or <see cref="CityEventState.None"/> if none found.
        /// </returns>
        internal CityEventState GetEventState(ushort buildingId, DateTime latestStart);

        /// <summary>Gets all upcoming city events that take place in a building with the specified ID.</summary>
        /// <param name="buildingId">The ID of a building to search upcoming events for.</param>
        /// <returns>
        /// A <see cref="LinkedList{T}"/> of <see cref="RealTimeCityEvent"/> instances for all upcoming events
        /// in the specified building, or an empty list if none found.
        /// </returns>
        internal LinkedList<RealTimeCityEvent> GetUpcomingEventsForBuilding(ushort buildingId);

        /// <summary>Queues a building whose work time changed; handled on the next ProcessEvents.</summary>
        /// <param name="buildingId">The ID of the building whose work time changed.</param>
        internal void RequestRevalidation(ushort buildingId);

        /// <summary>
        /// Determines whether the specified building is an event location (the main event building, a stand or a
        /// secondary location such as a fan zone) while citizens can be attending that event. The window starts
        /// shortly before the event's start time, by the attending time margin, and ends at the event's end time.
        /// </summary>
        /// <param name="buildingId">The ID of the building to check. It can be the event's main building or any of its attendance buildings.</param>
        /// <param name="now">The current game time to check the window against.</param>
        /// <returns>
        /// <c>true</c> if the building belongs to an event and <paramref name="now"/> is within the attendance window
        /// of that event; otherwise, <c>false</c>.
        /// </returns>
        internal bool IsEventAttendanceWindow(ushort buildingId, DateTime now);
    }
}
