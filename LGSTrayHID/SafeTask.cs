namespace LGSTrayHID
{
    /// <summary>
    /// Runs background work behind an exception boundary. An exception escaping a fire-and-forget
    /// task or an async lambda on a raw thread terminates the helper; here it is logged instead.
    /// </summary>
    public static class SafeTask
    {
        public static Task Run(Func<Task> work, string context)
        {
            return Task.Run(async () =>
            {
                try
                {
                    await work();
                }
                catch (OperationCanceledException)
                {
                    // Cancellation is how sessions end; not an error.
                }
                catch (Exception ex)
                {
                    HelperLog.Error(context, ex);
                }
            });
        }
    }
}
