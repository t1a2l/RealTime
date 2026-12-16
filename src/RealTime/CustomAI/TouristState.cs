// TouristState.cs

namespace RealTime.CustomAI
{
    /// <summary>
    /// Possible citizen's target states.
    /// </summary>
    internal enum TouristState : byte
    {
        /// <summary>The state is not defined. A good time to make a decision.</summary>
        Unknown,

        /// <summary>The citizen is going to shop in a commercial building.</summary>
        GoShopping,

        /// <summary>The citizen is shopping in a commercial building.</summary>
        Shopping,

        /// <summary>The citizen is going to relax.</summary>
        GoToRelax,

        /// <summary>The citizen is relaxing.</summary>
        Relaxing,

        /// <summary>The citizen is going to a party in a leisure building.</summary>
        GoToParty,

        /// <summary>The citizen is partying in a leisure building.</summary>
        Partying,

        /// <summary>The citizen is going to the hotel building.</summary>
        GoToHotel,

        /// <summary>The citizen is in the hotel building.</summary>
        AtHotel,

        /// <summary>The citizen is going to a business meeting in an office building.</summary>
        GoToBusinessMeeting,

        /// <summary>The citizen is in a business meeting in an office building.</summary>
        InBusinessMeeting,

        /// <summary>The citizen is going to a nature location.</summary>
        GoToNature,

        /// <summary>The citizen is enjoying nature.</summary>
        EnjoyingNature,

        /// <summary>The citizen is going to have a meal in a commercial building.</summary>
        GoToMeal,

        /// <summary>The citizen is having a meal in a commercial building.</summary>
        EatMeal,

        /// <summary>The citizen has to evacuate the current building (or area).</summary>
        Evacuating,

        /// <summary>The citizen is going to a shelter building.</summary>
        GoToShelter,

        /// <summary>The citizen is in a shelter building.</summary>
        InShelter,

        /// <summary>The citizen was in transition from one state to another.</summary>
        InTransition,

        /// <summary>The citizen is leaving the city.</summary>
        LeavingCity,
    }
}
