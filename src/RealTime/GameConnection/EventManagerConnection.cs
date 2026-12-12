// EventManagerConnection.cs

namespace RealTime.GameConnection
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using RealTime.Events;
    using RealTime.Patches;
    using UnityEngine;

    /// <summary>
    /// The default implementation of the <see cref="IEventManagerConnection"/> interface.
    /// </summary>
    /// <seealso cref="IEventManagerConnection" />
    internal sealed class EventManagerConnection : IEventManagerConnection
    {
        private readonly List<ushort> upcomingEvents = [];
        private readonly ReadOnlyList<ushort> readonlyUpcomingEvents;

        private delegate void CancelEventDelegate(EventAI ai, ushort eventId, ref EventData data);

        private static readonly CancelEventDelegate CancelEventCall = (CancelEventDelegate)Delegate.CreateDelegate(typeof(CancelEventDelegate), typeof(EventAI).GetMethod("Cancel", BindingFlags.Instance | BindingFlags.NonPublic));

        /// <summary>
        /// Initializes a new instance of the <see cref="EventManagerConnection"/> class.
        /// </summary>
        public EventManagerConnection()
        {
            readonlyUpcomingEvents = new ReadOnlyList<ushort>(upcomingEvents);
        }

        /// <summary>Gets the flags of an event with specified ID.</summary>
        /// <param name="eventId">The ID of the event to get flags of.</param>
        /// <returns>
        /// The event flags or <see cref="EventData.Flags.None" /> if none found.
        /// </returns>
        public EventData.Flags GetEventFlags(ushort eventId)
        {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size)
            {
                return EventData.Flags.None;
            }

            ref var eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            return eventData.Info?.m_type == EventManager.EventType.AcademicYear
                ? EventData.Flags.None
                : eventData.m_flags;
        }

        /// <summary>
        /// Gets a collection of the IDs of upcoming city events in the specified time interval.
        /// </summary>
        /// <param name="earliestTime">The start time of the interval to get events from.</param>
        /// <param name="latestTime">The end time of the interval to get events from.</param>
        /// <returns>A collection of the city event IDs.</returns>
        public IReadOnlyList<ushort> GetUpcomingEvents(DateTime earliestTime, DateTime latestTime)
        {
            upcomingEvents.Clear();
            var events = EventManager.instance.m_events;
            for (ushort i = 1; i < events.m_size; ++i)
            {
                ref var eventData = ref events.m_buffer[i];

                if ((eventData.m_flags & (EventData.Flags.Preparing | EventData.Flags.Ready | EventData.Flags.Active)) == 0)
                {
                    continue;
                }

                if ((eventData.m_flags
                    & (EventData.Flags.Cancelled | EventData.Flags.Completed | EventData.Flags.Deleted | EventData.Flags.Expired)) != 0)
                {
                    continue;
                }

                if (eventData.Info?.m_type == EventManager.EventType.AcademicYear)
                {
                    continue;
                }

                if (eventData.StartTime >= earliestTime && eventData.StartTime < latestTime)
                {
                    upcomingEvents.Add(i);
                }
            }

            return readonlyUpcomingEvents;
        }

        /// <summary>Gets the start time of a city event with specified ID.</summary>
        /// <param name="eventId">The ID of the city event to get start time of.</param>
        /// <param name="startTime">The start time of the event with the specified ID.</param>
        /// <returns><c>true</c> if the start time was retrieved; otherwise, <c>false</c>.</returns>
        public bool TryGetEventStartTime(ushort eventId, out DateTime startTime)
        {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size)
            {
                startTime = default;
                return false;
            }

            ref var eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_type == EventManager.EventType.AcademicYear)
            {
                startTime = default;
                return false;
            }

            startTime = eventData.StartTime;
            return true;
        }

        /// <summary>
        /// Gets various information about a city event with specified ID.
        /// </summary>
        /// <param name="eventId">The ID of the city event to get information for.</param>
        /// <param name="eventInfo">A <see cref="VanillaEventInfo"/> ref-struct containing the event information.</param>
        /// <returns>
        ///   <c>true</c> if the information was retrieved; otherwise, <c>false</c>.
        /// </returns>
        public bool TryGetEventInfo(ushort eventId, out VanillaEventInfo eventInfo)
        {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size)
            {
                eventInfo = default;
                return false;
            }

            ref var eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_type == EventManager.EventType.AcademicYear)
            {
                eventInfo = default;
                return false;
            }

            float duration = eventData.Info.m_eventAI.m_eventDuration;
            float prepareDuration = eventData.Info.m_eventAI.m_prepareDuration;
            float disorganizeDuration = eventData.Info.m_eventAI.m_disorganizeDuration;

            if (eventData.Info?.m_eventAI is RaceEventAI raceEventAI && eventData.m_raceEventData != null)
            {
                uint durationFrames = raceEventAI is ParadeAI paradeAI ? RaceEventAIPatch.GetParadeDurationFrames(paradeAI, ref eventData) : RaceEventAIPatch.GetRaceDurationFrames(raceEventAI, ref eventData);
                duration = durationFrames / SimulationManager.DAYTIME_HOUR_TO_FRAME;
            }

            eventInfo = new VanillaEventInfo(
                eventData.m_building,
                eventData.StartTime,
                duration,
                prepareDuration,
                disorganizeDuration,
                eventData.m_ticketPrice / 100f);
            return true;
        }

        /// <summary>Gets the color of a city event with specified ID.</summary>
        /// <param name="eventId">The ID of the city event to get the color of.</param>
        /// <returns>The color of the event.</returns>
        public EventColor GetEventColor(ushort eventId)
        {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size)
            {
                return default;
            }

            var random = new System.Random();

            ref var eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            var color = eventData.m_color;

            // create a new color if color is black
            if (color.r == 0 && color.g == 0 && color.b == 0)
            {
                int random_r = random.Next(256);
                int random_g = random.Next(256);
                int random_b = random.Next(256);
                eventData.m_color = new Color(random_r, random_g, random_b, 1.0f);
                color = eventData.m_color;
            }
            return new EventColor(color.r, color.g, color.b);
        }

        /// <summary>Sets the start time of the event to the specified value.</summary>
        /// <param name="eventId">The ID of the event to change.</param>
        /// <param name="startTime">The new event start time.</param>
        public void SetStartTime(ushort eventId, DateTime startTime)
        {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size)
            {
                return;
            }

            ref var  eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_type == EventManager.EventType.AcademicYear)
            {
                return;
            }

            uint duration = eventData.m_expireFrame - eventData.m_startFrame;
            eventData.m_startFrame = SimulationManager.instance.TimeToFrame(startTime);
            eventData.m_expireFrame = eventData.m_startFrame + duration;
        }

        /// <summary>Gets the AI type of a city event with specified ID.</summary>
        /// <param name="eventId">The ID of the event to get the AI type of.</param>
        /// <returns>The AI type of the event.</returns>
        public string GetEventAIType(ushort eventId)
        {
            var info = EventManager.instance.m_events.m_buffer[eventId].Info;
            return info?.m_eventAI?.GetType().Name ?? string.Empty;
        }

        /// <summary>Checks if a city event with specified ID has free capacity.</summary>
        /// <param name="eventId">The ID of the event to check.</param>
        /// <returns><c>true</c> if the event has free capacity; otherwise, <c>false</c>.</returns>
        /// <returns>The AI type of the event.</returns>
        public bool HasFreeEventCapacity(ushort buildingId)
        {
            ref var building = ref BuildingManager.instance.m_buildings.m_buffer[buildingId];
            return building.GetNotFullCitizenUnit(CitizenUnit.Flags.Visit) != 0u;
        }

        /// <summary>Cancels an upcoming event so it never starts.</summary>
        /// <param name="eventId">The ID of the event to cancel.</param>
        public void CancelEvent(ushort eventId)
        {
            if (eventId == 0 || eventId >= EventManager.instance.m_events.m_size)
            {
                return;
            }

            ref var eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            var ai = eventData.Info?.m_eventAI;
            if (ai == null || eventData.Info.m_type == EventManager.EventType.AcademicYear)
            {
                return;
            }

            // only events that haven't started yet; ongoing events must win
            if ((eventData.m_flags & (EventData.Flags.Preparing | EventData.Flags.Ready)) == 0
                || (eventData.m_flags & EventData.Flags.Active) != 0)
            {
                return;
            }

            CancelEventCall(ai, eventId, ref eventData);
        }
    }
}
