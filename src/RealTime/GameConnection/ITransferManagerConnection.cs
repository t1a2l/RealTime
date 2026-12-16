// ITransferManagerConnection.cs

namespace RealTime.GameConnection
{
    /// <summary>An interface for the game logic related to the transfer management.</summary>
    internal interface ITransferManagerConnection
    {
        /// <summary>
        /// Adds an outgoing transfer offer that originates from the current position of a citizen
        /// with specified ID.
        /// </summary>
        /// <param name="citizenId">
        /// The ID of the citizen whose position is the transfer offer origin.
        /// </param>
        /// <param name="reason">The transfer reason for the offer.</param>
        void AddOutgoingOfferFromCurrentPosition(uint citizenId, TransferManager.TransferReason reason);

        /// <summary>
        /// Adds an active outgoing transfer offer for a citizen with specified ID that originates from
        /// the position of the specified building.
        /// </summary>
        /// <param name="citizenId">The ID of the citizen the offer is for.</param>
        /// <param name="buildingId">The ID of the building whose position is the transfer offer origin.</param>
        /// <param name="reason">The transfer reason for the offer.</param>
        void AddOutgoingOfferFromBuilding(uint citizenId, ushort buildingId, TransferManager.TransferReason reason);
    }
}
