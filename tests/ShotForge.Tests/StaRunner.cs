namespace ShotForge.Tests;

/// <summary>WPF visuals and drawing must be created on a single-threaded-apartment thread; xUnit runs tests on the thread pool.</summary>
internal static class StaRunner
{
    public static T Run<T>(Func<T> work)
    {
        T result = default!;
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result;
    }

    public static void Run(Action work) => Run<object?>(() => { work(); return null; });
}
