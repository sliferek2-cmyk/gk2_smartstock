using System;
using System.Collections.Generic;

namespace GK2.SmartStock
{
    /// <summary>Hysteresis per destination and resource; independent of Unity or Harmony.</summary>
    internal sealed class RefillPolicy
    {
        readonly HashSet<string> active = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Forget all transient cycles when the world is replaced.</summary>
        internal void Clear() { active.Clear(); }

        /// <summary>
        /// Return the allowed destination-unit deficit. Start strictly below the
        /// low watermark, continue to the high watermark; stop if a whole unit
        /// cannot fit. Unknown/invalid destinations never dispatch.
        /// </summary>
        internal int Room(string key, int current, int free, int start, int target, int minimum)
        {
            if (String.IsNullOrEmpty(key)) return 0;
            if (current < 0 || free < 0 || minimum <= 0) { active.Remove(key); return 0; }
            start = Math.Max(1, Math.Min(100, start));
            target = Math.Max(start, Math.Min(100, target));
            long capacity = (long)current + free;
            long desired = (capacity * target + 99L) / 100L;
            long room = Math.Min((long)free, desired - current);
            if (capacity <= 0 || room < minimum) { active.Remove(key); return 0; }
            if (!active.Contains(key) && (long)current * 100L >= capacity * start) return 0;
            // Keep the bound even in a long-lived save with destroyed buildings.
            if (active.Count >= 4096 && !active.Contains(key)) active.Clear();
            active.Add(key);
            return (int)room;
        }
    }
}
