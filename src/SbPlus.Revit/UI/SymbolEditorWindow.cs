using System.Windows;
using SbPlus.Core.Symbols.Editing;
using SbPlus.Revit.Settings;

namespace SbPlus.Revit.UI;

/// <summary>STUB, so that the command compiles. The real window takes its place.</summary>
public sealed class SymbolEditorWindow : Window
{
    public SymbolEditorWindow(SettingsStore settings, bool dark, IFamilySource? families) => Title = "Symbol Editor";
}
