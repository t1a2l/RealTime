// RealTimeEventManager.cs

namespace RealTime.Events
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Xml.Serialization;
    using ColossalFramework;
    using RealTime.Config;
    using RealTime.Events.Storage;
    using RealTime.GameConnection;
    using RealTime.Managers;
    using RealTime.Simulation;
    using SkyTools.Storage;
    using SkyTools.Tools;
    using UnityEngine;

    /// <summary>The central class for the custom city events logic.</summary>
    /// <seealso cref="IStorageData"/>
    internal sealed class RealTimeEventManager : IStorageData, IRealTimeEventManager
    {
        private const int MaximumEventsCount = 5;
        private const int EventStartTimeAdjustmentMaximumRetryCount = 10;

        private const string StorageDataId = "RealTimeEvents";
        private const uint EventIntervalVariance = 48u;
        private static readonly TimeSpan MinimumIntervalBetweenEvents = TimeSpan.FromHours(3);
        private static readonly TimeSpan EventStartTimeGranularity = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan EventProcessInterval = TimeSpan.FromMinutes(15);

        private static readonly ItemClass.Service[] EventBuildingServices = [ItemClass.Service.Monument, ItemClass.Service.Beautification, ItemClass.Service.Museums];

        private readonly LinkedList<ICityEvent> upcomingEvents;
        private readonly RealTimeConfig config;
        private readonly ICityEventsProvider eventProvider;
        private readonly IEventManagerConnection eventManager;
        private readonly IBuildingManagerConnection buildingManager;
        private readonly IRandomizer randomizer;
        private readonly ITimeInfo timeInfo;
        private readonly List<ICityEvent> eventsCache;
        private readonly float attendingTimeMargin;
        private readonly List<ICityEvent> eventsToAttend;

        private readonly List<ICityEvent> finishedEvents = [];
        private readonly List<ICityEvent> activeEvents = [];

        // Multi-core: citizen and building steps read the event lists (EventsToAttend, GetEventState, GetCityEvent)
        // from worker threads while the simulation thread changes them in ProcessEvents. All list access goes
        // through this lock; EventsToAttend is published as an immutable snapshot (copy-on-write).
        private readonly object eventsLock = new();
        private volatile ReadOnlyList<ICityEvent> eventsToAttendView = new([]);

        private sealed class EventWindow
        {
            public ICityEvent Source;
            public DateTime Start;       // PrepareStartTime
            public DateTime End;         // DisorganizeEndTime
            public DateTime AttendEnd;   // EndTime: attendees leave when the event itself ends, not after cleanup
            public ushort[] Buildings;   // main building + attendance buildings (stands)
        }

        private volatile EventWindow[] eventWindows = [];
        private readonly List<ICityEvent> windowScratch = [];

        private readonly object pendingLock = new();
        private readonly HashSet<ushort> pendingRevalidation = [];

        private DateTime lastProcessed;
        private DateTime earliestEvent;

        /// <summary>Initializes a new instance of the <see cref="RealTimeEventManager"/> class.</summary>
        /// <param name="config">The configuration to run with.</param>
        /// <param name="eventProvider">The city event provider implementation.</param>
        /// <param name="eventManager">
        /// A proxy object that provides a way to call the game-specific methods of the <see cref="EventManager"/> class.
        /// </param>
        /// <param name="buildingManager">
        /// A proxy object that provides a way to call the game-specific methods of the <see cref="BuildingManager"/> class.
        /// </param>
        /// <param name="randomizer">
        /// An object that implements of the <see cref="IRandomizer"/> interface.
        /// </param>
        /// <param name="timeInfo">The time information source.</param>
        /// <param name="attendingTimeMargin">The time margin in hours specifying the maximum time before an event
        /// can be attended by the citizen.</param>
        /// <exception cref="ArgumentNullException">Thrown when any argument is null.</exception>
        public RealTimeEventManager(
            RealTimeConfig config,
            ICityEventsProvider eventProvider,
            IEventManagerConnection eventManager,
            IBuildingManagerConnection buildingManager,
            IRandomizer randomizer,
            ITimeInfo timeInfo,
            float attendingTimeMargin)
        {
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            this.eventProvider = eventProvider ?? throw new ArgumentNullException(nameof(eventProvider));
            this.eventManager = eventManager ?? throw new ArgumentNullException(nameof(eventManager));
            this.buildingManager = buildingManager ?? throw new ArgumentNullException(nameof(buildingManager));
            this.randomizer = randomizer ?? throw new ArgumentNullException(nameof(randomizer));
            this.timeInfo = timeInfo ?? throw new ArgumentNullException(nameof(timeInfo));
            this.attendingTimeMargin = attendingTimeMargin;

            upcomingEvents = new LinkedList<ICityEvent>();
            eventsCache = [];
            AllEvents = new ReadOnlyList<ICityEvent>(eventsCache);
            eventsToAttend = [];
        }

        /// <summary>Occurs when currently preparing, ready, ongoing, or recently finished events change.</summary>
        public event EventHandler EventsChanged;

        /// <summary>Gets the currently preparing, ready, ongoing, or recently finished city events.</summary>
        public IReadOnlyList<ICityEvent> AllEvents
        {
            get
            {
                lock (eventsLock)
                {
                    eventsCache.Clear();
                    eventsCache.AddRange(finishedEvents);
                    eventsCache.AddRange(activeEvents);
                    upcomingEvents.CopyTo(eventsCache);
                    return field;
                }
            }
        }

        /// <summary>
        /// Gets the events that can be attended by the citizens when they start traveling to the event
        /// at the current game time. Immutable snapshot, safe to read from any thread.
        /// </summary>
        public IReadOnlyList<ICityEvent> EventsToAttend => eventsToAttendView;

        /// <summary>Gets an unique ID of this storage data set.</summary>
        string IStorageData.StorageDataId => StorageDataId;

        /// <summary>Gets the state of a city event in the specified building.</summary>
        /// <param name="buildingId">The building ID to check events in.</param>
        /// <param name="latestStart">The latest start time of events to consider.</param>
        /// <returns>
        /// The state of an event that meets the specified criteria, or <see cref="CityEventState.None"/> if none found.
        /// </returns>
        public CityEventState GetEventState(ushort buildingId, DateTime latestStart)
        {
            if (buildingId == 0)
            {
                return CityEventState.None;
            }

            ushort eventId = buildingManager.GetEvent(buildingId);
            if (eventId != 0)
            {
                var vanillaEventState = eventManager.GetEventFlags(eventId);
                if ((vanillaEventState & (EventData.Flags.Preparing | EventData.Flags.Ready)) != 0)
                {
                    return eventManager.TryGetEventStartTime(eventId, out var startTime) && startTime <= latestStart
                        ? CityEventState.Upcoming
                        : CityEventState.None;
                }

                if ((vanillaEventState & EventData.Flags.Active) != 0)
                {
                    return CityEventState.Ongoing;
                }

                if (vanillaEventState != EventData.Flags.None)
                {
                    return CityEventState.Finished;
                }
            }

            lock (eventsLock)
            {
                if (FindEventByBuildingId(activeEvents, buildingId) != null)
                {
                    return CityEventState.Ongoing;
                }

                if (FindEventByBuildingId(finishedEvents, buildingId) != null)
                {
                    return CityEventState.Finished;
                }

                if (upcomingEvents.FirstOrDefaultNode(e => e.BuildingId == buildingId && e.StartTime <= latestStart) != null)
                {
                    return CityEventState.Upcoming;
                }
            }

            return CityEventState.None;
        }

        /// <summary>
        /// Gets the <see cref="ICityEvent"/> instance of an ongoing or upcoming city event that takes place in a building
        /// with specified ID.
        /// </summary>
        /// <param name="buildingId">The ID of a building to search events for.</param>
        /// <returns>An <see cref="ICityEvent"/> instance of the first matching city event, or null if none found.</returns>
        public ICityEvent GetCityEvent(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return null;
            }

            ushort eventId = buildingManager.GetEvent(buildingId);

            if (eventId == 0)
            {
                return null;
            }

            var eventData = EventManager.instance.m_events.m_buffer[eventId];

            if (eventData.m_building == 0)
            {
                return null;
            }

            lock (eventsLock)
            {
                var activeEvent = FindEventByBuildingId(activeEvents, eventData.m_building);
                if (activeEvent != null)
                {
                    return activeEvent;
                }

                if (upcomingEvents.Count != 0)
                {
                    var upcomingEvent = upcomingEvents.First;
                    while (upcomingEvent != null)
                    {
                        if (upcomingEvent.Value.BuildingId == eventData.m_building)
                        {
                            return upcomingEvent.Value;
                        }

                        upcomingEvent = upcomingEvent.Next;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Processes the city events simulation step. The method can be called frequently, but the processing occurs periodically
        /// at an interval specified by <see cref="EventProcessInterval"/>.
        /// </summary>
        public void ProcessEvents()
        {
            lock (eventsLock)
            {
                ProcessEventsLocked();
            }
        }

        private void ProcessEventsLocked()
        {
            bool changed = ProcessPendingRevalidations();

            if (RemoveOldAndCanceledEvents() || changed)
            {
                OnEventsChanged();
            }

            UpdateEventsToAttend();

            if ((timeInfo.Now - lastProcessed) < EventProcessInterval)
            {
                return;
            }

            lastProcessed = timeInfo.Now;

            Update();
            RefreshAttendanceBuildings();

            if (upcomingEvents.Count >= MaximumEventsCount || !config.AreEventsEnabled)
            {
                return;
            }

            ushort building = buildingManager.GetRandomBuilding(EventBuildingServices);
            if (!buildingManager.BuildingHasFlags(building, Building.Flags.Active))
            {
                return;
            }

            CreateRandomEvent(building);
        }

        /// <summary>Reads the data set from the specified <see cref="Stream"/>.</summary>
        /// <param name="source">A <see cref="Stream"/> to read the data set from.</param>
        void IStorageData.ReadData(Stream source)
        {
            lock (eventsLock)
            {
                ReadDataLocked(source);
            }
        }

        private void ReadDataLocked(Stream source)
        {
            finishedEvents.Clear();
            activeEvents.Clear();
            upcomingEvents.Clear();

            var serializer = new XmlSerializer(typeof(RealTimeEventStorageContainer));
            var data = (RealTimeEventStorageContainer)serializer.Deserialize(source);

            earliestEvent = new DateTime(data.EarliestEvent);

            foreach (var storedEvent in data.Events)
            {
                if (string.IsNullOrEmpty(storedEvent.EventName) || string.IsNullOrEmpty(storedEvent.BuildingClassName))
                {
                    continue;
                }

                var template = eventProvider.GetEventTemplate(storedEvent.EventName, storedEvent.BuildingClassName);
                var realTimeEvent = new RealTimeCityEvent(template, storedEvent.AttendeesCount);
                realTimeEvent.Configure(storedEvent.BuildingId, storedEvent.BuildingName, new DateTime(storedEvent.StartTime));

                if (realTimeEvent.EndTime < timeInfo.Now)
                {
                    finishedEvents.Add(realTimeEvent);
                }
                else
                {
                    upcomingEvents.AddLast(realTimeEvent);
                }
            }

            PublishEventWindows();
            OnEventsChanged();
        }

        /// <summary>Reads the data set to the specified <see cref="Stream"/>.</summary>
        /// <param name="target">A <see cref="Stream"/> to write the data set to.</param>
        void IStorageData.StoreData(Stream target)
        {
            var serializer = new XmlSerializer(typeof(RealTimeEventStorageContainer));
            var data = new RealTimeEventStorageContainer
            {
                EarliestEvent = earliestEvent.Ticks,
            };

            lock (eventsLock)
            {
                AddEventsToStorage(finishedEvents);
                AddEventsToStorage(activeEvents);
                AddEventsToStorage(upcomingEvents);
            }

            serializer.Serialize(target, data);

            void AddEventsToStorage(IEnumerable<ICityEvent> cityEvents)
            {
                foreach (var cityEvent in cityEvents.OfType<RealTimeCityEvent>())
                {
                    data.Events.Add(cityEvent.GetStorageData());
                }
            }
        }


        public void ClearAllActiveAndUpcomingEvents()
        {
            lock (eventsLock)
            {
                activeEvents.Clear();
                upcomingEvents.Clear();
                UpdateEventsToAttend();
            }
        }

        private static ICityEvent FindEventByBuildingId(List<ICityEvent> cityEvents, ushort buildingId)
        {
            for (int i = 0; i < cityEvents.Count; ++i)
            {
                var cityEvent = cityEvents[i];
                if (cityEvent.BuildingId == buildingId)
                {
                    return cityEvent;
                }
            }

            return null;
        }

        private static ICityEvent GetVanillaEvent(IReadOnlyList<ICityEvent> events, ushort eventId, ushort buildingId)
        {
            for (int i = 0; i < events.Count; ++i)
            {
                if (events[i] is VanillaEvent vanillaEvent
                    && vanillaEvent.EventId == eventId
                    && vanillaEvent.BuildingId == buildingId)
                {
                    return vanillaEvent;
                }
            }

            return null;
        }

        private static bool IsRaceOrParade(ICityEvent ev)
        {
            if (ev is not VanillaEvent vanilla)
            {
                return false;
            }

            ref var data = ref EventManager.instance.m_events.m_buffer[vanilla.EventId];
            return data.Info?.m_eventAI is RaceEventAI || data.Info?.m_type == EventManager.EventType.RaceOrParade;
        }

        private void Update()
        {
            for (int i = activeEvents.Count - 1; i >= 0; --i)
            {
                var cityEvent = activeEvents[i];
                if (cityEvent.EndTime <= timeInfo.Now)
                {
                    if (cityEvent is RealTimeCityEvent rtEvent)
                    {
                        var buildingClass = buildingManager.GetBuildingClass(cityEvent.BuildingId);
                        rtEvent.OnEventFinished(buildingClass);
                    }
                    Log.Debug(LogCategory.Events, timeInfo.Now, $"Event finished in {cityEvent.BuildingId}, started at {cityEvent.StartTime}, end time {cityEvent.EndTime}");
                    finishedEvents.Add(cityEvent);
                    activeEvents.RemoveAt(i);
                }
            }

            bool eventsChanged = SynchronizeWithVanillaEvents();

            if (upcomingEvents.Count != 0)
            {
                var upcomingEvent = upcomingEvents.First;
                while (upcomingEvent != null && upcomingEvent.Value.StartTime <= timeInfo.Now)
                {
                    activeEvents.Add(upcomingEvent.Value);
                    upcomingEvents.RemoveFirst();
                    Log.Debug(LogCategory.Events, timeInfo.Now, $"Event started! Building {upcomingEvent.Value.BuildingId}, ends on {upcomingEvent.Value.EndTime}");
                    eventsChanged = true;
                    upcomingEvent = upcomingEvent.Next;
                }
            }

            if (eventsChanged)
            {
                OnEventsChanged();
            }
        }

        private void UpdateEventsToAttend()
        {
            var latestAttendTime = timeInfo.Now.AddHours(attendingTimeMargin);

            eventsToAttend.Clear();
            for (int i = 0; i < activeEvents.Count; ++i)
            {
                var activeEvent = activeEvents[i];
                if (activeEvent.EndTime > latestAttendTime)
                {
                    eventsToAttend.Add(activeEvent);
                }
            }

            if (upcomingEvents.Count != 0)
            {
                var upcomingEventNode = upcomingEvents.First;
                while (upcomingEventNode != null)
                {
                    var upcomingEvent = upcomingEventNode.Value;
                    if (upcomingEvent.StartTime <= latestAttendTime)
                    {
                        eventsToAttend.Add(upcomingEvent);
                    }

                    upcomingEventNode = upcomingEventNode.Next;
                }
            }

            PublishEventsToAttend();
            PublishEventWindows();
        }

        // Publishes a new immutable snapshot only when the content changed, so the hot path allocates nothing.
        private void PublishEventsToAttend()
        {
            var current = eventsToAttendView;
            if (current.Count == eventsToAttend.Count)
            {
                bool same = true;
                for (int i = 0; i < eventsToAttend.Count; ++i)
                {
                    if (!ReferenceEquals(current[i], eventsToAttend[i]))
                    {
                        same = false;
                        break;
                    }
                }

                if (same)
                {
                    return;
                }
            }

            eventsToAttendView = new ReadOnlyList<ICityEvent>([.. eventsToAttend]);
        }

        private bool SynchronizeWithVanillaEvents()
        {
            bool eventsChanged = false;

            var today = timeInfo.Now.Date;
            var upcomingEventIds = eventManager.GetUpcomingEvents(today, today.AddDays(1));

            for (int i = 0; i < upcomingEventIds.Count; ++i)
            {
                // The evaluation order is important here - avoid short-circuit, we need to call the method on each iteration
                eventsChanged = SynchronizeWithVanillaEvent(upcomingEventIds[i]) || eventsChanged;
            }

            return eventsChanged;
        }

        private bool SynchronizeWithVanillaEvent(ushort eventId)
        {
            if (!eventManager.TryGetEventInfo(eventId, out var eventInfo))
            {
                return false;
            }

            var startTime = eventInfo.StartTime;

            if (startTime.AddHours(eventInfo.Duration) < timeInfo.Now)
            {
                return false;
            }

            var existingVanillaEvent = GetVanillaEvent(AllEvents, eventId, eventInfo.BuildingId);

            if (existingVanillaEvent != null)
            {
                if (Math.Abs((startTime - existingVanillaEvent.StartTime).TotalMinutes) <= 5d)
                {
                    return false;
                }
                else if (activeEvents.Contains(existingVanillaEvent))
                {
                    activeEvents.Remove(existingVanillaEvent);
                }
                else
                {
                    upcomingEvents.Remove(existingVanillaEvent);
                }
            }

            bool adjustStartTime = true;

            ref var eventData = ref EventManager.instance.m_events.m_buffer[eventId];
            if (eventData.Info?.m_eventAI is RaceEventAI || eventData.Info?.m_type == EventManager.EventType.RaceOrParade)
            {
                adjustStartTime = false;
                Log.Debug(LogCategory.Events, timeInfo.Now, "Skipping time adjustment for race/parade event");
            }

            if(adjustStartTime)
            {
                var lead = TimeSpan.FromHours(eventInfo.PrepareDuration);
                var span = TimeSpan.FromHours(eventInfo.PrepareDuration +eventInfo.Duration + eventInfo.DisorganizeDuration);

                if (!TryEnsureUniqueStartTime(eventInfo.BuildingId, startTime, lead, span, out var newStartTime))
                {
                    eventManager.CancelEvent(eventId);
                    Log.Debug(LogCategory.Events, timeInfo.Now, $"Vanilla event {eventId} cancelled: no slot within building work hours");
                    return false;
                }

                if (newStartTime != startTime)
                {
                    startTime = newStartTime;
                    eventManager.SetStartTime(eventId, startTime);
                }
            }

            var newEvent = new VanillaEvent(eventId, eventInfo.Duration, eventInfo.PrepareDuration, eventInfo.DisorganizeDuration, eventInfo.TicketPrice, eventManager);
            newEvent.Configure(eventInfo.BuildingId, buildingManager.GetBuildingName(eventInfo.BuildingId), startTime);
            Log.Debug(LogCategory.Events, timeInfo.Now, $"Vanilla event registered for {newEvent.BuildingId}, start time {newEvent.StartTime}, end time {newEvent.EndTime}");

            InsertChronologically(newEvent);

            return true;
        }

        private bool TryEnsureUniqueStartTime(ushort buildingId, DateTime startTime, TimeSpan lead, TimeSpan span, out DateTime result)
        {
            result = startTime;
            if (startTime <= timeInfo.Now)
            {
                return true;
            }

            int retryCount = 0;
            do
            {
                if (!TryAdjustEventStartTime(buildingId, startTime, randomize: false, lead, span, out startTime))
                {
                    return false;
                }
                var existingEvent = upcomingEvents.FirstOrDefaultNode(e => e.StartTime == startTime);
                if (existingEvent == null)
                {
                    result = startTime;
                    return true;
                }

                startTime = existingEvent.Value.EndTime;
                ++retryCount;
            }
            while (retryCount < EventStartTimeAdjustmentMaximumRetryCount);

            return false;
        }

        private bool RemoveOldAndCanceledEvents()
        {
            bool eventsChanged = false;
            for (int i = finishedEvents.Count - 1; i >= 0; --i)
            {
                var finishedEvent = finishedEvents[i];
                bool isOldEvent = finishedEvent.DisorganizeEndTime < timeInfo.Now && finishedEvent.DisorganizeEndTime.Day != timeInfo.Now.Day;
                if (isOldEvent || MustCancelEvent(finishedEvent))
                {
                    finishedEvents.RemoveAt(i);
                    if (!isOldEvent)
                    {
                        eventsChanged = true;
                    }
                }
            }

            for (int i = activeEvents.Count - 1; i >= 0; --i)
            {
                if (MustCancelEvent(activeEvents[i]))
                {
                    Log.Debug(LogCategory.Events, $"The active event in building {activeEvents[i].BuildingId} must be canceled");
                    activeEvents.RemoveAt(i);
                    eventsChanged = true;
                }
            }

            if (upcomingEvents.Count == 0)
            {
                return eventsChanged;
            }

            var cityEvent = upcomingEvents.First;
            while (cityEvent != null)
            {
                if (MustCancelEvent(cityEvent.Value))
                {
                    Log.Debug(LogCategory.Events, $"The upcoming event in building {cityEvent.Value.BuildingId} must be canceled");
                    eventsChanged = true;
                    var nextEvent = cityEvent.Next;
                    upcomingEvents.Remove(cityEvent);
                    cityEvent = nextEvent;
                }
                else
                {
                    cityEvent = cityEvent.Next;
                }
            }

            return eventsChanged;
        }

        private bool MustCancelEvent(ICityEvent cityEvent)
        {
            if (!config.AreEventsEnabled && cityEvent is RealTimeCityEvent)
            {
                return true;
            }

            const Building.Flags flags = Building.Flags.Abandoned | Building.Flags.BurnedDown | Building.Flags.Collapsed
                | Building.Flags.Deleted | Building.Flags.Demolishing | Building.Flags.Evacuating | Building.Flags.Flooded;

            if (buildingManager.BuildingHasFlags(cityEvent.BuildingId, flags, includeZero: true))
            {
                return true;
            }

            if (cityEvent is VanillaEvent vanillaEvent)
            {
                var eventFlags = eventManager.GetEventFlags(vanillaEvent.EventId);

                if ((eventFlags & (EventData.Flags.Cancelled | EventData.Flags.Deleted)) != 0)
                {
                    return true;
                }

                if (eventFlags == 0 && cityEvent.StartTime < timeInfo.Now)
                {
                    return true;
                }

                return false;
            }

            return false;
        }

        public void AddEvent(ICityEvent ev, ushort buildingId, DateTime eventStartTime)
        {
            lock (eventsLock)
            {
                AddEventLocked(ev, buildingId, eventStartTime);
            }
        }

        private void AddEventLocked(ICityEvent ev, ushort buildingId, DateTime eventStartTime)
        {
            ev.Configure(buildingId, buildingManager.GetBuildingName(buildingId), eventStartTime);

            if (ev is RealTimeCityEvent rtEvent && rtEvent.Costs != null)
            {
                var buildingClass = buildingManager.GetBuildingClass(buildingId);

                int creationCost = Mathf.RoundToInt(rtEvent.Costs.Creation * 100f);
                Singleton<EconomyManager>.instance.FetchResource(EconomyManager.Resource.Construction, creationCost, buildingClass);
            }

            // Insert in chronological order
            InsertChronologically(ev);

            // Don't touch earliestEvent — that's only for random event throttling
            UpdateEventsToAttend(); // refresh the attend list now
            OnEventsChanged();
            Log.Debug(LogCategory.Events, timeInfo.Now, $"New manual event created for building {ev.BuildingId}, starts on {ev.StartTime}, ends on {ev.EndTime}");
        }

        public LinkedList<RealTimeCityEvent> GetUpcomingEventsForBuilding(ushort buildingId)
        {
            lock (eventsLock)
            {
                return new(upcomingEvents.OfType<RealTimeCityEvent>().Where(ev => ev.BuildingId == buildingId));
            }
        }

        public LinkedList<RealTimeCityEvent> GetPastEventsForBuilding(ushort buildingId)
        {
            lock (eventsLock)
            {
                return new(finishedEvents.OfType<RealTimeCityEvent>().Where(ev => ev.BuildingId == buildingId));
            }
        }

        public void RemoveEvent(RealTimeCityEvent cityEvent)
        {
            if (cityEvent == null)
            {
                return;
            }

            lock (eventsLock)
            {
                upcomingEvents.Remove(cityEvent);
                UpdateEventsToAttend();
            }

            Log.Debug(LogCategory.Events, $"RealTime: Removed event '{cityEvent.EventName}' " + $"on building {cityEvent.BuildingId} from upcoming events.");
        }

        public bool HasOngoingOrCleanupEvent(ushort buildingId, DateTime now)
        {
            var windows = eventWindows;
            for (int i = 0; i < windows.Length; ++i)
            {
                var w = windows[i];
                if (now >= w.Start && now < w.End && Array.IndexOf(w.Buildings, buildingId) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        public void RequestRevalidation(ushort buildingId)
        {
            if (buildingId == 0)
            {
                return;
            }

            lock (pendingLock)
            {
                pendingRevalidation.Add(buildingId);
            }
        }

        public bool IsEventAttendanceWindow(ushort buildingId, DateTime now)
        {
            // true from (PrepareStartTime - attendingTimeMargin) until EndTime, for the event building or its attendance buildings.
            // Cleanup (DisorganizeEndTime) only keeps the building open, attendees are free to leave.
            var windows = eventWindows;
            for (int i = 0; i < windows.Length; ++i)
            {
                var w = windows[i];
                if (now >= w.Start.AddHours(-attendingTimeMargin) && now < w.AttendEnd && Array.IndexOf(w.Buildings, buildingId) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private bool RevalidateUpcomingEventsLocked(ushort buildingId)
        {
            if (!BuildingWorkTimeManager.BuildingWorkTimeExist(buildingId))
            {
                return false;
            }

            var workTime = BuildingWorkTimeManager.GetBuildingWorkTime(buildingId);
            if (workTime.WorkDays == null || workTime.WorkShifts == null || workTime.WorkShifts.Length == 0)
            {
                return false;
            }

            bool changed = false;

            var node = upcomingEvents.First;
            while (node != null)
            {
                var ev = node.Value;
                node = node.Next;

                if (ev.BuildingId != buildingId || IsRaceOrParade(ev))
                {
                    continue;
                }

                // Preparation already started: the building is kept open for it, don't touch it.
                if (ev.PrepareStartTime <= timeInfo.Now)
                {
                    continue;
                }

                var lead = ev.PrepareLead;
                var span = ev.TotalSpan;
                if (FitsWorkTime(workTime, ev.PrepareStartTime, span))
                {
                    continue;
                }

                upcomingEvents.Remove(ev); // so it can't collide with itself
                changed = true;

                if (TryEnsureUniqueStartTime(buildingId, ev.StartTime, lead, span, out var newStart))
                {
                    if (ev is VanillaEvent vanilla)
                    {
                        eventManager.SetStartTime(vanilla.EventId, newStart);
                    }

                    ev.Configure(ev.BuildingId, ev.BuildingName, newStart);
                    InsertChronologically(ev);
                    Log.Debug(LogCategory.Events, timeInfo.Now, $"Event in building {buildingId} rescheduled to {newStart}");
                }
                else
                {
                    if (ev is VanillaEvent vanilla)
                    {
                        eventManager.CancelEvent(vanilla.EventId);
                    }

                    Log.Debug(LogCategory.Events, timeInfo.Now, $"Event in building {buildingId} cancelled: no slot within work hours");
                }
            }

            return changed;
        }

        private bool ProcessPendingRevalidations()
        {
            ushort[] ids;
            lock (pendingLock)
            {
                if (pendingRevalidation.Count == 0)
                {
                    return false;
                }

                ids = [.. pendingRevalidation];
                pendingRevalidation.Clear();
            }

            bool changed = false;
            for (int i = 0; i < ids.Length; ++i)
            {
                changed = RevalidateUpcomingEventsLocked(ids[i]) || changed;
            }

            return changed;
        }

        private void InsertChronologically(ICityEvent ev)
        {
            var before = upcomingEvents.FirstOrDefaultNode(e => e.StartTime >= ev.StartTime);
            if (before == null)
            {
                upcomingEvents.AddLast(ev);
            }
            else
            {
                upcomingEvents.AddBefore(before, ev);
            }
        }

        private void CreateRandomEvent(ushort buildingId)
        {
            string buildingClass = buildingManager.GetBuildingClassName(buildingId);
            if (string.IsNullOrEmpty(buildingClass))
            {
                return;
            }

            var newEvent = eventProvider.GetRandomEvent(buildingClass);
            if (newEvent == null)
            {
                return;
            }

            var startTime = upcomingEvents.Count == 0 ? timeInfo.Now : upcomingEvents.Last.Value.EndTime.Add(MinimumIntervalBetweenEvents);

            if (!TryAdjustEventStartTime(buildingId, startTime, randomize: true, newEvent.PrepareLead, newEvent.TotalSpan, out startTime))
            {
                return;
            }

            if (startTime < earliestEvent)
            {
                return;
            }

            earliestEvent = startTime.AddHours(randomizer.GetRandomValue(EventIntervalVariance));

            newEvent.Configure(buildingId, buildingManager.GetBuildingName(buildingId), startTime);
            upcomingEvents.AddLast(newEvent);
            OnEventsChanged();
            Log.Debug(LogCategory.Events, timeInfo.Now, $"New event created for building {newEvent.BuildingId}, starts on {newEvent.StartTime}, ends on {newEvent.EndTime}");
        }

        private bool TryAdjustEventStartTime(ushort buildingId, DateTime eventStartTime, bool randomize, TimeSpan lead, TimeSpan span, out DateTime result)
        {
            result = ApplyConfigWindow(eventStartTime, randomize);

            if (!BuildingWorkTimeManager.BuildingWorkTimeExist(buildingId))
            {
                return true;
            }

            var workTime = BuildingWorkTimeManager.GetBuildingWorkTime(buildingId);
            if (workTime.WorkDays == null || workTime.WorkShifts == null || workTime.WorkShifts.Length == 0)
            {
                return true; // no usable schedule: no restriction
            }

            var limit = result.AddDays(8);
            for (var c = result; c < limit; c = c.Add(EventStartTimeGranularity))
            {
                if (IsInConfigWindow(c) && FitsWorkTime(workTime, c - lead, span))
                {
                    result = c;
                    return true;
                }
            }

            return false;
        }

        private bool FitsWorkTime(BuildingWorkTimeManager.WorkTime workTime, DateTime start, TimeSpan span)
        {
            if (start < timeInfo.Now)
            {
                span -= timeInfo.Now - start;   // the past can't be changed
                start = timeInfo.Now;
            }

            var end = start + span;
            for (var t = start; t < end; t = t.Add(EventStartTimeGranularity))
            {
                if (!workTime.IsWorkingAt(t))
                {
                    return false;
                }
            }

            // last instant just before the end (end itself is exclusive)
            return workTime.IsWorkingAt(end.AddMinutes(-1));
        }

        private bool IsInConfigWindow(DateTime time)
        {
            GetConfigWindow(time, out float earliest, out float latest);
            return time.TimeOfDay.TotalHours >= earliest && time.TimeOfDay.TotalHours < latest;
        }

        private void GetConfigWindow(DateTime time, out float earliest, out float latest)
        {
            if (config.IsWeekendEnabled && time.IsWeekend())
            {
                earliest = config.EarliestHourEventStartWeekend;
                latest = config.LatestHourEventStartWeekend;
            }
            else
            {
                earliest = config.EarliestHourEventStartWeekday;
                latest = config.LatestHourEventStartWeekday;
            }
        }

        private DateTime ApplyConfigWindow(DateTime eventStartTime, bool randomize)
        {
            var result = eventStartTime;
            GetConfigWindow(result, out float earliest, out float latest);

            float randomOffset = randomize ? randomizer.GetRandomValue((uint)((latest - earliest) * 60f)) / 60f : 0;

            result = result.AddHours(randomOffset).RoundCeil(EventStartTimeGranularity);

            if (result.Hour >= latest)
            {
                return result.Date.AddHours(24 + earliest + randomOffset).RoundCeil(EventStartTimeGranularity);
            }

            if (result.Hour < earliest)
            {
                return result.AddHours(earliest - result.Hour + randomOffset).RoundCeil(EventStartTimeGranularity);
            }

            return result;
        }

        private void OnEventsChanged() => EventsChanged?.Invoke(this, EventArgs.Empty);

        private void PublishEventWindows(bool force = false)
        {
            windowScratch.Clear();
            windowScratch.AddRange(activeEvents);
            windowScratch.AddRange(finishedEvents);
            for (var node = upcomingEvents.First; node != null; node = node.Next)
            {
                windowScratch.Add(node.Value);
            }

            if (!force)
            {
                var current = eventWindows;
                bool same = current.Length == windowScratch.Count;
                for (int i = 0; same && i < current.Length; ++i)
                {
                    var e = windowScratch[i];
                    var w = current[i];
                    same = ReferenceEquals(w.Source, e) && w.Start == e.PrepareStartTime && w.End == e.DisorganizeEndTime && w.AttendEnd == e.EndTime;
                }

                if (same)
                {
                    return;
                }
            }

            var next = new EventWindow[windowScratch.Count];
            for (int i = 0; i < next.Length; ++i)
            {
                var e = windowScratch[i];
                var buildings = new List<ushort> { e.BuildingId };
                foreach (ushort b in e.GetAttendanceBuildings())
                {
                    buildings.Add(b);
                }

                next[i] = new EventWindow
                {
                    Source = e,
                    Start = e.PrepareStartTime,
                    End = e.DisorganizeEndTime,
                    AttendEnd = e.EndTime,
                    Buildings = [.. buildings]
                };
            }

            eventWindows = next;
        }

        private void RefreshAttendanceBuildings()
        {
            for (int i = 0; i < activeEvents.Count; ++i)
            {
                activeEvents[i].RefreshAttendanceBuildings();
            }

            for (var node = upcomingEvents.First; node != null; node = node.Next)
            {
                node.Value.RefreshAttendanceBuildings();
            }

            PublishEventWindows(force: true);
        }
    }
}
