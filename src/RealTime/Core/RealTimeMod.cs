// RealTimeMod.cs

namespace RealTime.Core
{
    using System;
    using System.IO;
    using System.Linq;
    using CitiesHarmony.API;
    using ColossalFramework;
    using ColossalFramework.Globalization;
    using ColossalFramework.IO;
    using ColossalFramework.Plugins;
    using ICities;
    using RealTime.Config;
    using RealTime.GameConnection;
    using RealTime.Localization;
    using RealTime.Managers;
    using RealTime.UI;
    using RealTime.Utils;
    using SkyTools.Configuration;
    using SkyTools.Localization;
    using SkyTools.Tools;
    using SkyTools.UI;
    using UnityEngine;

    /// <summary>The main class of the Real Time mod.</summary>
    public class RealTimeMod : LoadingExtensionBase, IUserMod
    {
        /// <summary>
        /// Declares that Real Time's patches on citizen and building simulation steps may run on several threads at once.
        /// What is synchronized inside Real Time: the event lists (RealTimeEventManager, lock + copy-on-write snapshot of
        /// EventsToAttend), the manager dictionaries (SyncDictionary, atomic GetOrAdd/AddOrUpdate for read-modify-write),
        /// the event attendee counter (Interlocked). What Real Time cannot protect alone: game data that vanilla code also
        /// writes without any lock (CitizenUnit.m_goods, main park/campus/airport building buffers). Real Time writes those
        /// only under <see cref="SharedStateLock"/>; a multi-core host must set that to the lock it already uses for the
        /// same vanilla writes (Multi-Core Simulation Boost does). Without such a host everything runs on one thread as before.
        /// </summary>
        public static readonly bool MultiCoreSafe = true;

        /// <summary>
        /// Lock taken by Real Time around writes to shared game data (shop goods, main building buffers).
        /// A multi-core simulation mod replaces it with its own lock at load, so Real Time and vanilla writes exclude each other.
        /// </summary>
        public static object SharedStateLock = new();

        private const long WorkshopId = 3059406297;
        private const string NoWorkshopMessage = "Real Time can only run when subscribed to in Steam Workshop";

        public static readonly string modVersion = "2.8";
        private readonly string modPath = GetModPath();

        public static ConfigurationProvider<RealTimeConfig> configProvider;
        private RealTimeCore core;
        private ConfigUI configUI;
        private LocalizationProvider localizationProvider;

#if BENCHMARK
        /// <summary>
        /// Initializes a new instance of the <see cref="RealTimeMod"/> class.
        /// </summary>
        public RealTimeMod()
        {
            RealTimeBenchmark.Setup();
        }
#endif

        /// <summary>Gets the name of this mod.</summary>
        public string Name => "Real Time";

        /// <summary>Gets the description string of this mod.</summary>
        public string Description => "Adjusts the time flow and the Cims behavior to make them more real. Version: " + modVersion;

        /// <summary>Called when this mod is enabled.</summary>
        public void OnEnabled()
        {
            Log.Info("The 'Real Time' mod has been enabled, version: " + modVersion);
            configProvider = new ConfigurationProvider<RealTimeConfig>(RealTimeConfig.StorageId, Name, () => new RealTimeConfig(latestVersion: true));
            configProvider.LoadDefaultConfiguration();
            localizationProvider = new LocalizationProvider(Name, modPath);
            HarmonyHelper.DoOnHarmonyReady(() => PatchUtil.PatchAll());
            AtlasUtils.CreateAtlas();
        }

        /// <summary>Called when this mod is disabled.</summary>
        public void OnDisabled()
        {
            CloseConfigUI();
            if (configProvider?.IsDefault == true)
            {
                configProvider.SaveDefaultConfiguration();
            }

            if (HarmonyHelper.IsHarmonyInstalled)
            {
                PatchUtil.UnpatchAll();
            }



            Log.Info("The 'Real Time' mod has been disabled.");
        }

        /// <summary>Called when this mod's settings page needs to be created.</summary>
        /// <param name="helper">
        /// An <see cref="UIHelperBase"/> reference that can be used to construct the mod's settings page.
        /// </param>
        public void OnSettingsUI(UIHelperBase helper)
        {
            if (helper == null || configProvider == null)
            {
                return;
            }

            if (configProvider.Configuration == null)
            {
                Log.Warning("The 'Real Time' mod wants to display the configuration page, but the configuration is unexpectedly missing.");
                configProvider.LoadDefaultConfiguration();
            }

            IViewItemFactory itemFactory = new CitiesViewItemFactory(helper);
            CloseConfigUI();
            configUI = ConfigUI.Create(configProvider, itemFactory);
            ApplyLanguage();
            if (localizationProvider != null)
            {
                configUI?.UpdateModalTranslations(localizationProvider);
            }
        }

        public override void OnCreated(ILoading loading)
        {
            base.OnCreated(loading);
            try
            {
                AcademicYearManager.Init();
                BankPostOfficeVisitManager.Init();
                BuildingWorkTimeManager.Init();
                EventRouteTimeManager.Init();
                FireBurnTimeManager.Init();
                HotelManager.Init();
                CommercialBuildingTypesManager.Init();
                ParkBuildingTypesManager.Init();
                TouristManager.Init();
            }
            catch (Exception e)
            {
                Debug.LogError(e.ToString());
                AcademicYearManager.Deinit();
                BankPostOfficeVisitManager.Deinit();
                BuildingWorkTimeManager.Deinit();
                EventRouteTimeManager.Deinit();
                FireBurnTimeManager.Deinit();
                CommercialBuildingTypesManager.Deinit();
                ParkBuildingTypesManager.Deinit();
                TouristManager.Deinit();
            }
        }

        /// <summary>
        /// Called when a game level is loaded. If applicable, activates the Real Time mod for the loaded level.
        /// </summary>
        /// <param name="mode">The <see cref="LoadMode"/> a game level is loaded in.</param>
        public override void OnLevelLoaded(LoadMode mode)
        {
            switch (mode)
            {
                case LoadMode.LoadGame:
                case LoadMode.NewGame:
                case LoadMode.LoadScenario:
                case LoadMode.NewGameFromScenario:
                    break;

                default:
                    return;
            }

            Log.Info($"The 'Real Time' mod starts, game mode {mode}.");

            var compatibility = Compatibility.Create(localizationProvider);

            if (configProvider.Configuration.AdvancedLoggingMode)
            {
                Log.SetupDebug(Name, LogCategory.Generic, LogCategory.Movement, LogCategory.Simulation, LogCategory.State, LogCategory.Schedule, LogCategory.Events, LogCategory.Advanced);
            }
            else if (configProvider.Configuration.LoggingMode)
            {
                Log.SetupDebug(Name, LogCategory.Generic, LogCategory.Movement, LogCategory.Simulation, LogCategory.State, LogCategory.Schedule, LogCategory.Events);
            }
            else
            {
                Log.SetupDebug(Name, LogCategory.Generic);
            }


            bool isNewGame = mode == LoadMode.NewGame || mode == LoadMode.NewGameFromScenario;
            core = RealTimeCore.Run(configProvider, modPath, localizationProvider, isNewGame, compatibility);
            if (core == null)
            {
                Log.Warning("Showing a warning message to user because the mod isn't working");
                MessageBox.Show(
                    localizationProvider.Translate(TranslationKeys.Warning),
                    localizationProvider.Translate(TranslationKeys.ModNotWorkingMessage));
            }
            else
            {
                CheckCompatibility(compatibility);
            }

            var buildings = Singleton<BuildingManager>.instance.m_buildings;

            for (int index = 1; index < buildings.m_size; index++)
            {
                ushort buildingId = (ushort)index;
                ref var building = ref buildings.m_buffer[buildingId];
                if ((building.m_flags & Building.Flags.Created) != 0)
                {
                    ResourceSlowdownManager.ClearGarbageAndMailBufferForOldVersion(building);
                    BuildingWorkTimeManager.BuildingWorkTimeCheck(buildingId, building.Info);
                    AcademicYearManager.AcademicYearCheck(buildingId, building.Info);
                    CommercialBuildingTypesManager.CommercialBuildingTypeCheck(buildingId, building.Info);
                    ParkBuildingTypesManager.ParkBuildingTypeCheck(buildingId);
                    if (BuildingManagerConnection.IsHotel(buildingId))
                    {
                        HotelManager.HotelCheck(buildingId, ref building, "loaded");
                    }
                }
            }

            RealTimeConfig.IsCityReady = true;
            configProvider.Configuration.ApplyWeekendSetting();
        }

        /// <summary>
        /// Called when a game level is about to be unloaded. If the Real Time mod was activated for this level,
        /// deactivates the mod for this level.
        /// </summary>
        public override void OnLevelUnloading()
        {
            if (core != null)
            {
                Log.Info("The 'Real Time' mod stops.");
                core.Stop();
                core = null;
            }

            configProvider.LoadDefaultConfiguration();
            RealTimeConfig.IsCityReady = false;
        }

        private static string GetModPath()
        {
            string addonsPath = Path.Combine(DataLocation.localApplicationData, "Addons");
            string localModsPath = Path.Combine(addonsPath, "Mods");
            string localModPath = Path.Combine(localModsPath, "RealTime");

            if (Directory.Exists(localModPath))
            {
                return localModPath;
            }

            var pluginInfo = PluginManager.instance.GetPluginsInfo().FirstOrDefault(pi => pi.publishedFileID.AsUInt64 == WorkshopId);

            return pluginInfo?.modPath;
        }

        private void CheckCompatibility(Compatibility compatibility)
        {
            if (core == null)
            {
                return;
            }

            string message = null;
            bool incompatibilitiesDetected = configProvider.Configuration.ShowIncompatibilityNotifications
                && compatibility.AreAnyIncompatibleModsActive(out message);

            if (core.IsRestrictedMode)
            {
                message += localizationProvider.Translate(TranslationKeys.RestrictedMode);
            }

            if (incompatibilitiesDetected || core.IsRestrictedMode)
            {
                Notification.Notify(Name + " - " + localizationProvider.Translate(TranslationKeys.Warning), message);
            }
        }

        private void ApplyLanguage()
        {
            if (!SingletonLite<LocaleManager>.exists || localizationProvider == null)
            {
                return;
            }

            if (localizationProvider.LoadTranslation(LocaleManager.instance.language))
            {
                localizationProvider.SetEnglishUSFormatsState(configProvider.Configuration.UseEnglishUSFormats);
                core?.Translate(localizationProvider);
            }

            configUI?.Translate(localizationProvider);
        }

        private void CloseConfigUI()
        {
            if (configUI != null)
            {
                configUI.Close();
                configUI = null;
            }
        }
    
    }
}
