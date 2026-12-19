// RealTimeInfoPanelBase.cs

namespace RealTime.UI
{
    using System;
    using System.Text;
    using ColossalFramework;
    using ColossalFramework.UI;
    using RealTime.CustomAI;
    using RealTime.Events;
    using RealTime.GameConnection;
    using SkyTools.Localization;
    using SkyTools.Tools;
    using SkyTools.UI;
    using static Localization.TranslationKeys;

    /// <summary>A base class for the customized world info panels.</summary>
    /// <typeparam name="T">The type of the game world info panel to customize.</typeparam>
    /// <remarks>Initializes a new instance of the <see cref="RealTimeInfoPanelBase{T}"/> class.</remarks>
    /// <param name="panelName">Name of the game's panel object.</param>
    /// <param name="residentAI">The custom resident AI.</param>
    /// <param name="localizationProvider">The localization provider to use for text translation.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="residentAI"/> or <paramref name="localizationProvider"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="panelName"/> is null or an empty string.
    /// </exception>
    internal abstract class RealTimeInfoPanelBase<T>(string panelName, RealTimeResidentAI<ResidentAI, Citizen> residentAI, ILocalizationProvider localizationProvider) : CustomInfoPanelBase<T>(panelName) where T : WorldInfoPanel
    {
        private const string ComponentId = "RealTimeInfoSchedule";
        private const string AgeEducationLabelName = "AgeEducation";
        private const float LineHeight = 14f;

        private readonly RealTimeResidentAI<ResidentAI, Citizen> residentAI = residentAI ?? throw new ArgumentNullException(nameof(residentAI));
        private readonly ILocalizationProvider localizationProvider = localizationProvider ?? throw new ArgumentNullException(nameof(localizationProvider));

        // private readonly ITimeInfo timeInfo;
        private UILabel scheduleLabel;
        private float originalItemsPanelHeight;
        private float originalInfoPanelHeight;
        private float shownLabelHeight = -1f;

        // The panel is reused. This cache must always be associated with a citizen.
        private uint cachedCitizenId;
        private Citizen.Location cachedLocation;
        private CitizenSchedule scheduleCopy;
        private bool hasCachedDisplayState;
        private int updateCounter;

        /// <summary>Builds up the custom UI objects for the info panel.</summary>
        /// <returns><c>true</c> on success; otherwise, <c>false</c>.</returns>
        protected sealed override bool InitializeCore()
        {
            var statusLabel = ItemsPanel.Find<UILabel>(AgeEducationLabelName);

            if (statusLabel == null)
            {
                return false;
            }

            originalItemsPanelHeight = ItemsPanel.height;
            originalInfoPanelHeight = ItemsPanel.parent.height;

            scheduleLabel = UIComponentTools.CreateCopy(statusLabel, ItemsPanel, ComponentId);

            // Long lines (instance flags in debug mode) wrap inside the panel, and the label grows to fit them.
            scheduleLabel.autoSize = false;
            scheduleLabel.width = 270;
            scheduleLabel.wordWrap = true;
            scheduleLabel.autoHeight = true;
            scheduleLabel.zOrder = statusLabel.zOrder + 1;
            scheduleLabel.isVisible = false;
            scheduleLabel.text = string.Empty;
            scheduleLabel.height = 0;

            ClearCustomPanelState();
            return true;
        }

        /// <summary>Disables the custom citizen info panel, if it is enabled.</summary>
        protected sealed override void DisableCore()
        {
            if (scheduleLabel == null)
            {
                return;
            }

            ItemsPanel.RemoveUIComponent(scheduleLabel);
            UnityEngine.Object.Destroy(scheduleLabel.gameObject);
            scheduleLabel = null;
        }

        /// <summary>Updates the citizen information for the citizen with specified ID.</summary>
        /// <param name="citizenId">The citizen ID.</param>
        /// <param name="debugMode">debugMode.</param>
        protected void UpdateCitizenInfo(uint citizenId, bool debugMode)
        {
            updateCounter++;

            if (citizenId == 0)
            {
                DebugPanel("invalid citizen ID: 0");
                ClearCustomPanelState();
                HideCustomPanel();
                return;
            }

            var citizenManager = Singleton<CitizenManager>.instance;

            if (citizenId >= citizenManager.m_citizens.m_buffer.Length)
            {
                DebugPanel($"citizen ID out of range: {citizenId}");
                ClearCustomPanelState();
                HideCustomPanel();
                return;
            }

            var citizen = Singleton<CitizenManager>.instance.m_citizens.m_buffer[citizenId];

            if ((citizen.m_flags & Citizen.Flags.Created) == 0)
            {
                DebugPanel($"citizen is not created: {citizenId}");
                ClearCustomPanelState();
                HideCustomPanel();
                return;
            }

            // Get a *copy* of the schedule; the panel must not mutate the live schedule.
            var schedule = residentAI.GetCitizenSchedule(citizenId);

            if (schedule.LastScheduledState == ResidentState.Ignored)
            {
                DebugPanel($"citizen {citizenId} is ignored");
                cachedCitizenId = citizenId;
                hasCachedDisplayState = false;
                HideCustomPanel();
                return;
            }

            var currentLocation = citizen.CurrentLocation;
            bool citizenChanged = cachedCitizenId != 0 && cachedCitizenId != citizenId;

            if (citizenChanged)
            {
                DebugPanel($"citizen changed {cachedCitizenId} -> {citizenId}; invalidating panel cache");

                hasCachedDisplayState = false;
                scheduleCopy = default;
            }


            bool changed = !hasCachedDisplayState || cachedCitizenId != citizenId || !HasSameDisplayedState(citizen, currentLocation, schedule, scheduleCopy, cachedLocation);

            if (!changed && scheduleLabel != null && scheduleLabel.isVisible)
            {
                DebugPanel($"citizen {citizenId}: display state unchanged");
                return;
            }

            cachedCitizenId = citizenId;
            cachedLocation = currentLocation;
            scheduleCopy = schedule;
            hasCachedDisplayState = true;

            DebugPanel($"citizen {citizenId}: rebuilding panel; location={currentLocation}, active={schedule.ActiveTravelState}, next={schedule.ScheduledState}, current={schedule.CurrentState}");

            BuildTextInfo(citizenId, citizen, ref schedule, debugMode);
        }

        private static bool HasSameDisplayedState(Citizen citizen, Citizen.Location currentLocation, in CitizenSchedule left, in CitizenSchedule right, Citizen.Location previousLocation)
        {
            if (currentLocation != previousLocation)
            {
                return false;
            }

            if (left.ActiveTravelState != right.ActiveTravelState ||
                left.CurrentState != right.CurrentState ||
                left.ScheduledState != right.ScheduledState ||
                left.LastScheduledState != right.LastScheduledState ||
                left.ScheduledMealType != right.ScheduledMealType ||
                left.LastScheduledMealType != right.LastScheduledMealType ||
                left.ScheduledStateTime != right.ScheduledStateTime ||
                left.VacationDaysLeft != right.VacationDaysLeft ||
                left.HobbyType != right.HobbyType ||
                left.HobbyBuilding != right.HobbyBuilding)
            {
                return false;
            }

            bool isStudent = IsStudent(citizen);

            if (isStudent)
            {
                return left.SchoolStatus == right.SchoolStatus && left.SchoolClass == right.SchoolClass;
            }

            return left.WorkStatus == right.WorkStatus && left.WorkShift == right.WorkShift && left.ShiftIndex == right.ShiftIndex;
        }

        private static bool IsStudent(Citizen citizen)
        {
            var ageGroup = Citizen.GetAgeGroup(citizen.m_age);
            return (citizen.m_flags & Citizen.Flags.Student) != 0 || ageGroup == Citizen.AgeGroup.Child || ageGroup == Citizen.AgeGroup.Teen;
        }

        private void BuildTextInfo(uint citizenId, Citizen citizen, ref CitizenSchedule schedule, bool debugMode)
        {
            if (scheduleLabel == null)
            {
                return;
            }

            var info = new StringBuilder(256);
            float labelHeight = 0;

            if (debugMode)
            {
                AppendLine(info, ref labelHeight, "CitizenId", citizenId);
                AppendLine(info, ref labelHeight, "CurrentLocation", citizen.CurrentLocation);
                AppendLine(info, ref labelHeight, "CitizenInstance", citizen.m_instance);
                AppendLine(info, ref labelHeight, "VisitBuilding", citizen.m_visitBuilding);
                AppendLine(info, ref labelHeight, "HomeBuilding", citizen.m_homeBuilding);
                AppendLine(info, ref labelHeight, "WorkBuilding", citizen.m_workBuilding);
                AppendLine(info, ref labelHeight, "PanelUpdate", updateCounter);

                if (TryGetCitizenInstance(citizenId, citizen, out var instance))
                {
                    AppendLine(info, ref labelHeight, "InstanceCitizen", instance.m_citizen);
                    AppendLine(info, ref labelHeight, "InstanceFlags", instance.m_flags);
                    AppendLine(info, ref labelHeight, "InstanceTargetBuilding", instance.m_targetBuilding);
                }
                else
                {
                    AppendLine(info, ref labelHeight, "Instance", "Invalid");
                }

                string plannedState = schedule.LastScheduledState.ToString();

                string plannedAction = localizationProvider.Translate("ScheduledAction." + plannedState);

                DebugPanel($"render citizen={citizenId}; LastScheduledState={plannedState}; translated='{plannedAction}'; length={plannedAction?.Length ?? -1}");
            }

            // "ScheduledState" – next thing to do
            string scheduledStateLabel = localizationProvider.Translate(ScheduledState);
            string scheduledState = TranslateScheduledState(schedule.ScheduledState, schedule.ScheduledStateTime, schedule.ScheduledMealType);

            // "Next scheduled action time"
            if (schedule.ScheduledStateTime != default)
            {
                string label = localizationProvider.Translate(ScheduledStateTime);
                string value = CityEventBase.RoundToMinute(schedule.ScheduledStateTime).ToString("t", localizationProvider.CurrentCulture);
                scheduledState += " " + label + " " + value;
            }

            AppendTranslatedLine(info, ref labelHeight, scheduledStateLabel, scheduledState);

            string currentStateLabel = localizationProvider.Translate(CurrentState);

            string currentStateAction;

            // "Going to" – active travel
            if (citizen.CurrentLocation == Citizen.Location.Moving && schedule.ActiveTravelState != ResidentState.Unknown)
            {
                currentStateAction = localizationProvider.Translate("ActiveTravelState." + schedule.ActiveTravelState);
            }
            else
            {
                // "Current state"
                currentStateAction = localizationProvider.Translate(CurrentState + "." + schedule.CurrentState);

                if (schedule.CurrentState == ResidentState.EatMeal && schedule.CurrentMealType != MealType.None)
                {
                    string mealType = localizationProvider.Translate("MealType." + schedule.CurrentMealType);

                    if (!string.IsNullOrEmpty(mealType))
                    {
                        currentStateAction += " " + mealType;
                    }
                }
                else if (schedule.CurrentState == ResidentState.AtHobby && schedule.HasHobby)
                {
                    string hobby = localizationProvider.Translate("AtHobby." + schedule.HobbyType);
                    if (!string.IsNullOrEmpty(hobby))
                    {
                        currentStateAction = hobby;
                    }
                }
                else if (schedule.CurrentState == ResidentState.Relaxing && citizen.CurrentLocation == Citizen.Location.Visit && schedule.Hint != ScheduleHint.AttendingEvent)
                {
                    string activityKey = BuildingManagerConnection.GetRelaxActivityKey(citizen.m_visitBuilding);
                    if (activityKey != null)
                    {
                        string activity = localizationProvider.Translate(activityKey);
                        if (!string.IsNullOrEmpty(activity))
                        {
                            currentStateAction = activity;
                        }
                    }
                }
            }

            AppendTranslatedLine(info, ref labelHeight, currentStateLabel, currentStateAction);

            // School / work info (unchanged in spirit)
            AppendSchoolOrWorkInfo(info, ref labelHeight, citizen, ref schedule);

            AppendHobbyInfo(info, ref labelHeight, ref schedule);

            scheduleLabel.text = info.ToString();
            SetCustomPanelVisibility(scheduleLabel, info.Length > 0);
            UpdatePanelHeight();
        }

        // SetCustomPanelVisibility only resizes the panel when the label is shown or hidden,
        // so grow or shrink it here when the number of lines changes while it stays visible.
        private void UpdatePanelHeight()
        {
            var parent = ItemsPanel.parent;
            if (parent?.isVisible != true || !scheduleLabel.isVisible)
            {
                shownLabelHeight = -1f;
                return;
            }

            if (scheduleLabel.height == shownLabelHeight)
            {
                return;
            }

            shownLabelHeight = scheduleLabel.height;
            ItemsPanel.PerformLayout();
            var lastComponent = ItemsPanel.components[ItemsPanel.components.Count - 1];
            float delta = lastComponent.relativePosition.y + lastComponent.height + ItemsPanel.autoLayoutPadding.vertical - originalItemsPanelHeight;
            parent.height = originalInfoPanelHeight + Math.Max(0f, delta);
        }

        // Schedule hours are floats such as 7.9999995 for 8:00; rounding to whole minutes avoids showing 07:59.
        private string FormatHour(float hour)
        {
            int minutes = (int)Math.Round(hour * 60f) % (24 * 60);
            if (minutes < 0)
            {
                minutes += 24 * 60;
            }

            return DateTime.Today.AddMinutes(minutes).ToString("t", localizationProvider.CurrentCulture);
        }

        private string TranslateScheduledState(ResidentState state, DateTime stateTime, MealType mealType)
        {
            string scheduledState;
            if (state == ResidentState.Unknown && stateTime != default)
            {
                scheduledState = localizationProvider.Translate("ScheduledState." + state + "At");
            }
            else
            {
                scheduledState = localizationProvider.Translate("ScheduledState." + state);
            }

            if (state == ResidentState.GoToMeal && mealType != MealType.None)
            {
                string translatedMeal = localizationProvider.Translate("MealType." + mealType);

                if (!string.IsNullOrEmpty(translatedMeal))
                {
                    scheduledState += " " + translatedMeal;
                }
            }

            return scheduledState;
        }

        private void AppendSchoolOrWorkInfo(StringBuilder info, ref float labelHeight, Citizen citizen, ref CitizenSchedule schedule)
        {
            if (IsStudent(citizen))
            {
                if (schedule.SchoolClass == SchoolClass.NoSchool)
                {
                    return;
                }

                string schoolClass = localizationProvider.Translate("SchoolClass." + schedule.SchoolClass);

                if (string.IsNullOrEmpty(schoolClass))
                {
                    return;
                }

                string schoolStartHour = FormatHour(schedule.SchoolClassStartTime);
                string schoolEndHour = FormatHour(schedule.SchoolClassEndTime);

                AppendLine(info, ref labelHeight, null, schoolClass + ": " + schoolStartHour + " - " + schoolEndHour);

                if (schedule.SchoolStatus == SchoolStatus.OnVacation)
                {
                    string vacation = localizationProvider.Translate(SchoolStatusOnVacation);

                    if (!string.IsNullOrEmpty(vacation))
                    {
                        info.Append(' ');
                        info.AppendFormat(vacation, schedule.VacationDaysLeft);
                    }
                }

                return;
            }

            if (schedule.WorkShift == WorkShift.Unemployed || schedule.ShiftIndex == -1)
            {
                return;
            }

            int shift = schedule.ShiftIndex + 1;
            string workShift = localizationProvider.Translate("WorkShift." + schedule.WorkShift);

            if (string.IsNullOrEmpty(workShift))
            {
                return;
            }

            string workStartHour = FormatHour(schedule.WorkShiftStartTime);
            string workEndHour = FormatHour(schedule.WorkShiftEndTime);

            AppendLine(info, ref labelHeight, null, workShift + " " + shift + ": " + workStartHour + " - " + workEndHour);

            if (schedule.WorkStatus == WorkStatus.OnVacation)
            {
                string vacation = localizationProvider.Translate(WorkStatusOnVacation);

                if (!string.IsNullOrEmpty(vacation))
                {
                    info.Append(Environment.NewLine);
                    info.AppendFormat(vacation, schedule.VacationDaysLeft);
                }
            }
        }

        private void AppendHobbyInfo(StringBuilder info, ref float labelHeight, ref CitizenSchedule schedule)
        {
            if (!schedule.HasHobby || schedule.HobbyBuilding == 0)
            {
                return;
            }

            string hobby = localizationProvider.Translate("HobbyType." + schedule.HobbyType);
            if (string.IsNullOrEmpty(hobby))
            {
                return;
            }

            string[] dayNames = localizationProvider.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;
            var days = new StringBuilder();
            for (int day = 0; day < 7; day++)
            {
                // Start the week on Monday
                int dayOfWeek = (day + 1) % 7;
                if ((schedule.HobbyDays & (1 << dayOfWeek)) != 0)
                {
                    if (days.Length > 0)
                    {
                        days.Append(", ");
                    }

                    days.Append(dayNames[dayOfWeek]);
                }
            }

            string startHour = FormatHour(schedule.HobbyStartHour);

            AppendLine(info, ref labelHeight, null, hobby + " (" + days + "): " + startHour);
        }

        private static bool TryGetCitizenInstance(uint citizenId, Citizen citizen, out CitizenInstance instance)
        {
            instance = default;

            ushort instanceId = citizen.m_instance;
            var manager = Singleton<CitizenManager>.instance;

            if (instanceId == 0 || instanceId >= manager.m_instances.m_buffer.Length)
            {
                return false;
            }

            instance = manager.m_instances.m_buffer[instanceId];

            return (instance.m_flags & CitizenInstance.Flags.Created) != 0 && instance.m_citizen == citizenId;
        }

        private void ClearCustomPanelState()
        {
            cachedCitizenId = 0;
            cachedLocation = default;
            scheduleCopy = default;
            hasCachedDisplayState = false;
        }

        private void HideCustomPanel()
        {
            if (scheduleLabel == null)
            {
                return;
            }

            scheduleLabel.text = string.Empty;
            scheduleLabel.height = 0;
            SetCustomPanelVisibility(scheduleLabel, false);
            shownLabelHeight = -1f;
        }

        private static void AppendTranslatedLine(StringBuilder info, ref float labelHeight, string key, string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            AppendLine(info, ref labelHeight, key, value);
        }

        private static void AppendLine(StringBuilder info, ref float labelHeight, string label, object value)
        {
            if (info.Length > 0)
            {
                info.AppendLine();
            }

            if (!string.IsNullOrEmpty(label))
            {
                info.Append(label).Append(": ");
            }

            info.Append(value);
            labelHeight += LineHeight;
        }

        private void DebugPanel(string message) => Log.Debug(LogCategory.State, SimulationManager.instance.m_currentGameTime, $"InfoPanel update #{updateCounter}: {message}");
    }
}
