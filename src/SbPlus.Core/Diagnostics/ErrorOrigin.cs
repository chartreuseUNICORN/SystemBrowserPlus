using System.Diagnostics;
using System.Reflection;

namespace SbPlus.Core.Diagnostics;

/// <summary>Tells whose code an error passed through. Revit and all add-ins share one user interface thread.</summary>
public static class ErrorOrigin
{
    /// <summary>Whether a method of these assemblies was running, also for an error inside another one.</summary>
    public static bool IsIn(Exception error, IReadOnlyCollection<Assembly> assemblies)
    {
        for (var e = error; e is not null; e = e.InnerException)
        {
            // GetFrames can return null on .NET Framework.
            foreach (var frame in new StackTrace(e).GetFrames() ?? [])
            {
                if (frame?.GetMethod()?.Module.Assembly is { } assembly && assemblies.Contains(assembly)) return true;
            }
        }

        return false;
    }
}
