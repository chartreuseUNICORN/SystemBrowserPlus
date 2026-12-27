#if NETFRAMEWORK
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace SbPlus.Revit.App;

/// <summary>
/// Gives the assemblies in the folder of this add-in the files in that folder, whatever version they ask for.
/// </summary>
/// <remarks>
/// In Revit 2024 (.NET Framework) all add-ins share one AppDomain, and an add-in has no binding redirects.
/// The packages ask for older versions of System.Memory and others than the ones shipped. Without an answer
/// they do not load. With the answer of another add-in's handler, two of our assemblies can get different
/// copies of System.Memory, and then the first JSON call fails.
/// <para>Nothing here may use a span, also not through an extension method on an array: System.Memory is one
/// of the files to resolve.</para>
/// </remarks>
internal static class DependencyResolver
{
    private static readonly Dictionary<string, Version> Files = new(StringComparer.OrdinalIgnoreCase);
    private static string _folder = "";

    [ThreadStatic] private static bool _resolving;

    /// <summary>
    /// Runs before any other code of this assembly, so also before the commands, whichever is first.
    /// </summary>
#pragma warning disable CA2255 // The rule is for libraries. This is the add-in itself.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Install()
    {
        try
        {
            _folder = Path.GetDirectoryName(typeof(DependencyResolver).Assembly.Location) ?? "";
            if (_folder.Length == 0) return;

            foreach (var file in Directory.GetFiles(_folder, "*.dll"))
            {
                try
                {
                    var name = AssemblyName.GetAssemblyName(file);
                    Files[name.Name] = name.Version;
                }
                catch (Exception)
                {
                    // Not a managed file, or not readable. The others still count.
                }
            }

            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            MoveToFront(Resolve);
        }
        catch (Exception)
        {
            // An exception here would make the whole add-in unusable.
        }
    }

    /// <summary>
    /// The runtime takes the first answer, so another add-in's handler must not come first. There is no
    /// public way to do that. When this fails, the handler stays last.
    /// </summary>
    private static void MoveToFront(ResolveEventHandler handler)
    {
        try
        {
            var field = typeof(AppDomain).GetField("_AssemblyResolve", BindingFlags.Instance | BindingFlags.NonPublic);
            var domain = AppDomain.CurrentDomain;
            lock (domain) // The event's own add and remove take this lock.
            {
                if (field?.GetValue(domain) is ResolveEventHandler all)
                    field.SetValue(domain, Delegate.Combine(handler, Delegate.Remove(all, handler)));
            }
        }
        catch (Exception)
        {
        }
    }

    private static Assembly? Resolve(object? sender, ResolveEventArgs request)
    {
        if (_resolving) return null;

        _resolving = true;
        try
        {
            var asked = new AssemblyName(request.Name);
            if (!Files.TryGetValue(asked.Name, out var version)) return null;

            // Nothing of ours asks for more than we ship, so this is the request of another add-in.
            if (asked.Version > version) return null;

            var requester = request.RequestingAssembly ?? Caller();
            if (requester is null || !IsOurs(requester)) return null;

            // Never load a file twice: its types would differ. LoadFile and not LoadFrom, because LoadFrom
            // can return the copy of another add-in.
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(loaded.GetName().Name, asked.Name, StringComparison.OrdinalIgnoreCase) && IsOurs(loaded))
                    return loaded;
            }

            return Assembly.LoadFile(Path.Combine(_folder, asked.Name + ".dll"));
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            _resolving = false;
        }
    }

    /// <summary>
    /// The runtime does not always name the requester, for instance when WPF loads by name. Then it is the
    /// innermost code on the stack that is not of the framework. When there is none, the request stays without an
    /// answer from us: it can be the request of any add-in, and the runtime keeps the answer for all of them.
    /// </summary>
    private static Assembly? Caller()
    {
        foreach (var frame in new StackTrace(fNeedFileInfo: false).GetFrames() ?? [])
        {
            if (frame.GetMethod()?.DeclaringType is not { } type || type == typeof(DependencyResolver)) continue;
            if (!type.Assembly.IsDynamic && !type.Assembly.GlobalAssemblyCache) return type.Assembly;
        }

        return null;
    }

    private static bool IsOurs(Assembly assembly) =>
        !assembly.IsDynamic
        && string.Equals(Path.GetDirectoryName(assembly.Location), _folder, StringComparison.OrdinalIgnoreCase);
}
#endif
