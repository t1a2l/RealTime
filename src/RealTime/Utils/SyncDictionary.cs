// SyncDictionary.cs

namespace RealTime.Utils
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;

    /// <summary>
    /// A drop-in replacement for <see cref="Dictionary{TKey, TValue}"/> whose single operations are thread-safe.
    /// Real Time's static managers are read and written from citizen and building simulation steps; with mods that
    /// run those steps on several cores (e.g. Multi-Core Simulation Boost), a plain Dictionary can be corrupted by
    /// concurrent writes. Each call takes a short private lock; on one thread the cost is negligible.
    /// Enumeration (save/load, UI) is expected on the simulation or main thread, outside parallel phases.
    /// </summary>
    public sealed class SyncDictionary<TKey, TValue> : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly Dictionary<TKey, TValue> dictionary;

        /// Performance: readers run in parallel (a Dictionary is safe for many readers while nobody writes);
        /// only writers are exclusive. Before, every read took one shared lock, so simulation threads queued on it.
        private readonly ReaderWriterLockSlim rw = new(LockRecursionPolicy.NoRecursion);

        public SyncDictionary()
        {
            dictionary = [];
        }

        public SyncDictionary(IDictionary<TKey, TValue> source)
        {
            dictionary = new Dictionary<TKey, TValue>(source);
        }

        public int Count
        {
            get { rw.EnterReadLock(); try { return dictionary.Count; } finally { rw.ExitReadLock(); } }
        }

        public TValue this[TKey key]
        {
            get { rw.EnterReadLock(); try { return dictionary[key]; } finally { rw.ExitReadLock(); } }
            set { rw.EnterWriteLock(); try { dictionary[key] = value; } finally { rw.ExitWriteLock(); } }
        }

        /// <summary>Gets a snapshot of the keys.</summary>
        public List<TKey> Keys
        {
            get { rw.EnterReadLock(); try { return [.. dictionary.Keys]; } finally { rw.ExitReadLock(); } }
        }

        /// <summary>Gets a snapshot of the values.</summary>
        public List<TValue> Values
        {
            get { rw.EnterReadLock(); try { return [.. dictionary.Values]; } finally { rw.ExitReadLock(); } }
        }

        public void Add(TKey key, TValue value)
        {
            rw.EnterWriteLock();
            try
            { dictionary.Add(key, value); }
            finally { rw.ExitWriteLock(); }
        }

        /// <summary>Adds the value only when the key is missing. Returns true when it was added.</summary>
        public bool TryAdd(TKey key, TValue value)
        {
            rw.EnterWriteLock();
            try
            {
                if (dictionary.ContainsKey(key))
                {
                    return false;
                }

                dictionary.Add(key, value);
                return true;
            }
            finally { rw.ExitWriteLock(); }
        }

        /// <summary>Returns the existing value, or adds <paramref name="value"/> and returns it – one atomic step.</summary>
        public TValue GetOrAdd(TKey key, TValue value)
        {
            rw.EnterWriteLock();
            try
            {
                if (dictionary.TryGetValue(key, out var existing))
                {
                    return existing;
                }

                dictionary.Add(key, value);
                return value;
            }
            finally { rw.ExitWriteLock(); }
        }

        /// <summary>Replaces the value only when the key still exists – one atomic step (no re-adding a removed key).</summary>
        public bool TryUpdate(TKey key, TValue value)
        {
            rw.EnterWriteLock();
            try
            {
                if (!dictionary.ContainsKey(key))
                {
                    return false;
                }

                dictionary[key] = value;
                return true;
            }
            finally { rw.ExitWriteLock(); }
        }

        public bool ContainsKey(TKey key)
        {
            rw.EnterReadLock();
            try
            { return dictionary.ContainsKey(key); }
            finally { rw.ExitReadLock(); }
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            rw.EnterReadLock();
            try
            { return dictionary.TryGetValue(key, out value); }
            finally { rw.ExitReadLock(); }
        }

        public bool Remove(TKey key)
        {
            rw.EnterWriteLock();
            try
            { return dictionary.Remove(key); }
            finally { rw.ExitWriteLock(); }
        }

        public void Clear()
        {
            rw.EnterWriteLock();
            try
            { dictionary.Clear(); }
            finally { rw.ExitWriteLock(); }
        }

        /// <summary>Enumerates a snapshot, so the caller never sees a collection modified during enumeration.</summary>
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
        {
            List<KeyValuePair<TKey, TValue>> snapshot;
            rw.EnterReadLock();
            try
            { snapshot = [.. dictionary]; }
            finally { rw.ExitReadLock(); }
            return snapshot.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
