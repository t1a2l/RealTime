// HobbyType.cs

namespace RealTime.CustomAI
{
    /// <summary>The weekly hobby of a resident.</summary>
    internal enum HobbyType : byte
    {
        /// <summary>Not decided yet.</summary>
        None = 0,

        /// <summary>Decided: the resident has no hobby.</summary>
        NoHobby = 1,

        /// <summary>Sports practice in a sports park.</summary>
        Sport = 2,

        /// <summary>Working out in a gym.</summary>
        Fitness = 3,

        /// <summary>A class in a library.</summary>
        Study = 4,
    }
}
