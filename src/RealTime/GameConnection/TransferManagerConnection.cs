// TransferManagerConnection.cs

namespace RealTime.GameConnection
{
    /// <summary>The default implementation of the <see cref="ITransferManagerConnection"/> interface.</summary>
    /// <seealso cref="ITransferManagerConnection"/>
    internal sealed class TransferManagerConnection : ITransferManagerConnection
    {
        /// <summary>
        /// Adds an outgoing transfer offer that originates from the current position of a citizen
        /// with specified ID.
        /// </summary>
        /// <param name="citizenId">
        /// The ID of the citizen whose position is the transfer offer origin.
        /// </param>
        /// <param name="reason">The transfer reason for the offer.</param>
        public void AddOutgoingOfferFromCurrentPosition(uint citizenId, TransferManager.TransferReason reason)
        {
            if (citizenId == 0)
            {
                return;
            }

            ushort instanceId = CitizenManager.instance.m_citizens.m_buffer[citizenId].m_instance;
            if (instanceId == 0)
            {
                return;
            }

            var position = CitizenManager.instance.m_instances.m_buffer[instanceId].GetLastFramePosition();

            TransferManager.TransferOffer offer = default;
            offer.Priority = SimulationManager.instance.m_randomizer.Int32(8u);
            offer.Citizen = citizenId;
            offer.Position = position;
            offer.Amount = 1;
            offer.Active = true;
            TransferManager.instance.AddOutgoingOffer(reason, offer);
        }

        /// <summary>
        /// Adds an active outgoing transfer offer for a citizen with specified ID that originates from
        /// the position of the specified building.
        /// </summary>
        /// <param name="citizenId">The ID of the citizen the offer is for.</param>
        /// <param name="buildingId">The ID of the building whose position is the transfer offer origin.</param>
        /// <param name="reason">The transfer reason for the offer.</param>
        public void AddOutgoingOfferFromBuilding(uint citizenId, ushort buildingId, TransferManager.TransferReason reason)
        {
            if (citizenId == 0 || buildingId == 0)
            {
                return;
            }

            TransferManager.TransferOffer offer = default;
            offer.Priority = SimulationManager.instance.m_randomizer.Int32(8u);
            offer.Citizen = citizenId;
            offer.Position = BuildingManager.instance.m_buildings.m_buffer[buildingId].m_position;
            offer.Amount = 1;
            offer.Active = true;
            TransferManager.instance.AddOutgoingOffer(reason, offer);
        }
    }
}
