namespace LGSTrayCore
{
    public static class DeviceList
    {
        /// <summary>
        /// Updates the entry <paramref name="match"/> finds, or adds a new one and updates it.
        /// Callers run lookup and add as one step on one thread, so two announcements of the same
        /// device can't both miss and add two entries.
        /// </summary>
        public static T Upsert<T>(IList<T> list, Func<T, bool> match, Func<T> create, Action<T> update)
        {
            T? item = list.FirstOrDefault(match);
            if (item == null)
            {
                item = create();
                list.Add(item);
            }
            update(item);
            return item;
        }
    }
}
