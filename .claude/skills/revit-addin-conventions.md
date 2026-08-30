---
description: "Revit add-in anatomy, lifecycle, ExternalEvent patterns, and transaction rules"
---

# Revit Add-in Conventions

## .addin Manifest

```xml
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Assembly>path\to\SbPlus.Revit.dll</Assembly>
    <FullClassName>SbPlus.Revit.App.SystemBrowserPlusApp</FullClassName>
    <ClientId>GUID-HERE</ClientId>
    <Name>SystemBrowser+</Name>
    <VendorId>com.systembrowserplus</VendorId>
    <VendorDescription>SystemBrowser+ Add-in</VendorDescription>
  </AddIn>
</RevitAddIns>
```

Required fields: `Assembly`, `FullClassName`, `ClientId` (unique GUID), `Name`, `VendorId`.

## Load Paths

Place `.addin` manifest and assembly in:
```
%AppData%\Autodesk\Revit\Addins\{year}\
```
e.g. `%AppData%\Autodesk\Revit\Addins\2025\`

## IExternalApplication Lifecycle

```csharp
public class SystemBrowserPlusApp : IExternalApplication
{
    public Result OnStartup(UIControlledApplication application)
    {
        // 1. Register dockable panes (MUST happen here - fails after startup)
        // 2. Create ribbon panel and buttons
        // 3. Create ExternalEvent instances
        // 4. Subscribe to document events
        return Result.Succeeded;
    }

    public Result OnShutdown(UIControlledApplication application)
    {
        // Unsubscribe events, dispose resources
        return Result.Succeeded;
    }
}
```

## DockablePane Registration

MUST register in `OnStartup` — registration fails after startup completes.

```csharp
var paneId = new DockablePaneId(new Guid("..."));
application.RegisterDockablePane(paneId, "SystemBrowser+", new SystemBrowserPanePage());
```

## Ribbon Setup

```csharp
var panel = application.CreateRibbonPanel("SystemBrowser+");
var buttonData = new PushButtonData(
    "TogglePane", "SystemBrowser+",
    typeof(SystemBrowserPlusApp).Assembly.Location,
    "SbPlus.Revit.App.TogglePaneCommand");
// buttonData.LargeImage = ...
panel.AddItem(buttonData);
```

## Transaction Rules

- Always wrap model modifications in `Transaction`
- Use `SubTransaction` for nested rollback within a transaction
- Use `TransactionGroup` for user-facing undo granularity
- Always `Commit()` or `RollBack()` — use dispose pattern

```csharp
using (var tx = new Transaction(doc, "Modify Element"))
{
    tx.Start();
    // ... modifications ...
    tx.Commit(); // or tx.RollBack()
}
```

## ExternalEvent + IExternalEventHandler

This is the ONLY safe way to call Revit API from a modeless WPF pane.

```csharp
public class SelectElementsHandler : IExternalEventHandler
{
    public ICollection<ElementId> ElementIds { get; set; }

    public void Execute(UIApplication app)
    {
        // Safe to use Revit API here — runs on Revit's main thread
        var uidoc = app.ActiveUIDocument;
        uidoc.Selection.SetElementIds(ElementIds);
    }

    public string GetName() => "SelectElementsHandler";
}

// Registration (in OnStartup):
var handler = new SelectElementsHandler();
var externalEvent = ExternalEvent.Create(handler);

// From WPF UI thread (button click, etc.):
handler.ElementIds = selectedIds;
externalEvent.Raise(); // queues execution on Revit's main thread
```

## Idling Event

Use sparingly. Check a work flag and return quickly — a slow Idling handler freezes the UI.

```csharp
application.Idling += OnIdling;

private void OnIdling(object sender, IdlingEventArgs e)
{
    if (!_hasWork) return;
    _hasWork = false;
    // Do quick work here
}
```

## Critical Rule

**Never call Revit API directly from WPF event handlers.** Always go through `ExternalEvent`. The Revit API is single-threaded and only safe to call from the Revit main thread context. WPF runs on a separate dispatcher thread.
