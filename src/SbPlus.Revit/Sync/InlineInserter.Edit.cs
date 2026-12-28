using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using SbPlus.Core.Editing;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Sync;

/// <summary>What to do with a component that is already in the model.</summary>
public abstract record ComponentEdit
{
    private ComponentEdit() { }

    /// <summary>Take it out and make one line of the two it joined.</summary>
    public sealed record Remove : ComponentEdit;

    /// <summary>Put another type in its place.</summary>
    public sealed record Swap(long TypeId) : ComponentEdit;

    /// <summary>Put it at another spot, on the same run or a different one.</summary>
    public sealed record Move(IReadOnlyList<RunStop> Run, DropPoint At) : ComponentEdit;
}

public sealed record EditRequest(long ComponentId, ComponentEdit Edit, Discipline Discipline);

/// <summary>
/// Moves, swaps and removes components. The element itself is kept wherever it stays in the model, with
/// its parameters and tags, and the lines beside it are only cut or joined when it leaves them.
/// </summary>
public static partial class InlineInserter
{
    /// <summary>One end of a component. <see cref="Line"/> is null when it sits directly against a
    /// fitting; <see cref="Outer"/> is then where the two meet.</summary>
    private sealed record Side(MEPCurve? Line, XYZ Outer, ElementId NeighbourId, int NeighbourPort);

    /// <summary>Where a component stands. <see cref="Axis"/> points from A to B.</summary>
    private sealed record Site(FamilyInstance Instance, Domain Domain, XYZ Center, XYZ Axis, Side A, Side B, ElementId? SystemId)
    {
        public IEnumerable<MEPCurve> Lines => new[] { A.Line, B.Line }.OfType<MEPCurve>();
        public double Along(XYZ point) => (point - Center).DotProduct(Axis);
    }

    public static InsertResult Edit(UIDocument uidoc, EditRequest request)
    {
        var doc = uidoc.Document;
        if (doc.IsReadOnly) return new(false, "This model is read-only.");
        if (request.Discipline is not (Discipline.Piping or Discipline.Duct))
            return new(false, "Only components in pipe and duct can be changed here.");

        const string stale = "The model changed since this was drawn. The schematic was refreshed, so try again.";
        if (doc.GetElement(new ElementId(request.ComponentId)) is not FamilyInstance instance)
            return new(false, stale, IsStale: true);

        var domain = DomainOf(request.Discipline);
        var name = instance.Symbol.FamilyName;
        switch (request.Edit)
        {
            case ComponentEdit.Remove:
                return AsOneStep(uidoc, $"Remove {name}", () => RemoveInGroup(doc, instance, domain));

            case ComponentEdit.Swap swap:
                if (doc.GetElement(new ElementId(swap.TypeId)) is not FamilySymbol symbol)
                    return new(false, "That component type is no longer in the model. Reopen the Edit list.");
                return AsOneStep(uidoc, $"Swap {name}", () => SwapInGroup(doc, instance, symbol, domain));

            case ComponentEdit.Move move:
                if (RunMeasurer.Measure(doc, move.Run, domain) is not { } pieces)
                    return new(false, stale, IsStale: true);
                return AsOneStep(uidoc, $"Move {name}", () => MoveInGroup(doc, instance, move, pieces, domain));

            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }
    }

    // ---- the three edits -----------------------------------------------------------------------

    private static (ElementId? Select, string Message) RemoveInGroup(Document doc, FamilyInstance instance, Domain domain)
    {
        var name = instance.Symbol.FamilyName;
        Site site;
        NetworkSnapshot before;
        ElementId joined;
        using (var tx = Begin(doc, "Remove inline component"))
        {
            site = ReadSite(doc, instance, domain);
            before = new NetworkSnapshot([instance, .. site.Lines], domain);
            Release(doc, instance, domain);
            joined = CloseGap(doc, site).Id;
            doc.Delete(instance.Id);
            Commit(tx);
        }

        EnsureSystem(doc, domain, site.SystemId, [joined]);
        CheckNetwork(doc, before, [joined]);
        return (null, $"Removed {name} and closed the gap.");
    }

    private static (ElementId? Select, string Message) SwapInGroup(
        Document doc, FamilyInstance instance, FamilySymbol symbol, Domain domain)
    {
        var old = instance.Symbol.FamilyName;
        if (instance.Symbol.Id == symbol.Id)
            throw new InsertRefusedException($"it already is {symbol.FamilyName} : {symbol.Name}.");
        if (!instance.IsValidType(symbol.Id))
            throw new InsertRefusedException($"{symbol.FamilyName} can't take the place of {old}, because Revit only swaps components of the same category.");

        Site site;
        NetworkSnapshot before;
        Placement placement;
        using (var tx = Begin(doc, "Swap inline component"))
        {
            site = ReadSite(doc, instance, domain);
            foreach (var each in site.Lines) CheckEditable(doc, each);
            var line = site.Lines.FirstOrDefault()
                ?? throw new InsertRefusedException($"{old} sits directly between two fittings, so there is nothing to take up a different length.");
            if (site is { A.Line: { } a, B.Line: { } b } && !SameSize(FirstEnd(a), FirstEnd(b)))
                throw new InsertRefusedException($"the {Noun(line)} changes size at {old}.");

            // Read before letting go: afterwards Revit no longer knows which way it flows.
            var direction = Opposed(instance, domain).Any(c => Direction(c) is FlowDirectionType.In or FlowDirectionType.Out)
                ? Axis(instance, line)
                : FlowAlong(line, site.Axis) ?? site.Axis;

            before = new NetworkSnapshot([instance, .. site.Lines], domain);
            Release(doc, instance, domain);
            if (!symbol.IsActive) symbol.Activate();
            instance.ChangeTypeId(symbol.Id);
            doc.Regenerate();

            placement = Seat(doc, site, site.Center, FitToLine(doc, instance, line),
                center => Align(doc, instance, line, center, direction));
            Commit(tx);
        }

        var lines = site.Lines.Select(l => l.Id).ToList();
        EnsureSystem(doc, domain, site.SystemId, lines, instance.Id);
        CheckNetwork(doc, before, lines);
        var message = $"Swapped {old} for {instance.Symbol.FamilyName} : {instance.Symbol.Name}.";
        if (Math.Abs(placement.Shift) > EndClearance)
            message += $" It moved {Length(doc, Math.Abs(placement.Shift))} to fit.";
        return (instance.Id, message);
    }

    private static (ElementId? Select, string Message) MoveInGroup(
        Document doc, FamilyInstance instance, ComponentEdit.Move move, List<MeasuredPiece> pieces, Domain domain)
    {
        var corePieces = pieces.Select(p => p.Piece).ToList();
        var distance = RunPlacement.DistanceAt(corePieces, move.At, move.Run.Count - 1);
        // Only which line, and where on it. Whether there is room depends on what the move leaves behind.
        var spot = RunPlacement.Locate(corePieces, distance, 0, 0);
        if (spot.Outcome != PlacementOutcome.Placed)
            throw Refuse(doc, instance.Symbol, spot, pieces, distance);

        var piece = pieces[spot.PieceIndex];
        var direction = (piece.End - piece.Start).Normalize();
        var point = piece.Start + direction * spot.OffsetInPiece;
        var target = (MEPCurve)doc.GetElement(piece.ElementId);

        Site site;
        NetworkSnapshot before;
        Placement placement;
        ElementId? targetSystem;
        List<ElementId> lines;
        ElementId? closed = null;
        using (var tx = Begin(doc, "Move inline component"))
        {
            site = ReadSite(doc, instance, domain);
            CheckEditable(doc, target);
            foreach (var each in site.Lines) CheckEditable(doc, each);
            targetSystem = target.MEPSystem?.Id;
            before = new NetworkSnapshot(
                new Element[] { instance, target }.Concat(site.Lines).DistinctBy(e => e.Id).ToList(), domain);

            if (SlidesTo(site, target, point))
            {
                Release(doc, instance, domain);
                var ends = Opposed(instance, domain);
                placement = Seat(doc, site, point, ends[0].Origin.DistanceTo(ends[1].Origin), center =>
                {
                    ElementTransformUtils.MoveElement(doc, instance.Id, center - site.Center);
                    doc.Regenerate();
                });
                lines = site.Lines.Select(l => l.Id).ToList();
            }
            else
            {
                var flow = FlowAlong(target, direction) ?? direction;
                var isBeside = site.Lines.Any(l => l.Id == target.Id);
                Release(doc, instance, domain);
                var joined = CloseGap(doc, site);
                if (isBeside) target = joined;
                else closed = joined.Id;

                var length = FitToLine(doc, instance, target);
                var stretch = RunMeasurer.Stretch(target, point, domain)
                    ?? throw new InsertRefusedException($"the {Noun(target)} there is not straight.");
                var along = (stretch.End - stretch.Start).Normalize();
                var at = (point - stretch.Start).DotProduct(along);
                placement = RunPlacement.Locate([stretch.Piece], at, length, EndClearance);
                if (placement.Outcome != PlacementOutcome.Placed)
                    throw Refuse(doc, instance.Symbol, placement, [stretch], at);

                TakeLevel(doc, instance, target);
                var center = stretch.Start + along * placement.OffsetInPiece;
                Align(doc, instance, target, center, flow);
                lines = [.. Split(doc, target, instance, center)];
            }

            Commit(tx);
        }

        EnsureSystem(doc, domain, targetSystem, lines, instance.Id);
        if (closed is not null)
        {
            EnsureSystem(doc, domain, site.SystemId, [closed]);
            lines.Add(closed);
        }

        CheckNetwork(doc, before, lines);
        var message = $"Moved {instance.Symbol.FamilyName}.";
        if (Math.Abs(placement.Shift) > EndClearance)
            message += ShiftNote(doc, placement);
        return (instance.Id, message);
    }

    // ---- where it stands -----------------------------------------------------------------------

    private static Site ReadSite(Document doc, FamilyInstance instance, Domain domain)
    {
        CheckEditable(doc, instance);
        var ends = Opposed(instance, domain);
        return new Site(
            instance, domain, (ends[0].Origin + ends[1].Origin) / 2, (ends[1].Origin - ends[0].Origin).Normalize(),
            ReadSide(ends[0]), ReadSide(ends[1]), ends[0].MEPSystem?.Id ?? ends[1].MEPSystem?.Id);

        Side ReadSide(Connector end)
        {
            var neighbour = RunMeasurer.Neighbours(end).FirstOrDefault()
                ?? throw new InsertRefusedException($"{instance.Symbol.FamilyName} is only connected on one side, so change it in Revit.");
            var line = neighbour.Owner as MEPCurve;
            var isPlainLine = neighbour.ConnectorType == ConnectorType.End
                && line is Pipe { IsPlaceholder: false } or Duct { IsPlaceholder: false }
                && line.Location is LocationCurve { Curve: Line };
            var outer = isPlainLine
                ? RunMeasurer.Ends(line!, domain).First(c => c.Id != neighbour.Id).Origin
                : neighbour.Origin;
            return new Side(isPlainLine ? line : null, outer, neighbour.Owner.Id, neighbour.Id);
        }
    }

    private static Connector FirstEnd(MEPCurve line) => RunMeasurer.Ends(line, DomainOf(line)).First();

    private static void Release(Document doc, FamilyInstance instance, Domain domain)
    {
        foreach (var end in RunMeasurer.Connectors(instance, domain).ToList())
        {
            foreach (var neighbour in RunMeasurer.Neighbours(end))
                end.DisconnectFrom(neighbour);
        }

        doc.Regenerate();
    }

    /// <summary>How far the component can go to one side without passing a branch, and what the branch
    /// there takes up.</summary>
    private static (double At, double Taken) Limit(Site site, Side side)
    {
        if (side.Line is not { } line) return (site.Along(side.Outer), 0);

        // Just inside the line, because its inner end may no longer touch the component.
        var axis = ((LocationCurve)line.Location).Curve;
        var inner = axis.GetEndPoint(axis.GetEndPoint(0).DistanceTo(side.Outer) < Tolerance ? 1 : 0);
        if (RunMeasurer.Stretch(line, inner, site.Domain) is not { } stretch)
            return (site.Along(side.Outer), 0);
        return stretch.Start.DistanceTo(inner) > stretch.End.DistanceTo(inner)
            ? (site.Along(stretch.Start), stretch.Piece.TakenAtStart)
            : (site.Along(stretch.End), stretch.Piece.TakenAtEnd);
    }

    /// <summary>Whether a spot is on the lines beside the component with no branch in between, so that
    /// it can slide there and both lines stay.</summary>
    private static bool SlidesTo(Site site, MEPCurve target, XYZ point)
    {
        if (site is not { A.Line: { } a, B.Line: { } b } || (target.Id != a.Id && target.Id != b.Id)) return false;
        var at = site.Along(point);
        return at >= Limit(site, site.A).At - Tolerance && at <= Limit(site, site.B).At + Tolerance;
    }

    /// <summary>
    /// Puts the released component between its two neighbours, as near as possible to
    /// <paramref name="wanted"/>, and joins both sides to it. Against a fitting it stays there, and the
    /// line on the other side takes up the difference.
    /// </summary>
    private static Placement Seat(Document doc, Site site, XYZ wanted, double length, Action<XYZ> place)
    {
        var (from, takenFrom) = Limit(site, site.A);
        var (to, takenTo) = Limit(site, site.B);
        // No clearance is needed on a side that touches a fitting, so give that side its share back.
        var spare = (site.A.Line is null ? EndClearance : 0, site.B.Line is null ? EndClearance : 0);
        var piece = new RunPiece(0, to - from + spare.Item1 + spare.Item2, true) { TakenAtStart = takenFrom, TakenAtEnd = takenTo };
        var start = from - spare.Item1;

        var at = site.A.Line is null ? 0 : site.B.Line is null ? piece.Length : site.Along(wanted) - start;
        var placement = RunPlacement.Locate([piece], Math.Clamp(at, 0, piece.Length), length, EndClearance);
        if (placement.Outcome != PlacementOutcome.Placed)
            throw new InsertRefusedException(
                $"{site.Instance.Symbol.FamilyName} doesn't fit there. It needs at least {Length(doc, placement.RequiredLength)} of straight length, and there is {Length(doc, placement.AvailableLength)}.");

        var center = site.Center + site.Axis * (start + placement.OffsetInPiece);
        place(center);
        foreach (var side in new[] { site.A, site.B })
        {
            if (side.Line is { } line) TrimAndConnect(doc, line, site.Instance, side.Outer);
            else ConnectAt(doc, Opposed(site.Instance, site.Domain), side);
        }

        doc.Regenerate();
        if (Opposed(site.Instance, site.Domain).Any(c => !c.IsConnected))
            throw new InsertRefusedException("the component did not connect on both sides.");
        return placement with { Shift = site.Along(center) - site.Along(wanted) };
    }

    // ---- closing the gap -----------------------------------------------------------------------

    /// <summary>
    /// Makes one line of what is left on both sides of a released component, and returns it. A line
    /// with branches tapped into it is the one that stays, because its branches go with it.
    /// </summary>
    private static MEPCurve CloseGap(Document doc, Site site)
    {
        var name = site.Instance.Symbol.FamilyName;
        foreach (var each in site.Lines) CheckEditable(doc, each);

        if (site is { A.Line: { } a, B.Line: { } b })
        {
            var noun = Noun(a);
            if (a.GetTypeId() != b.GetTypeId() || !SameSize(FirstEnd(a), FirstEnd(b)))
                throw new InsertRefusedException($"the {noun} changes type or size at {name}, so the two sides can't become one.");
            if (InsulationLiningBase.GetInsulationIds(doc, a.Id).Count != InsulationLiningBase.GetInsulationIds(doc, b.Id).Count)
                throw new InsertRefusedException($"the {noun} is insulated on only one side of {name}, so the two sides can't become one.");

            var measurer = new RunMeasurer(site.Domain);
            if (measurer.HasTaps(a) && measurer.HasTaps(b))
                throw new InsertRefusedException($"branches are tapped into the {noun} on both sides of {name}, and Revit can't join the two sides without disturbing them.");

            var keepsB = measurer.HasTaps(b) || (!measurer.HasTaps(a) && LengthOf(b) > LengthOf(a));
            var (keep, drop) = keepsB ? (site.B, site.A) : (site.A, site.B);
            var beyond = RunMeasurer.Ends(drop.Line!, site.Domain)
                .Where(c => c.Origin.DistanceTo(drop.Outer) < Tolerance)
                .SelectMany(RunMeasurer.Neighbours)
                .Select(c => new Side(null, drop.Outer, c.Owner.Id, c.Id))
                .FirstOrDefault();
            doc.Delete(drop.Line!.Id);
            doc.Regenerate();
            return Extend(doc, keep, drop.Outer, beyond);
        }

        if (site.Lines.Any())
            return site.A.Line is not null ? Extend(doc, site.A, site.B.Outer, site.B) : Extend(doc, site.B, site.A.Outer, site.A);

        throw new InsertRefusedException($"{name} sits directly between two fittings, so there is no pipe or duct to close the gap with.");

        static double LengthOf(MEPCurve line) => ((LocationCurve)line.Location).Curve.Length;
    }

    /// <summary>Lengthens a line to a point and joins it to what is there, if anything.</summary>
    private static MEPCurve Extend(Document doc, Side side, XYZ to, Side? beyond)
    {
        var line = side.Line!;
        var location = (LocationCurve)line.Location;
        var curve = (Line)location.Curve;
        if (Math.Abs(curve.Direction.DotProduct((to - side.Outer).Normalize())) < 1 - 1e-6)
            throw new InsertRefusedException($"the two sides are not in line, so the {Noun(line)} can't close the gap.");

        location.Curve = curve.GetEndPoint(0).DistanceTo(side.Outer) < Tolerance
            ? Line.CreateBound(side.Outer, to)
            : Line.CreateBound(to, side.Outer);
        doc.Regenerate();

        if (beyond is not null)
        {
            ConnectAt(doc, RunMeasurer.Ends(line, DomainOf(line)).ToList(), beyond);
            doc.Regenerate();
        }

        return line;
    }

    /// <summary>Joins whichever of <paramref name="ends"/> is at the neighbour of <paramref name="side"/> to it.</summary>
    private static void ConnectAt(Document doc, List<Connector> ends, Side side)
    {
        var end = ends.OrderBy(c => c.Origin.DistanceTo(side.Outer)).First();
        var neighbour = RunMeasurer.Connectors(doc.GetElement(side.NeighbourId), end.Domain).First(c => c.Id == side.NeighbourPort);
        if (end.Origin.DistanceTo(neighbour.Origin) > Tolerance)
            throw new InsertRefusedException("the parts could not be made to meet.");
        if (!SameSize(end, neighbour))
            throw new InsertRefusedException($"the sizes there don't match ({Describe(doc, side.NeighbourId)}).");
        if (!end.IsConnectedTo(neighbour))
            end.ConnectTo(neighbour);
    }

    /// <summary>Gives a component the level of the line it moves to. Done before it is placed, because
    /// changing the level can move it.</summary>
    private static void TakeLevel(Document doc, FamilyInstance instance, MEPCurve line)
    {
        if (line.ReferenceLevel is not { } level || instance.LevelId == level.Id) return;
        if (instance.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM) is not { IsReadOnly: false } parameter) return;
        parameter.Set(level.Id);
        doc.Regenerate();
    }

    private static void CheckNetwork(Document doc, NetworkSnapshot before, IReadOnlyList<ElementId> lines)
    {
        CheckNeighbours(doc, before, lines);
        if (!before.SystemsKept(doc))
            throw new InsertRefusedException("Revit would have split the system in two.");
    }
}
