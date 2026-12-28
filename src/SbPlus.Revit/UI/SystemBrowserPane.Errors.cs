using System.Reflection;
using System.Windows.Threading;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.WpfGraphControl;
using SbPlus.Core.Diagnostics;
using SbPlus.Revit.App;

namespace SbPlus.Revit.UI;

/// <summary>Keeps an error in the pane from ending Revit.</summary>
public partial class SystemBrowserPane
{
    /// <summary>MSAGL's viewer handles mouse and size events by itself, so its errors never pass through our code.</summary>
    private static readonly Assembly[] PaneCode =
    [
        typeof(SystemBrowserPane).Assembly,
        typeof(ErrorOrigin).Assembly,
        typeof(GraphViewer).Assembly,
        typeof(Graph).Assembly,
        typeof(Microsoft.Msagl.Core.Geometry.Point).Assembly,
    ];

    private static readonly TimeSpan Repeating = TimeSpan.FromSeconds(1);

    private DateTime _lastError = DateTime.MinValue;

    /// <summary>
    /// The last stop for errors in event handlers, timers and drawing: unhandled, they end Revit and the
    /// user's work with it. Errors of Revit and of other add-ins are left alone.
    /// </summary>
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Handled || !ErrorOrigin.IsIn(e.Exception, PaneCode)) return;
        e.Handled = true;
        DebugLog.Write("Pane", $"UNHANDLED ERROR: {e.Exception}");

        // A drawing that fails each time WPF draws it would do so forever.
        var now = DateTime.UtcNow;
        var isRepeating = now - _lastError < Repeating;
        _lastError = now;
        if (isRepeating) Dispatcher.BeginInvoke(RemoveViewer);

        if (_viewModel is not null)
            _viewModel.StatusMessage = isRepeating
                ? $"The drawing was closed after an error. Refresh draws it again. Details: {DebugLog.FilePath}"
                : $"Something went wrong in the panel: {e.Exception.Message}";
    }
}
