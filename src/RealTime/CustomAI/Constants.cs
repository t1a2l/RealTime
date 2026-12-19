// Constants.cs

namespace RealTime.CustomAI
{
    /// <summary>A static class containing various constant values for the custom logic classes.</summary>
    internal static class Constants
    {
        /// <summary>The goods amount to buy for one citizens at one time.</summary>
        public const int ShoppingGoodsAmount = 100;

        /// <summary>A distance in game units where to search a 'local' building.</summary>
        public const float LocalSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 5;

        /// <summary>A distance in game units where to search a leisure building.</summary>
        public const float LeisureSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 10;

        /// <summary>A distance in game units where to search a hotel.</summary>
        public const float HotelSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 50;

        /// <summary>A distance in game units where to search a building.</summary>
        public const float MaxSearchDistance = BuildingManager.BUILDINGGRID_CELL_SIZE * 50;

        /// <summary>A chance in percent for a citizen to stay home until next scheduled action.</summary>
        public const uint StayHomeAllDayChance = 2u;

        /// <summary>A chance in percent that a citizen going on vacation will cause his/her family members to go on vacation too.</summary>
        public const uint FamilyVacationChance = 30u;

        /// <summary>A chance in percent for a citizen to findsome other facility if they continue shopping/relaxing.</summary>
        public const uint FindAnotherShopOrEntertainmentChance = 50u;

        /// <summary>A chance in percent for a citizen to go shopping in the night.</summary>
        public const uint NightShoppingChance = 20u;

        /// <summary>A chance in percent for a citizen to go to a leisure building in the night instead of usual entertainment.</summary>
        public const uint NightLeisureChance = 70u;

        /// <summary>A chance in percent for a senior to go to an elder care facility for entertainment.</summary>
        public const uint SeniorElderCareVisitChance = 50u;

        /// <summary>A chance in percent for a tourist to find a hotel for sleepover.</summary>
        public const uint FindHotelChance = 60;

        /// <summary>A chance in percent for a tourist to go shopping.</summary>
        public const uint TouristShoppingChance = 50;

        /// <summary>A chance in percent for a tourist to go to an event.</summary>
        public const uint TouristEventChance = 70;

        /// <summary>A chance in percent for a citizen to still go to an open air event (concert, parade) in bad weather.</summary>
        public const uint BadWeatherOpenAirEventChance = 20u;

        /// <summary>A hard coded game value describing a 'do nothing' probability for a tourist.</summary>
        public const int TouristDoNothingProbability = 5000;

        /// <summary>The amount of hours the citizen will spend preparing to work and not going out.</summary>
        public const float PrepareToWorkHours = 1f;

        /// <summary>The amount of hours the citizen will spend preparing to school and not going out.</summary>
        public const float PrepareToSchoolHours = 1f;

        /// <summary>An assumed maximum travel time to a target building (in hours).</summary>
        public const float MaxTravelTime = 4f;

        /// <summary>An assumed minimum travel time to a target building (in hours).</summary>
        public const float MinTravelTime = 0.5f;

        /// <summary>An earliest hour when citizens wake up at home.</summary>
        public const float EarliestWakeUp = 5.5f;

        /// <summary>A chance in percent that a virtual citizen will not be realized in 'few virtual citizens' mode.</summary>
        public const uint FewVirtualCitizensChance = 20;

        /// <summary>A chance in percent that a virtual citizen will not be realized in 'many virtual citizen' mode.</summary>
        public const uint ManyVirtualCitizensChance = 50;

        /// <summary>A precipitation threshold that indicates when the citizens think it's a bad weather.</summary>
        public const float BadWeatherPrecipitationThreshold = 0.05f;

        /// <summary>The minimum probability that a citizen will stay inside a building on any precipitation.</summary>
        public const uint MinimumStayInsideChanceOnPrecipitation = 85u;

        /// <summary>The interval in minutes for the buildings problem timers.</summary>
        public const int ProblemTimersInterval = 10;

        /// <summary>The chance of a young female to get pregnant.</summary>
        public const uint YoungFemalePregnancyChance = 50u;

        /// <summary>The average distance a citizen can travel for (walking, by car, by public transport) during a single simulation cycle.
        /// This value was determined empirically.</summary>
        public const float AverageTravelDistancePerCycle = 450f;

        /// <summary>The maximum number of buildings (of one zone type) that are in construction or upgrading process.</summary>
        public const int MaximumBuildingsInConstruction = 50;

        /// <summary>The minimum time in hours before a citizen can have a meal at work or school.</summary>
        public const float MinimumWorkOrSchoolTimeBeforeMeal = 2.5f;

        /// <summary>The minimum time in hours that a citizen should spend at work or school after having a meal.</summary>
        public const float MinimumWorkOrSchoolTimeAfterMeal = 1.0f;

        /// <summary>A precise chance (percent multiplied by 100) for a citizen to get sick at work or school on each simulation update.</summary>
        public const uint SickAtWorkOrSchoolChance = 5u;

        /// <summary>A chance in percent for a citizen who is sick away from home (work, school, shopping, events) to go home.</summary>
        public const uint SickGoHomeChance = 65u;

        /// <summary>A chance in percent for a citizen who is sick away from home to walk to a nearby clinic.
        /// The rest of the time an ambulance is called.</summary>
        public const uint SickWalkToClinicChance = 30u;

        /// <summary>The minimum health level for a sick citizen to rest at home instead of calling for medical care right away.</summary>
        public const uint SickRestAtHomeMinHealth = 40u;

        /// <summary>A chance in percent for a sick citizen resting at home to recover on each simulation update.</summary>
        public const uint SickRecoverAtHomeChance = 8u;

        /// <summary>A chance in percent for a sick citizen resting at home to look for medical care on each simulation update.</summary>
        public const uint SickSeekCareAtHomeChance = 5u;

        /// <summary>A chance in percent for a resident to have a weekly hobby.</summary>
        public const uint HobbyChance = 30u;

        /// <summary>A chance in percent for a resident to skip a hobby session on a given day.</summary>
        public const uint HobbySkipChance = 10u;

        /// <summary>The duration of a hobby session in hours.</summary>
        public const float HobbySessionHours = 1.5f;

        /// <summary>The minimum time in hours a citizen stays at a hobby session when arriving late.</summary>
        public const float HobbyMinimumSessionHours = 0.5f;

        /// <summary>How many hours before the departure time a citizen schedules going to the hobby.</summary>
        public const float HobbyPrepareHours = 1.5f;

        /// <summary>How many hours after the session start a citizen can still go to the hobby.</summary>
        public const float HobbyLateStartHours = 0.25f;

        /// <summary>The earliest hour of the day to search for a hobby building (most buildings are open by then).</summary>
        public const float HobbySearchEarliestHour = 8f;

        /// <summary>The latest hour of the day to search for a hobby building.</summary>
        public const float HobbySearchLatestHour = 20f;
    }
}
