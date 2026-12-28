using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using SbPlus.Core.Editing;
using SbPlus.Core.Model;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Sync;

/// <summary>A family type the palette can offer.</summary>
/// <param name="Discipline">Null when only placing it tells what it connects to.</param>
public sealed record InsertableType(long TypeId, string Family, string Type, string Category, Discipline? Discipline)
{
    public string Display => $"{Family} : {Type}";
}

/// <param name="Document">The model the schematic was read from. Element ids repeat across models, so
/// an edit must never go into another one.</param>
public sealed record InsertRequest(Document Document, IReadOnlyList<RunStop> Run, DropPoint At, long TypeId, Discipline Discipline);

/// <param name="Message">Always set; says what happened in terms the user can act on.</param>
/// <param name="IsStale">The model no longer matches the schematic, so it should be re-read.</param>
public sealed record InsertResult(bool Inserted, string Message, bool IsStale = false);

/// <summary>
/// Inserts an inline component into the pipe or duct run behind a schematic edge: split it, place and
/// align the family, match its size, trim and connect both sides. Everything happens in one
/// transaction group, so it is a single undo step, and any failure rolls all of it back. Nothing else
/// may change: without room at the spot, or when Revit adjusts a neighbour, nothing is inserted.
/// </summary>
/// <remarks>Everything is told apart by connector domain and shape, never by family or system.</remarks>
public static partial class InlineInserter
{
    /// <summary>Pipe or duct left on each side of the component, in feet (1 inch).</summary>
    private const double EndClearance = 1.0 / 12.0;

    private const double Tolerance = 1e-3;

    public static List<InsertableType> ListTypes(Document doc)
    {
        // Equipment is offered only when its family is made to break into a line; most is not inline.
        return Symbols(doc, BuiltInCategory.OST_PipeAccessory, Discipline.Piping, _ => true)
            .Concat(Symbols(doc, BuiltInCategory.OST_DuctAccessory, Discipline.Duct, _ => true))
            .Concat(Symbols(doc, BuiltInCategory.OST_MechanicalEquipment, null, p => p == PartType.BreaksInto))
            .OrderBy(t => t.Display, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static InsertResult Insert(UIDocument uidoc, InsertRequest request)
    {
        var doc = uidoc.Document;
        if (OtherModel(doc, request.Document) is { } refusal) return refusal;
        if (doc.IsReadOnly) return new(false, "This model is read-only.");
        if (doc.GetElement(new ElementId(request.TypeId)) is not FamilySymbol symbol)
            return new(false, "That component type is no longer in the model. Reopen the Edit list.");

        if (request.Discipline is not (Discipline.Piping or Discipline.Duct))
            return new(false, "Components can only be inserted into pipe and duct.");

        var pieces = RunMeasurer.Measure(doc, request.Run, DomainOf(request.Discipline));
        if (pieces is null)
            return new(false, "The model changed since this was drawn. The schematic was refreshed, so drop again.", IsStale: true);

        return AsOneStep(uidoc, $"Insert {symbol.FamilyName}", () => InsertInGroup(doc, request, symbol, pieces));
    }

    private static InsertResult? OtherModel(Document active, Document drawn)
    {
        if (drawn.IsValidObject && active.Equals(drawn)) return null;
        var source = drawn.IsValidObject ? $"“{drawn.Title}”" : "a model that was closed";
        return new(false, $"Nothing changed: this schematic is of {source}, and the active model is “{active.Title}”. Go back to a view of the first, or check the systems again to draw them from the active model.");
    }

    /// <summary>Runs an edit as a single undo step, or leaves the model as it was. The edit returns the
    /// element to select, if any, and what to tell the user.</summary>
    private static InsertResult AsOneStep(UIDocument uidoc, string name, Func<(ElementId? Select, string Message)> edit)
    {
        ElementId? select;
        string message;
        using var group = new TransactionGroup(uidoc.Document, name);
        group.Start();
        try
        {
            (select, message) = edit();
            group.Assimilate();
        }
        catch (InsertRefusedException ex)
        {
            RollBack(group);
            return new(false, $"Nothing changed: {ex.Message}");
        }
        catch (Exception ex)
        {
            RollBack(group);
            DebugLog.Write("Insert", $"{name} FAILED, rolled back: {ex}");
            return new(false, $"Nothing changed: {ex.Message}");
        }

        // The edit is in the model from here on, so nothing below may report a failure.
        try
        {
            if (select is not null) uidoc.Selection.SetElementIds([select]);
        }
        catch (Exception ex)
        {
            DebugLog.Write("Insert", $"{name} done, but could not select {select}: {ex.Message}");
        }

        return new(true, message);
    }

    private static Domain DomainOf(Discipline discipline) =>
        discipline == Discipline.Duct ? Domain.DomainHvac : Domain.DomainPiping;

    private static (ElementId? Select, string Message) InsertInGroup(
        Document doc, InsertRequest request, FamilySymbol symbol, List<MeasuredPiece> pieces)
    {
        ElementId instanceId;
        ElementId[] halves;
        Placement placement;
        string typeName;
        ElementId? systemId;
        NetworkSnapshot before;

        using (var tx = Begin(doc, "Insert inline component"))
        {
            var corePieces = pieces.Select(p => p.Piece).ToList();
            var distance = RunPlacement.DistanceAt(corePieces, request.At, request.Run.Count - 1);

            // Length and size are only known once the family is placed, so place it, measure, then see
            // whether it fits. A first guess that ignores length picks the line to size against.
            var guess = RunPlacement.Locate(corePieces, distance, 0, EndClearance);
            if (guess.Outcome != PlacementOutcome.Placed)
                throw Refuse(doc, symbol, guess, pieces, distance);

            var nearest = (MEPCurve)doc.GetElement(pieces[guess.PieceIndex].ElementId);
            var instance = Place(doc, symbol, nearest, pieces[guess.PieceIndex].Start);
            var length = FitToLine(doc, instance, nearest);

            placement = RunPlacement.Locate(corePieces, distance, length, EndClearance);
            if (placement.Outcome != PlacementOutcome.Placed)
                throw Refuse(doc, symbol, placement, pieces, distance);

            var piece = pieces[placement.PieceIndex];
            var line = (MEPCurve)doc.GetElement(piece.ElementId);
            CheckEditable(doc, line);
            if (placement.PieceIndex != guess.PieceIndex)
                FitToLine(doc, instance, line);

            before = new NetworkSnapshot([line], DomainOf(line));
            systemId = line.MEPSystem?.Id;
            var along = (piece.End - piece.Start).Normalize();
            var center = piece.Start + along * placement.OffsetInPiece;
            Align(doc, instance, line, center, FlowAlong(line, along) ?? along);

            halves = Split(doc, line, instance, center);
            instanceId = instance.Id;
            typeName = $"{instance.Symbol.FamilyName} : {instance.Symbol.Name}";
            Commit(tx);
        }

        EnsureSystem(doc, DomainOf(request.Discipline), [.. halves.Select(h => new LineInSystem(h, systemId))], instanceId);
        CheckNetwork(doc, before, halves);

        var message = $"Inserted {typeName}.";
        if (Math.Abs(placement.Shift) > EndClearance)
            message += ShiftNote(doc, placement);
        return (instanceId, message);
    }

    private static string ShiftNote(Document doc, Placement placement) =>
        $" It sits {Length(doc, Math.Abs(placement.Shift))} from where you dropped it, to clear the end.";

    /// <summary>Checked after the last commit, because Revit can still adjust connected elements then.</summary>
    private static void CheckNetwork(Document doc, NetworkSnapshot before, IReadOnlyList<ElementId> lines)
    {
        if (before.FirstChange(doc, lines) is { } changed)
            throw new InsertRefusedException($"Revit would have changed something connected to it ({Describe(doc, changed)}).");
        if (!before.SystemsKept(doc) || !lines.All(id => SharesSystem(doc.GetElement(id), before.Domain)))
            throw new InsertRefusedException("Revit would have split a system or merged two.");
    }

    /// <summary>Whether an element is in the same system as whatever it is joined to.</summary>
    private static bool SharesSystem(Element element, Domain domain) =>
        RunMeasurer.Connectors(element, domain).All(c =>
            c.MEPSystem?.Id is not { } system
            || RunMeasurer.Neighbours(c).All(n => n.MEPSystem?.Id is not { } other || other == system));

    // ---- placing -------------------------------------------------------------------------------

    private static FamilyInstance Place(Document doc, FamilySymbol symbol, MEPCurve line, XYZ point)
    {
        if (!symbol.IsActive)
        {
            symbol.Activate();
            doc.Regenerate();
        }

        var instance = line.ReferenceLevel is { } level
            ? doc.Create.NewFamilyInstance(point, symbol, level, StructuralType.NonStructural)
            : doc.Create.NewFamilyInstance(point, symbol, StructuralType.NonStructural);
        doc.Regenerate();
        return instance;
    }

    /// <summary>
    /// Gives the component the line's size, by its own size parameters or else by the type of the same
    /// family that has it, and returns the length between its connectors.
    /// </summary>
    private static double FitToLine(Document doc, FamilyInstance instance, MEPCurve line)
    {
        var target = RunMeasurer.Ends(line, DomainOf(line)).First();

        if (!Fits())
        {
            foreach (var connector in Opposed(instance, line))
            {
                try
                {
                    if (target.Shape == ConnectorProfileType.Round)
                        connector.Radius = target.Radius;
                    else
                        (connector.Width, connector.Height) = (target.Width, target.Height);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { /* size is set by the type */ }
            }

            doc.Regenerate();
        }

        if (!Fits())
        {
            var original = instance.Symbol.Id;
            foreach (var typeId in instance.Symbol.GetSimilarTypes()
                         .Where(id => doc.GetElement(id) is FamilySymbol s && s.Family.Id == instance.Symbol.Family.Id && id != original)
                         .ToList())
            {
                instance.ChangeTypeId(typeId);
                doc.Regenerate();
                if (Fits()) break;
            }
        }

        if (!Fits())
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} has no type that matches this {SizeText(doc, target)} {Noun(line)}.");

        var ends = Opposed(instance, line);
        return ends[0].Origin.DistanceTo(ends[1].Origin);

        bool Fits() => Opposed(instance, line).All(c => SameSize(c, target));
    }

    private static bool SameSize(Connector a, Connector b) =>
        a.Shape == b.Shape && (a.Shape == ConnectorProfileType.Round
            ? Math.Abs(a.Radius - b.Radius) < Tolerance
            : Math.Abs(a.Width - b.Width) < Tolerance && Math.Abs(a.Height - b.Height) < Tolerance);

    private static string SizeText(Document doc, Connector connector) =>
        connector.Shape == ConnectorProfileType.Round
            ? Length(doc, 2 * connector.Radius)
            : $"{Length(doc, connector.Width)} x {Length(doc, connector.Height)}";

    private static Domain DomainOf(MEPCurve line) => line is Duct ? Domain.DomainHvac : Domain.DomainPiping;

    private static string Noun(MEPCurve line) => line is Duct ? "duct" : "pipe";

    /// <summary>The two connectors a line can run through, or a refusal when the family is not inline.</summary>
    private static List<Connector> Opposed(FamilyInstance instance, MEPCurve line)
    {
        var ends = Opposed(instance, DomainOf(line));
        var shape = RunMeasurer.Ends(line, DomainOf(line)).First().Shape;
        return ends.All(c => c.Shape == shape)
            ? ends
            : throw new InsertRefusedException(
                $"{instance.Symbol.FamilyName} doesn't have the same shape of connection as this {shape.ToString().ToLowerInvariant()} {Noun(line)}.");
    }

    private static List<Connector> Opposed(FamilyInstance instance, Domain domain)
    {
        var ends = RunMeasurer.Connectors(instance, domain).ToList();
        if (ends.Count == 2)
        {
            var axis = ends[1].Origin - ends[0].Origin;
            if (axis.GetLength() > Tolerance
                && ends[0].CoordinateSystem.BasisZ.DotProduct(axis.Normalize()) < -0.999
                && ends[1].CoordinateSystem.BasisZ.DotProduct(axis.Normalize()) > 0.999)
                return ends;
        }

        throw new InsertRefusedException(
            $"{instance.Symbol.FamilyName} can't go inline: it needs exactly two {(domain == Domain.DomainHvac ? "duct" : "pipe")} connections, directly opposite each other.");
    }

    /// <summary>Turns the component so that its inlet to outlet points along <paramref name="target"/>, and
    /// centres it between its connectors.</summary>
    private static void Align(Document doc, FamilyInstance instance, MEPCurve line, XYZ center, XYZ target)
    {
        var axis = Axis(instance, line);
        var origin = ((LocationPoint)instance.Location).Point;

        // Turn on plan first and tilt second, so a component on a level or sloped line stays upright.
        var flatTarget = new XYZ(target.X, target.Y, 0);
        var flatAxis = new XYZ(axis.X, axis.Y, 0);
        if (flatTarget.GetLength() > Tolerance && flatAxis.GetLength() > Tolerance)
        {
            Turn(doc, instance, origin, XYZ.BasisZ, flatAxis.Normalize().AngleOnPlaneTo(flatTarget.Normalize(), XYZ.BasisZ));
            axis = Axis(instance, line);
        }

        var tiltAxis = axis.CrossProduct(target);
        // Facing the other way on a vertical line, any axis square to it turns the component over.
        if (tiltAxis.GetLength() <= Tolerance && axis.DotProduct(target) < 0)
            Turn(doc, instance, origin, Opposed(instance, line)[0].CoordinateSystem.BasisX, Math.PI);
        else if (tiltAxis.GetLength() > Tolerance)
            Turn(doc, instance, origin, tiltAxis.Normalize(), axis.AngleTo(target));

        if (Axis(instance, line).DotProduct(target) < 1 - 1e-6)
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} can't be turned to follow this {Noun(line)}.");

        MatchRoll(doc, instance, line, origin, target);

        var ends = Opposed(instance, line);
        ElementTransformUtils.MoveElement(doc, instance.Id, center - (ends[0].Origin + ends[1].Origin) / 2);
        doc.Regenerate();

        ends = Opposed(instance, line);
        if (((ends[0].Origin + ends[1].Origin) / 2).DistanceTo(center) > Tolerance)
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} can't be placed at the height of this {Noun(line)}.");
    }

    /// <summary>Rolls a component with flat sides about its axis until its sides line up with the line's.</summary>
    private static void MatchRoll(Document doc, FamilyInstance instance, MEPCurve line, XYZ origin, XYZ axis)
    {
        var target = RunMeasurer.Ends(line, DomainOf(line)).First();
        if (target.Shape == ConnectorProfileType.Round) return;

        // Half a turn looks the same to the line, so take the smaller one and keep the component upright.
        var angle = Opposed(instance, line)[0].CoordinateSystem.BasisX.AngleOnPlaneTo(target.CoordinateSystem.BasisX, axis) % Math.PI;
        Turn(doc, instance, origin, axis, angle > Math.PI / 2 ? angle - Math.PI : angle);

        if (Math.Abs(Opposed(instance, line)[0].CoordinateSystem.BasisX.DotProduct(target.CoordinateSystem.BasisX)) < 1 - 1e-6)
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} can't be turned to line up with this {Noun(line)}.");
    }

    private static void Turn(Document doc, FamilyInstance instance, XYZ origin, XYZ about, double angle)
    {
        if (Math.Abs(angle) < 1e-9 || Math.Abs(angle - 2 * Math.PI) < 1e-9) return;
        ElementTransformUtils.RotateElement(doc, instance.Id, Line.CreateUnbound(origin, about), angle);
        doc.Regenerate();
    }

    /// <summary>From inlet to outlet when the family says which is which, otherwise between connectors.</summary>
    private static XYZ Axis(FamilyInstance instance, MEPCurve line)
    {
        var ends = Opposed(instance, line);
        if (Direction(ends[0]) == FlowDirectionType.Out || Direction(ends[1]) == FlowDirectionType.In)
            ends.Reverse();
        return (ends[1].Origin - ends[0].Origin).Normalize();
    }

    /// <summary>The direction of flow in the line, or null when Revit does not know.</summary>
    private static XYZ? FlowAlong(MEPCurve line, XYZ along)
    {
        var ends = RunMeasurer.Ends(line, DomainOf(line)).ToList();
        var inlet = ends.FirstOrDefault(c => Direction(c) == FlowDirectionType.In);
        var outlet = ends.FirstOrDefault(c => Direction(c) == FlowDirectionType.Out);
        if (inlet is null || outlet is null) return null;
        return (outlet.Origin - inlet.Origin).DotProduct(along) >= 0 ? along : along.Negate();
    }

    private static FlowDirectionType Direction(Connector connector)
    {
        try { return connector.Direction; }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return FlowDirectionType.Bidirectional; }
    }

    // ---- connecting ----------------------------------------------------------------------------

    /// <summary>Cuts a line where the component stands and joins both halves to it.</summary>
    private static ElementId[] Split(Document doc, MEPCurve line, FamilyInstance instance, XYZ center)
    {
        var newId = line is Duct
            ? MechanicalUtils.BreakCurve(doc, line.Id, center)
            : PlumbingUtils.BreakCurve(doc, line.Id, center);
        if (newId == ElementId.InvalidElementId)
            throw new InsertRefusedException($"Revit could not split the {Noun(line)} there.");
        doc.Regenerate();

        ElementId[] halves = [line.Id, newId];
        foreach (var id in halves)
        {
            var half = (MEPCurve)doc.GetElement(id);
            var axis = ((LocationCurve)half.Location).Curve;
            XYZ start = axis.GetEndPoint(0), end = axis.GetEndPoint(1);
            TrimAndConnect(doc, half, instance, start.DistanceTo(center) < end.DistanceTo(center) ? end : start);
        }

        doc.Regenerate();
        if (Opposed(instance, line).Any(c => !c.IsConnected))
            throw new InsertRefusedException("the component did not connect on both sides.");
        return halves;
    }

    /// <summary>
    /// Shortens or lengthens one half, whose <paramref name="outer"/> end stays, to the component's connector and joins them. ConnectTo alone reports success
    /// but leaves the line running into the middle of the component.
    /// </summary>
    private static void TrimAndConnect(Document doc, MEPCurve half, FamilyInstance instance, XYZ outer)
    {
        var curve = (Line)((LocationCurve)half.Location).Curve;
        var cutAtStart = curve.GetEndPoint(1).DistanceTo(outer) < curve.GetEndPoint(0).DistanceTo(outer);
        var side = Opposed(instance, half).OrderBy(c => c.Origin.DistanceTo(outer)).First();

        ((LocationCurve)half.Location).Curve = cutAtStart
            ? Line.CreateBound(side.Origin, outer)
            : Line.CreateBound(outer, side.Origin);
        doc.Regenerate();

        side = Opposed(instance, half).OrderBy(c => c.Origin.DistanceTo(outer)).First();
        var open = RunMeasurer.Ends(half, DomainOf(half)).OrderBy(c => c.Origin.DistanceTo(side.Origin)).First();
        if (open.Origin.DistanceTo(side.Origin) > Tolerance)
            throw new InsertRefusedException($"the {Noun(half)} could not be trimmed to the component.");
        if (!open.IsConnectedTo(side))
            open.ConnectTo(side);
    }

    /// <param name="Before">The system it has to be in, or null when it was in none.</param>
    private sealed record LineInSystem(ElementId Id, ElementId? Before);

    /// <summary>
    /// A split leaves the new half outside its system, and the component with it, even though both are
    /// connected. IsWellConnected does not notice, so membership is checked on the elements. Each
    /// repair is its own transaction because Revit settles systems on commit.
    /// </summary>
    private static void EnsureSystem(Document doc, Domain domain, IReadOnlyList<LineInSystem> all, ElementId? instanceId = null)
    {
        var lines = all.Where(l => l.Before is not null).ToList();
        if (lines.Count == 0 || InSystem()) return;

        using (var tx = Begin(doc, "Rejoin system"))
        {
            foreach (var connector in lines.SelectMany(l => RunMeasurer.Connectors(doc.GetElement(l.Id), domain)).ToList())
            {
                foreach (var neighbour in RunMeasurer.Neighbours(connector))
                {
                    connector.DisconnectFrom(neighbour);
                    connector.ConnectTo(neighbour);
                }
            }

            Commit(tx);
        }

        DebugLog.Write("Insert", $"System after reconnecting: ok={InSystem()}");
        if (InSystem()) return;

        using (var tx = Begin(doc, "Reassign system type"))
        {
            foreach (var (id, before) in lines)
            {
                if (doc.GetElement(before)?.GetTypeId() is not { } systemType) continue;
                switch (doc.GetElement(id))
                {
                    case Pipe { MEPSystem: null } pipe: pipe.SetSystemType(systemType); break;
                    case Duct { MEPSystem: null } duct: duct.SetSystemType(systemType); break;
                }
            }

            Commit(tx);
        }

        DebugLog.Write("Insert", $"System after reassigning the type: ok={InSystem()}");
        if (!InSystem())
            throw new InsertRefusedException("Revit left part of the line out of its system.");

        // Revit may keep the old system or replace it with a new one; what matters is that lines that
        // shared one still do, together with what they are joined to.
        bool InSystem()
        {
            var systems = lines.GroupBy(l => l.Before)
                .Select(g => g.SelectMany(l => SystemsOf(l.Id)).Distinct().ToList()).ToList();
            return systems.All(ids => ids is [not null])
                && systems.Select(ids => ids[0]).Distinct().Count() == systems.Count
                && (instanceId is null || SystemsOf(instanceId).All(id => id is not null))
                && lines.All(l => SharesSystem(doc.GetElement(l.Id), domain));
        }

        IEnumerable<ElementId?> SystemsOf(ElementId id) =>
            RunMeasurer.Connectors(doc.GetElement(id), domain).Select(c => c.MEPSystem?.Id);
    }

    // ---- shared --------------------------------------------------------------------------------

    private static void CheckEditable(Document doc, Element element)
    {
        var name = element is MEPCurve line ? Noun(line) : "component";
        if (element.GroupId != ElementId.InvalidElementId)
            throw new InsertRefusedException($"that {name} is in a model group. Edit the group or ungroup it first.");
        if (element.Pinned)
            throw new InsertRefusedException($"that {name} is pinned. Unpin it first.");
        if (doc.IsWorkshared
            && WorksharingUtils.GetCheckoutStatus(doc, element.Id, out var owner) == CheckoutStatus.OwnedByOtherUser)
            throw new InsertRefusedException($"that {name} is checked out by {owner}.");
    }

    private static InsertRefusedException Refuse(
        Document doc, FamilySymbol symbol, Placement placement, List<MeasuredPiece> pieces, double distance)
    {
        if (placement.Outcome != PlacementOutcome.NotStraight)
            return new($"{symbol.FamilyName} doesn't fit there. It needs at least {Length(doc, placement.RequiredLength)} of straight length, and that stretch has {Length(doc, placement.AvailableLength)}.");

        // The drawing leaves out elbows and other plain fittings, so say what is in the way.
        var at = RunPlacement.PieceAt(pieces.Select(p => p.Piece).ToList(), distance);
        return new(at < 0
            ? "there is no straight pipe or duct at that spot."
            : $"in the model that spot is on {doc.GetElement(pieces[at].ElementId).Name} ({Describe(doc, pieces[at].ElementId)}), which the drawing may not show. Drop it a little further along the line.");
    }

    private static string Describe(Document doc, ElementId id) =>
        doc.GetElement(id) is { } element ? $"{element.Category?.Name ?? element.Name}, id {id.Value}" : $"id {id.Value}";

    private static string Length(Document doc, double feet) =>
        UnitFormatUtils.Format(
            doc.GetUnits(), SpecTypeId.Length, feet, false,
            new FormatValueOptions { AppendUnitSymbol = true });

    private static IEnumerable<InsertableType> Symbols(Document doc, BuiltInCategory category, Discipline? discipline, Func<PartType, bool> accepts) =>
        new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(category).Cast<FamilySymbol>()
            .Where(s => s.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased
                && accepts((PartType)(s.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger() ?? -1)))
            .Select(s => new InsertableType(s.Id.Value, s.FamilyName, s.Name, s.Category?.Name ?? "", discipline));

    private static Transaction Begin(Document doc, string name)
    {
        var tx = new Transaction(doc, name);
        tx.Start();
        tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetClearAfterRollback(true));
        return tx;
    }

    private static void Commit(Transaction tx)
    {
        if (tx.Commit() != TransactionStatus.Committed)
            throw new InsertRefusedException("Revit rejected the change.");
    }

    private static void RollBack(TransactionGroup group)
    {
        if (group.HasStarted() && !group.HasEnded())
            group.RollBack();
    }

    private sealed class InsertRefusedException(string message) : Exception(message);
}
