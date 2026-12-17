// TouristRelaxType.cs

namespace RealTime.CustomAI
{
    /// <summary>Where a tourist that goes to relax looks for a place.</summary>
    internal enum TouristRelaxType : byte
    {
        /// <summary>Any entertainment place the game finds.</summary>
        Any = 0,

        /// <summary>A leisure building (going out at night).</summary>
        LeisureBuilding = 1,

        /// <summary>A park nearby.</summary>
        Park = 2,
    }
}
