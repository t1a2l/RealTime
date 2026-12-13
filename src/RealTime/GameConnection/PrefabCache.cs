namespace RealTime.GameConnection
{
    using System.Threading;

    /// <summary>
    /// Per-prefab cache of a small value (byte) for checks that depend only on the building prefab
    /// (class, AI type, prefab name). Thread-safe: readers never lock; writers grow the arrays under a lock.
    /// The prefab reference is stored next to the value, so a reused prefab index (another city / reloaded assets)
    /// never returns a stale value. Performance only – results are identical to computing the check every time.
    /// </summary>
    internal sealed class PrefabCache
    {
        private sealed class Slots
        {
            public BuildingInfo[] Owners = [];
            public byte[] Values = [];
        }

        private readonly object writeLock = new();
        private volatile Slots slots = new();

        public bool TryGet(BuildingInfo info, out byte value)
        {
            int index = info.m_prefabDataIndex;
            var s = slots;
            if (index >= 0 && index < s.Owners.Length && ReferenceEquals(s.Owners[index], info))
            {
                Thread.MemoryBarrier();
                value = s.Values[index];
                return true;
            }

            value = 0;
            return false;
        }

        public void Set(BuildingInfo info, byte value)
        {
            int index = info.m_prefabDataIndex;
            if (index < 0)
            {
                return;
            }

            lock (writeLock)
            {
                var s = slots;
                if (index >= s.Owners.Length)
                {
                    int size = System.Math.Max(index + 1, s.Owners.Length * 2);
                    var grown = new Slots { Owners = new BuildingInfo[size], Values = new byte[size] };
                    System.Array.Copy(s.Owners, grown.Owners, s.Owners.Length);
                    System.Array.Copy(s.Values, grown.Values, s.Values.Length);
                    s = grown;
                }

                s.Owners[index] = null;
                Thread.MemoryBarrier();
                s.Values[index] = value;
                Thread.MemoryBarrier();
                s.Owners[index] = info;
                slots = s;
            }
        }
    }
}
