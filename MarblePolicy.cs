using System;

namespace GK2.SmartStock
{
    /// <summary>Pure decisions for factory marble transport; no dependence on Unity.</summary>
    internal static class MarblePolicy
    {
        /// <summary>Only raw large marble cargo is eligible; filters are checked separately.</summary>
        internal static bool IsCargo(string id, string size, int stack)
        {
            return !String.IsNullOrEmpty(id) && id.IndexOf("marble", StringComparison.OrdinalIgnoreCase) >= 0
                && size == "Big" && stack == 1;
        }

        /// <summary>Recognize marble storage IDs, not production workbenches.</summary>
        internal static bool IsStock(string id)
        {
            if (String.IsNullOrEmpty(id) || id.IndexOf("marble", StringComparison.OrdinalIgnoreCase) < 0) return false;
            return id.IndexOf("container", StringComparison.OrdinalIgnoreCase) >= 0
                || id.IndexOf("stock", StringComparison.OrdinalIgnoreCase) >= 0
                || id.IndexOf("storage", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Only the known factory zones may own the destination inventory.</summary>
        internal static bool IsFactory(string zone)
        {
            return zone == "conveyor" || zone == "conveyor_storage";
        }

        /// <summary>Never load more than the unsatisfied destination deficit.</summary>
        internal static int Allowance(int available, int room, long inTransit)
        {
            return (int)Math.Min(Math.Max(0, available), Math.Max(0L, (long)Math.Max(0, room) - Math.Max(0L, inTransit)));
        }
    }
}
