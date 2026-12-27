#if NETFRAMEWORK
using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace SbPlus.Revit.App;

/// <summary>
/// Stands in for the class of this name in Nice3point.Revit.Toolkit, in Revit 2024 only. That assembly is not
/// signed, so when another add-in has loaded a different version, .NET Framework gives us that one, and an
/// older version lacks the class. No assembly resolver is asked.
/// </summary>
/// <remarks>Create it while Revit is calling the add-in, such as in OnStartup.</remarks>
internal sealed class AsyncRequestExternalEvent<T, TResult> : IExternalEventHandler
{
    private readonly ConcurrentQueue<(T Argument, TaskCompletionSource<TResult> Completion)> _requests = new();
    private readonly Func<UIApplication, T, TResult> _handler;
    private readonly ExternalEvent _event;

    public AsyncRequestExternalEvent(Func<UIApplication, T, TResult> handler)
    {
        _handler = handler;
        _event = ExternalEvent.Create(this);
    }

    /// <summary>Runs the handler when Revit is ready. Each call gets its own result.</summary>
    public Task<TResult> RaiseAsync(T argument)
    {
        // The continuation must not run inside Execute.
        var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Enqueue((argument, completion));
        if (IsRefused(_event.Raise()))
            completion.TrySetException(new InvalidOperationException("Revit did not accept the external event."));
        return completion.Task;
    }

    public void Execute(UIApplication app)
    {
        while (_requests.TryDequeue(out var request))
        {
            // Refused in RaiseAsync.
            if (request.Completion.Task.IsCompleted) continue;

            // One request per call, so that Revit can do other work in between.
            var goOn = !_requests.IsEmpty && IsRefused(_event.Raise());
            try
            {
                request.Completion.TrySetResult(_handler(app, request.Argument));
            }
            catch (Exception ex)
            {
                request.Completion.TrySetException(ex);
            }

            if (!goOn) return;
        }
    }

    public string GetName() => "SbPlus request";

    private static bool IsRefused(ExternalEventRequest request) =>
        request is ExternalEventRequest.Denied or ExternalEventRequest.TimedOut;
}

/// <summary>The same without an argument.</summary>
internal sealed class AsyncRequestExternalEvent<TResult>(Func<UIApplication, TResult> handler)
{
    private readonly AsyncRequestExternalEvent<bool, TResult> _event = new((app, _) => handler(app));

    public Task<TResult> RaiseAsync() => _event.RaiseAsync(false);
}
#endif
