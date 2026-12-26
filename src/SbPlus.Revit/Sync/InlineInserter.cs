using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using SbPlus.Core.Editing;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Sync;

/// <summary>A family type the palette can offer.</summary>
public sealed record InsertableType(long TypeId, string Family, string Type, string Category)
{
    public string Display => $"{Family} : {Type}";
}

public sealed record InsertRequest(IReadOnlyList<RunStop> Run, DropPoint At, long TypeId);

/// <param name="Message">Always set; says what happened in terms the user can act on.</param>
/// <param name="IsStale">The model no longer matches the schematic, so it should be re-read.</param>
public sealed record InsertResult(bool Inserted, string Message, bool IsStale = false);

/// <summary>
/// Inserts an inline component into the pipe run behind a schematic edge: split the pipe, place and
/// align the family, match its size, trim and connect both sides. Everything happens in one
/// transaction group, so it is a single undo step, and any failure rolls all of it back.
/// </summary>
public static class InlineInserter
{
    /// <summary>Pipe left on each side of the component, in feet (1 inch).</summary>
    private const double EndClearance = 1.0 / 12.0;

    private const double Tolerance = 1e-3;

    public static List<InsertableType> ListTypes(Document doc)
    {
        // Equipment is offered only when its family is made to break into a pipe; most is not inline.
        return Symbols(doc, BuiltInCategory.OST_PipeAccessory, _ => true)
            .Concat(Symbols(doc, BuiltInCategory.OST_MechanicalEquipment, p => p == PartType.BreaksInto))
            .OrderBy(t => t.Display, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static InsertResult Insert(UIDocument uidoc, InsertRequest request)
    {
        var doc = uidoc.Document;
        if (doc.IsReadOnly) return new(false, "This model is read-only.");
        if (doc.GetElement(new ElementId(request.TypeId)) is not FamilySymbol symbol)
            return new(false, "That component type is no longer in the model. Reopen the Insert list.");

        var pieces = RunMeasurer.Measure(doc, request.Run);
        if (pieces is null)
            return new(false, "The model changed since this was drawn. The schematic was refreshed, so drop again.", IsStale: true);

        using var group = new TransactionGroup(doc, $"Insert {symbol.FamilyName}");
        group.Start();
        try
        {
            var result = InsertInGroup(doc, request, symbol, pieces);
            group.Assimilate();
            uidoc.Selection.SetElementIds([result.InstanceId]);
            return new(true, result.Message);
        }
        catch (InsertRefusedException ex)
        {
            RollBack(group);
            return new(false, ex.Message);
        }
        catch (Exception ex)
        {
            RollBack(group);
            DebugLog.Write("Insert", $"FAILED, rolled back: {ex}");
            return new(false, $"Not inserted, and the model is unchanged: {ex.Message}");
        }
    }

    private static (ElementId InstanceId, string Message) InsertInGroup(
        Document doc, InsertRequest request, FamilySymbol symbol, List<MeasuredPiece> pieces)
    {
        ElementId instanceId;
        ElementId[] halves;
        Placement placement;
        string typeName;
        ElementId? systemId;

        using (var tx = Begin(doc, "Insert inline component"))
        {
            var corePieces = pieces.Select(p => p.Piece).ToList();
            var distance = RunPlacement.DistanceAt(corePieces, request.At);

            // Length and size are only known once the family is placed, so place it, measure, then
            // decide where it fits. A first guess that ignores length picks the pipe to size against.
            var guess = RunPlacement.Locate(corePieces, distance, 0, EndClearance);
            if (guess.Outcome != PlacementOutcome.Placed)
                throw Refuse(doc, guess);

            var instance = Place(doc, symbol, (Pipe)doc.GetElement(pieces[guess.PieceIndex].ElementId), pieces[guess.PieceIndex].Start);
            var length = FitToPipe(doc, instance, (Pipe)doc.GetElement(pieces[guess.PieceIndex].ElementId));

            placement = RunPlacement.Locate(corePieces, distance, length, EndClearance);
            if (placement.Outcome != PlacementOutcome.Placed)
                throw Refuse(doc, placement);

            var piece = pieces[placement.PieceIndex];
            var pipe = (Pipe)doc.GetElement(piece.ElementId);
            CheckEditable(doc, pipe);
            if (placement.PieceIndex != guess.PieceIndex)
                FitToPipe(doc, instance, pipe);

            systemId = pipe.MEPSystem?.Id;
            var along = (piece.End - piece.Start).Normalize();
            var center = piece.Start + along * placement.OffsetInPiece;
            Align(doc, instance, center, along, FlowAlong(pipe, along));

            var newId = PlumbingUtils.BreakCurve(doc, pipe.Id, center);
            if (newId == ElementId.InvalidElementId)
                throw new InsertRefusedException("Revit could not split the pipe there.");
            doc.Regenerate();

            halves = [pipe.Id, newId];
            foreach (var id in halves)
                TrimAndConnect(doc, (Pipe)doc.GetElement(id), instance, center);
            doc.Regenerate();

            if (Opposed(instance).Any(c => !c.IsConnected))
                throw new InsertRefusedException("The component did not connect on both sides.");

            instanceId = instance.Id;
            typeName = $"{instance.Symbol.FamilyName} : {instance.Symbol.Name}";
            Commit(tx);
        }

        EnsureSystem(doc, systemId, instanceId, halves);

        var message = $"Inserted {typeName}.";
        if (Math.Abs(placement.Shift) > EndClearance)
            message += $" Moved {Length(doc, Math.Abs(placement.Shift))} along the run to fit.";
        return (instanceId, message);
    }

    // ---- placing -------------------------------------------------------------------------------

    private static FamilyInstance Place(Document doc, FamilySymbol symbol, Pipe pipe, XYZ point)
    {
        if (!symbol.IsActive)
        {
            symbol.Activate();
            doc.Regenerate();
        }

        var instance = pipe.ReferenceLevel is { } level
            ? doc.Create.NewFamilyInstance(point, symbol, level, StructuralType.NonStructural)
            : doc.Create.NewFamilyInstance(point, symbol, StructuralType.NonStructural);
        doc.Regenerate();
        return instance;
    }

    /// <summary>
    /// Gives the component the pipe's size, by its own size parameter or else by the type of the same
    /// family that has it, and returns the length between its connectors.
    /// </summary>
    private static double FitToPipe(Document doc, FamilyInstance instance, Pipe pipe)
    {
        var radius = RunMeasurer.Ends(pipe).First().Radius;

        if (!HasRadius(instance, radius))
        {
            foreach (var connector in Opposed(instance))
            {
                try { connector.Radius = radius; }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { /* size is set by the type */ }
            }

            doc.Regenerate();
        }

        if (!HasRadius(instance, radius))
        {
            var original = instance.Symbol.Id;
            foreach (var typeId in instance.Symbol.GetSimilarTypes()
                         .Where(id => doc.GetElement(id) is FamilySymbol s && s.Family.Id == instance.Symbol.Family.Id && id != original)
                         .ToList())
            {
                instance.ChangeTypeId(typeId);
                doc.Regenerate();
                if (HasRadius(instance, radius)) break;
            }
        }

        if (!HasRadius(instance, radius))
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} has no type that matches this {Length(doc, 2 * radius)} pipe.");

        var ends = Opposed(instance);
        return ends[0].Origin.DistanceTo(ends[1].Origin);
    }

    private static bool HasRadius(FamilyInstance instance, double radius) =>
        Opposed(instance).All(c => Math.Abs(c.Radius - radius) < Tolerance);

    /// <summary>The two connectors a pipe can run through, or a refusal when the family is not inline.</summary>
    private static List<Connector> Opposed(FamilyInstance instance)
    {
        var ends = RunMeasurer.PipingConnectors(instance).ToList();
        if (ends.Count == 2 && ends.All(c => c.Shape == ConnectorProfileType.Round))
        {
            var axis = ends[1].Origin - ends[0].Origin;
            if (axis.GetLength() > Tolerance
                && ends[0].CoordinateSystem.BasisZ.DotProduct(axis.Normalize()) < -0.999
                && ends[1].CoordinateSystem.BasisZ.DotProduct(axis.Normalize()) > 0.999)
                return ends;
        }

        throw new InsertRefusedException(
            $"{instance.Symbol.FamilyName} can't go inline: it needs exactly two pipe connections, directly opposite each other.");
    }

    /// <summary>Turns the component onto the pipe, inlet upstream when both directions are known, and
    /// centres it between its connectors.</summary>
    private static void Align(Document doc, FamilyInstance instance, XYZ center, XYZ along, XYZ? flow)
    {
        var target = flow ?? along;
        var axis = Axis(instance);
        var origin = ((LocationPoint)instance.Location).Point;

        // Turn on plan first and tilt second, so a valve on a level or sloped pipe stays upright.
        var flatTarget = new XYZ(target.X, target.Y, 0);
        var flatAxis = new XYZ(axis.X, axis.Y, 0);
        if (flatTarget.GetLength() > Tolerance && flatAxis.GetLength() > Tolerance)
        {
            Turn(doc, instance, origin, XYZ.BasisZ, flatAxis.Normalize().AngleOnPlaneTo(flatTarget.Normalize(), XYZ.BasisZ));
            axis = Axis(instance);
        }

        var tiltAxis = axis.CrossProduct(target);
        if (tiltAxis.GetLength() > Tolerance)
            Turn(doc, instance, origin, tiltAxis.Normalize(), axis.AngleTo(target));

        if (Axis(instance).DotProduct(target) < 1 - 1e-6)
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} can't be turned to follow this pipe.");

        var ends = Opposed(instance);
        ElementTransformUtils.MoveElement(doc, instance.Id, center - (ends[0].Origin + ends[1].Origin) / 2);
        doc.Regenerate();

        ends = Opposed(instance);
        if (((ends[0].Origin + ends[1].Origin) / 2).DistanceTo(center) > Tolerance)
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} can't be placed at the height of this pipe.");
    }

    private static void Turn(Document doc, FamilyInstance instance, XYZ origin, XYZ about, double angle)
    {
        if (Math.Abs(angle) < 1e-9 || Math.Abs(angle - 2 * Math.PI) < 1e-9) return;
        ElementTransformUtils.RotateElement(doc, instance.Id, Line.CreateUnbound(origin, about), angle);
        doc.Regenerate();
    }

    /// <summary>From inlet to outlet when the family says which is which, otherwise between connectors.</summary>
    private static XYZ Axis(FamilyInstance instance)
    {
        var ends = Opposed(instance);
        if (Direction(ends[0]) == FlowDirectionType.Out || Direction(ends[1]) == FlowDirectionType.In)
            ends.Reverse();
        return (ends[1].Origin - ends[0].Origin).Normalize();
    }

    /// <summary>The direction water moves in the pipe, or null when Revit does not know.</summary>
    private static XYZ? FlowAlong(Pipe pipe, XYZ along)
    {
        var ends = RunMeasurer.Ends(pipe).ToList();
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

    /// <summary>
    /// Shortens one half to the component's connector and joins them. ConnectTo alone reports success
    /// but leaves the pipe running into the middle of the component.
    /// </summary>
    private static void TrimAndConnect(Document doc, Pipe half, FamilyInstance instance, XYZ center)
    {
        var curve = (Line)((LocationCurve)half.Location).Curve;
        var cutAtStart = curve.GetEndPoint(0).DistanceTo(center) < curve.GetEndPoint(1).DistanceTo(center);
        var outer = curve.GetEndPoint(cutAtStart ? 1 : 0);
        var side = Opposed(instance).OrderBy(c => c.Origin.DistanceTo(outer)).First();

        ((LocationCurve)half.Location).Curve = cutAtStart
            ? Line.CreateBound(side.Origin, outer)
            : Line.CreateBound(outer, side.Origin);
        doc.Regenerate();

        side = Opposed(instance).OrderBy(c => c.Origin.DistanceTo(outer)).First();
        var open = RunMeasurer.Ends(half).OrderBy(c => c.Origin.DistanceTo(side.Origin)).First();
        if (open.Origin.DistanceTo(side.Origin) > Tolerance)
            throw new InsertRefusedException("The pipe could not be trimmed to the component.");
        if (!open.IsConnectedTo(side))
            open.ConnectTo(side);
    }

    /// <summary>
    /// A split leaves the new half outside its system, and the component with it, even though both are
    /// connected. IsWellConnected does not notice, so membership is checked on the elements. Each
    /// repair is its own transaction because Revit settles systems on commit.
    /// </summary>
    private static void EnsureSystem(Document doc, ElementId? systemId, ElementId instanceId, ElementId[] halves)
    {
        if (systemId is null || InSystem()) return;

        using (var tx = Begin(doc, "Rejoin system"))
        {
            foreach (var connector in halves.SelectMany(id => RunMeasurer.PipingConnectors(doc.GetElement(id))).ToList())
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
            var systemType = doc.GetElement(systemId)?.GetTypeId();
            foreach (var id in halves)
            {
                if (systemType is not null && doc.GetElement(id) is Pipe { MEPSystem: null } pipe)
                    pipe.SetSystemType(systemType);
            }

            Commit(tx);
        }

        DebugLog.Write("Insert", $"System after reassigning the type: ok={InSystem()}");
        if (!InSystem())
            throw new InsertRefusedException("Not inserted: Revit left part of the pipe out of its system. The model is unchanged.");

        // Revit may keep the old system or replace it with a new one; what matters is that both
        // halves and the component share one.
        bool InSystem()
        {
            var ids = halves.Append(instanceId)
                .SelectMany(id => RunMeasurer.PipingConnectors(doc.GetElement(id)))
                .Select(c => c.MEPSystem?.Id)
                .Distinct().ToList();
            return ids is [not null];
        }
    }

    // ---- shared --------------------------------------------------------------------------------

    private static void CheckEditable(Document doc, Pipe pipe)
    {
        if (pipe.GroupId != ElementId.InvalidElementId)
            throw new InsertRefusedException("That pipe is in a model group. Edit the group or ungroup it first.");
        if (pipe.Pinned)
            throw new InsertRefusedException("That pipe is pinned. Unpin it first.");
        if (doc.IsWorkshared
            && WorksharingUtils.GetCheckoutStatus(doc, pipe.Id, out var owner) == CheckoutStatus.OwnedByOtherUser)
            throw new InsertRefusedException($"That pipe is checked out by {owner}.");
    }

    private static InsertRefusedException Refuse(Document doc, Placement placement) => new(
        placement.Outcome == PlacementOutcome.NoStraightPiece
            ? "This run has no straight pipe to insert into."
            : $"No straight pipe in this run is long enough: it needs {Length(doc, placement.RequiredLength)}, and the longest is {Length(doc, placement.LongestAvailable)}.");

    private static string Length(Document doc, double feet) =>
        UnitFormatUtils.Format(doc.GetUnits(), SpecTypeId.Length, feet, false);

    private static IEnumerable<InsertableType> Symbols(Document doc, BuiltInCategory category, Func<PartType, bool> accepts) =>
        new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(category).Cast<FamilySymbol>()
            .Where(s => s.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased
                && accepts((PartType)(s.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger() ?? -1)))
            .Select(s => new InsertableType(s.Id.Value, s.FamilyName, s.Name, s.Category?.Name ?? ""));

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
            throw new InsertRefusedException("Revit rejected the change, so the model is unchanged.");
    }

    private static void RollBack(TransactionGroup group)
    {
        if (group.HasStarted() && !group.HasEnded())
            group.RollBack();
    }

    private sealed class InsertRefusedException(string message) : Exception(message);
}
