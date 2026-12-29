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

public sealed record EditRequest(Document Document, long ComponentId, ComponentEdit Edit, Discipline Discipline);

/// <summary>
/// Moves, swaps and removes components. The element itself is kept wherever it stays in the model, with
/// its parameters and tags, and the lines beside it are only cut or joined when it leaves them.
/// </summary>
public static partial class InlineInserter
{
    /// <summary>Shortest move worth telling the user about, in feet (1/16 inch).</summary>
    private const double Noticeable = 1.0 / 192.0;

    /// <summary>One end of a component. <see cref="Line"/> is null when it sits directly against a
    /// fitting; <see cref="Outer"/> is then where the two meet.</summary>
    private sealed record Side(MEPCurve? Line, XYZ Outer, ElementId NeighbourId, int NeighbourPort, ElementId? SystemId);

    /// <summary>Where a component stands. <see cref="Axis"/> points from A to B.</summary>
    private sealed record Site(
        FamilyInstance Instance, Domain Domain, XYZ Center, XYZ Axis, double Length, Side A, Side B, HashSet<ElementId> Circuits)
    {
        public IEnumerable<MEPCurve> Lines => new[] { A.Line, B.Line }.OfType<MEPCurve>();
        public List<LineInSystem> LinesInSystem =>
            [.. new[] { A, B }.Where(s => s.Line is not null).Select(s => new LineInSystem(s.Line!.Id, s.SystemId))];
        public double Along(XYZ point) => (point - Center).DotProduct(Axis);
    }

    public static InsertResult Edit(UIDocument uidoc, EditRequest request)
    {
        var doc = uidoc.Document;
        if (OtherModel(doc, request.Document) is { } refusal) return refusal;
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
        var lost = new List<string>();
        using (var tx = Begin(doc, "Remove inline component"))
        {
            site = ReadSite(doc, instance, domain);
            if (site.Circuits.Count > 0)
                throw new InsertRefusedException($"{name} is on an electrical circuit, which would lose it. Take it off the circuit first.");
            before = new NetworkSnapshot([instance, .. site.Lines], domain);
            Release(doc, instance, domain);
            joined = CloseGap(doc, site, lost).Id;
            lost.AddRange(Delete(doc, instance.Id));
            Commit(tx);
        }

        EnsureSystem(doc, domain, before, [new LineInSystem(joined, site.A.SystemId)]);
        CheckNetwork(doc, before, [joined]);
        return (null, $"Removed {name} and closed the gap.{LostNote(lost)}");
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
        EnsureSystem(doc, domain, before, site.LinesInSystem, instance.Id);
        CheckNetwork(doc, before, lines);
        CheckCircuits(site);
        var message = $"Swapped {old} for {instance.Symbol.FamilyName} : {instance.Symbol.Name}.";
        if (Math.Abs(placement.Shift) > Noticeable)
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
        List<LineInSystem> lines;
        LineInSystem? closed = null;
        var lost = new List<string>();
        using (var tx = Begin(doc, "Move inline component"))
        {
            site = ReadSite(doc, instance, domain);
            CheckEditable(doc, target);
            targetSystem = target.MEPSystem?.Id;
            before = new NetworkSnapshot(
                new Element[] { instance, target }.Concat(site.Lines).DistinctBy(e => e.Id).ToList(), domain);

            if (SlidesTo(site, target, point))
            {
                Release(doc, instance, domain);
                placement = Seat(doc, site, point, site.Length, center =>
                {
                    ElementTransformUtils.MoveElement(doc, instance.Id, center - site.Center);
                    doc.Regenerate();
                });
                lines = site.LinesInSystem;
            }
            else
            {
                var flow = FlowAlong(target, direction) ?? direction;
                var isBeside = site.Lines.Any(l => l.Id == target.Id);
                Release(doc, instance, domain);
                var joined = CloseGap(doc, site, lost);
                if (isBeside) target = joined;
                else closed = new LineInSystem(joined.Id, site.A.SystemId);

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
                lines = [.. Split(doc, target, instance, center).Select(id => new LineInSystem(id, targetSystem))];
            }

            Commit(tx);
        }

        EnsureSystem(doc, domain, before, lines, instance.Id);
        if (closed is not null)
        {
            EnsureSystem(doc, domain, before, [closed]);
            lines.Add(closed);
        }

        CheckNetwork(doc, before, lines.Select(l => l.Id).ToList());
        CheckCircuits(site);
        var message = $"Moved {instance.Symbol.FamilyName}.";
        if (Math.Abs(placement.Shift) > EndClearance)
            message += ShiftNote(doc, placement);
        return (instance.Id, message + LostNote(lost));
    }

    // ---- where it stands -----------------------------------------------------------------------

    private static Site ReadSite(Document doc, FamilyInstance instance, Domain domain)
    {
        CheckEditable(doc, instance);
        if (RunMeasurer.JoinedOutside(instance, domain).FirstOrDefault() is { } other)
            throw new InsertRefusedException($"{instance.Symbol.FamilyName} is also connected to something else ({Describe(doc, other.Id)}), so change it in Revit.");

        var ends = Opposed(instance, domain);
        var site = new Site(
            instance, domain, (ends[0].Origin + ends[1].Origin) / 2, (ends[1].Origin - ends[0].Origin).Normalize(),
            ends[0].Origin.DistanceTo(ends[1].Origin), ReadSide(ends[0]), ReadSide(ends[1]), CircuitsOf(instance));
        foreach (var each in site.Lines) CheckEditable(doc, each);
        return site;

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
            return new Side(isPlainLine ? line : null, outer, neighbour.Owner.Id, neighbour.Id,
                neighbour.MEPSystem?.Id ?? end.MEPSystem?.Id);
        }
    }

    private static HashSet<ElementId> CircuitsOf(FamilyInstance instance) =>
        instance.MEPModel?.GetElectricalSystems()?.Select(s => s.Id).ToHashSet() ?? [];

    private static void CheckCircuits(Site site)
    {
        if (!CircuitsOf(site.Instance).SetEquals(site.Circuits))
            throw new InsertRefusedException($"Revit would have taken {site.Instance.Symbol.FamilyName} off its electrical circuit.");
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
        var placement = RunPlacement.Refit(RoomOn(site.A, -1), RoomOn(site.B, 1), site.Length, site.Along(wanted), length, EndClearance);
        if (placement.Outcome != PlacementOutcome.Placed)
            throw new InsertRefusedException(
                $"{site.Instance.Symbol.FamilyName} doesn't fit there. It needs at least {Length(doc, placement.RequiredLength)} of straight length, and there is {Length(doc, placement.AvailableLength)}.");

        var center = site.Center + site.Axis * placement.OffsetInPiece;
        place(center);
        foreach (var side in new[] { site.A, site.B })
        {
            if (side.Line is { } line) TrimAndConnect(doc, line, site.Instance, side.Outer);
            else ConnectAt(doc, Opposed(site.Instance, site.Domain), side);
        }

        doc.Regenerate();
        if (Opposed(site.Instance, site.Domain).Any(c => !c.IsConnected))
            throw new InsertRefusedException("the component did not connect on both sides.");
        return placement;

        SideRoom RoomOn(Side side, int sign)
        {
            var (at, taken) = Limit(site, side);
            return new SideRoom(sign * at - taken, side.Line is null);
        }
    }

    // ---- closing the gap -----------------------------------------------------------------------

    /// <summary>
    /// Makes one line of what is left on both sides of a released component, and returns it. A line
    /// with branches tapped into it is the one that stays, because its branches go with it.
    /// </summary>
    /// <param name="lost">Gets what went with the other line; see <see cref="Delete"/>.</param>
    private static MEPCurve CloseGap(Document doc, Site site, List<string> lost)
    {
        var name = site.Instance.Symbol.FamilyName;
        if (!Equals(site.A.SystemId, site.B.SystemId))
            throw new InsertRefusedException($"{name} stands between two systems, and closing the gap would merge them.");

        if (site is { A.Line: { } a, B.Line: { } b })
        {
            var noun = Noun(a);
            if (a.GetTypeId() != b.GetTypeId() || !SameSize(FirstEnd(a), FirstEnd(b)))
                throw new InsertRefusedException($"the {noun} changes type or size at {name}, so the two sides can't become one.");
            if (Difference(a, b) is { } difference)
                throw new InsertRefusedException($"the {noun} has a different {difference} on the two sides of {name}, so they can't become one.");
            if (!Covering(doc, a).SequenceEqual(Covering(doc, b)))
                throw new InsertRefusedException($"the {noun} has different insulation or lining on the two sides of {name}, so they can't become one.");

            var measurer = new RunMeasurer(site.Domain);
            if (measurer.HasTaps(a) && measurer.HasTaps(b))
                throw new InsertRefusedException($"branches are tapped into the {noun} on both sides of {name}, and Revit can't join the two sides without disturbing them.");

            var keepsB = measurer.HasTaps(b) || (!measurer.HasTaps(a) && LengthOf(b) > LengthOf(a));
            var (keep, drop) = keepsB ? (site.B, site.A) : (site.A, site.B);
            var beyond = RunMeasurer.Ends(drop.Line!, site.Domain)
                .Where(c => c.Origin.DistanceTo(drop.Outer) < Tolerance)
                .SelectMany(RunMeasurer.Neighbours)
                .Select(c => new Side(null, drop.Outer, c.Owner.Id, c.Id, drop.SystemId))
                .FirstOrDefault();
            lost.AddRange(Delete(doc, drop.Line!.Id));
            doc.Regenerate();
            return Extend(doc, keep, drop.Outer, beyond);
        }

        if (site.Lines.Any())
            return site.A.Line is not null ? Extend(doc, site.A, site.B.Outer, site.B) : Extend(doc, site.B, site.A.Outer, site.A);

        throw new InsertRefusedException($"{name} sits directly between two fittings, so there is no pipe or duct to close the gap with.");

        static double LengthOf(MEPCurve line) => ((LocationCurve)line.Location).Curve.Length;
    }

    /// <summary>What one of two lines would silently take from the other if they became one, or null.</summary>
    private static string? Difference(MEPCurve a, MEPCurve b)
    {
        if (!Equals(Segment(a), Segment(b))) return "pipe segment";
        if (!Equals(a.CreatedPhaseId, b.CreatedPhaseId) || !Equals(a.DemolishedPhaseId, b.DemolishedPhaseId)) return "phase";
        if (!Equals(a.WorksetId, b.WorksetId)) return "workset";
        return Equals(a.DesignOption?.Id, b.DesignOption?.Id) ? null : "design option";

        static ElementId? Segment(MEPCurve line) => line.get_Parameter(BuiltInParameter.RBS_PIPE_SEGMENT_PARAM)?.AsElementId();
    }

    /// <summary>The insulation and lining on a line, by type and thickness.</summary>
    private static List<(long Type, long Thickness)> Covering(Document doc, MEPCurve line)
    {
        var ids = InsulationLiningBase.GetInsulationIds(doc, line.Id).AsEnumerable();
        if (line is Duct) ids = ids.Concat(InsulationLiningBase.GetLiningIds(doc, line.Id)); // refuses pipe
        return ids.Select(doc.GetElement).OfType<InsulationLiningBase>()
            .Select(c => (c.GetTypeId().Value, (long)Math.Round(c.Thickness / Tolerance)))
            .Order().ToList();
    }

    /// <summary>
    /// Deletes a line or a component, and returns the categories of what went with it, such as tags and
    /// dimensions. Refuses when that would take another component along, such as a sensor on a duct.
    /// </summary>
    private static List<string> Delete(Document doc, ElementId id)
    {
        // Only deleting tells what goes along, and only elements that are still there tell what they are.
        ICollection<ElementId> gone;
        using (var trial = new SubTransaction(doc))
        {
            trial.Start();
            gone = doc.Delete(id);
            trial.RollBack();
        }

        var others = gone.Where(g => g != id).Select(doc.GetElement).Where(e => e is not null).ToList();
        if (others.FirstOrDefault(e => e is FamilyInstance or FabricationPart
                && e.OwnerViewId == ElementId.InvalidElementId && !IsPart(e)) is { } hosted)
            throw new InsertRefusedException($"{(hosted as FamilyInstance)?.Symbol.FamilyName ?? hosted.Name} is placed on it and would be deleted too ({Describe(doc, hosted.Id)}).");

        // Insulation, systems and the centre lines Revit keeps for itself, in a subcategory, are no loss.
        var lost = others
            .Where(e => e is not (InsulationLiningBase or MEPSystem) && !IsPart(e)
                && e.Category is { Parent: null, CategoryType: CategoryType.Model or CategoryType.Annotation })
            .Select(e => e.Category.Name).ToList();
        doc.Delete(id);
        return lost;

        bool IsPart(Element element)
        {
            for (var parent = (element as FamilyInstance)?.SuperComponent; parent is not null; parent = (parent as FamilyInstance)?.SuperComponent)
            {
                if (parent.Id == id) return true;
            }

            return false;
        }
    }

    private static string LostNote(IReadOnlyCollection<string> lost) => lost.Count == 0
        ? ""
        : $" Deleted with it: {string.Join(", ", lost.GroupBy(c => c).OrderBy(g => g.Key).Select(g => $"{g.Key} ({g.Count()})"))}.";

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
}
