using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Model;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Assigns a hydronic <see cref="NodeRole"/> to the mechanical equipment of a set of
/// MEP systems, from connector flow direction and pipe system type.
/// <para>
/// Rationale (recon against the sample model): <c>BaseEquipment</c> is null on every
/// hydronic system, <c>GetPumpSets()</c> is empty even where pumps are modelled, and
/// inline pumps appear only in <c>PipingNetwork</c> — never in <c>Elements</c>. So the
/// classification has to be heuristic and has to walk the network, not just terminals.
/// </para>
/// </summary>
public static class HydronicRoleClassifier
{
    private sealed record ConnectorFacts(FlowDirectionType Direction, PipeSystemType SystemType, long? SystemId);

    public static Dictionary<long, NodeRole> Classify(Document doc, IReadOnlyList<MEPSystem> systemsOfInterest)
    {
        var roles = new Dictionary<long, NodeRole>();
        if (systemsOfInterest is null || systemsOfInterest.Count == 0)
            return roles;

        var systemIds = new HashSet<long>();
        var baseEquipmentIds = new HashSet<long>();
        var pumpSetIds = new HashSet<long>();

        foreach (var system in systemsOfInterest)
        {
            if (system is null) continue;
            systemIds.Add(system.Id.Value);

            try
            {
                var baseEquip = system.BaseEquipment;
                if (baseEquip is not null) baseEquipmentIds.Add(baseEquip.Id.Value);
            }
            catch { }

            if (system is PipingSystem ps)
            {
                try
                {
                    foreach (ElementId pumpId in ps.GetPumpSets())
                        pumpSetIds.Add(pumpId.Value);
                }
                catch { }
            }
        }

        var candidates = CollectMechanicalEquipment(systemsOfInterest);
        DebugLog.Write("RoleClassifier",
            $"systems={systemIds.Count}, candidates={candidates.Count}, pumpSetIds={pumpSetIds.Count}, baseEquipment={baseEquipmentIds.Count}");

        foreach (var (elementId, instance) in candidates)
        {
            var connectors = ReadConnectorFacts(instance);
            var role = DetermineRole(elementId, instance, connectors, systemIds, pumpSetIds, baseEquipmentIds);
            if (role == NodeRole.None) continue;

            roles[elementId] = role;
            DebugLog.Write("RoleClassifier",
                $"{elementId} \"{SafeFamilyName(instance)}\" → {role} " +
                $"[{string.Join(", ", connectors.Select(c => $"{c.Direction}/{c.SystemType}/sys={c.SystemId?.ToString() ?? "none"}"))}]");
        }

        return roles;
    }

    /// <summary>
    /// Returns the lowest-ElementId element in <paramref name="allElements"/> carrying
    /// <paramref name="role"/>, or null. Lowest id keeps root selection deterministic
    /// when a system has several equally valid sources (e.g. two parallel chillers).
    /// </summary>
    public static Element? FindLowestIdWithRole(
        Dictionary<long, Element> allElements,
        IReadOnlyDictionary<long, NodeRole>? roles,
        NodeRole role)
    {
        if (roles is null) return null;

        Element? best = null;
        long bestId = long.MaxValue;
        foreach (var pair in roles)
        {
            if (pair.Value != role) continue;
            if (pair.Key >= bestId) continue;
            if (!allElements.TryGetValue(pair.Key, out var element)) continue;
            best = element;
            bestId = pair.Key;
        }

        return best;
    }

    private static NodeRole DetermineRole(
        long elementId,
        FamilyInstance instance,
        List<ConnectorFacts> connectors,
        HashSet<long> systemIds,
        HashSet<long> pumpSetIds,
        HashSet<long> baseEquipmentIds)
    {
        // 1 — Pump.
        if (pumpSetIds.Contains(elementId))
            return NodeRole.Pump;

        if (connectors.Count > 0)
        {
            var distinctSystems = connectors.Select(c => c.SystemId).Distinct().ToList();
            var inCount = connectors.Count(c => c.Direction == FlowDirectionType.In);
            var outCount = connectors.Count(c => c.Direction == FlowDirectionType.Out);
            if (distinctSystems.Count == 1
                && distinctSystems[0] is long onlySystem
                && systemIds.Contains(onlySystem)
                && inCount == 1 && outCount == 1)
            {
                return NodeRole.Pump;
            }
        }

        var familyName = SafeFamilyName(instance);
        if (familyName.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0)
            return NodeRole.Pump;

        var isBaseEquipment = baseEquipmentIds.Contains(elementId);

        // 2 — HeatTransfer (source): sends supply out, and either takes return in or is base equipment.
        var sendsSupplyOut = connectors.Any(c => c.Direction == FlowDirectionType.Out
            && c.SystemType is PipeSystemType.SupplyHydronic or PipeSystemType.OtherPipe);
        var takesReturnIn = connectors.Any(c => c.Direction == FlowDirectionType.In
            && c.SystemType == PipeSystemType.ReturnHydronic);
        if (sendsSupplyOut && (takesReturnIn || isBaseEquipment))
            return NodeRole.HeatTransfer;

        // 3 — Load (served equipment): supply in, return out.
        var takesSupplyIn = connectors.Any(c => c.Direction == FlowDirectionType.In
            && c.SystemType == PipeSystemType.SupplyHydronic);
        var sendsReturnOut = connectors.Any(c => c.Direction == FlowDirectionType.Out
            && c.SystemType == PipeSystemType.ReturnHydronic);
        if (takesSupplyIn && sendsReturnOut)
            return NodeRole.Load;

        var otherIn = connectors.Where(c => c.Direction == FlowDirectionType.In
            && c.SystemType == PipeSystemType.OtherPipe).ToList();
        var otherOut = connectors.Where(c => c.Direction == FlowDirectionType.Out
            && c.SystemType == PipeSystemType.OtherPipe).ToList();
        if (otherIn.Count > 0 && otherOut.Count > 0
            && otherIn.Any(i => otherOut.Any(o => o.SystemId != i.SystemId)))
        {
            return NodeRole.Load;
        }

        // 4 — Last resort: base equipment is the source by definition.
        return isBaseEquipment ? NodeRole.HeatTransfer : NodeRole.None;
    }

    private static Dictionary<long, FamilyInstance> CollectMechanicalEquipment(IReadOnlyList<MEPSystem> systems)
    {
        var found = new Dictionary<long, FamilyInstance>();

        foreach (var system in systems)
        {
            if (system is null) continue;

            foreach (Element e in system.Elements)
                TryAddCandidate(e, found);

            if (system is PipingSystem ps)
            {
                foreach (Element e in ps.PipingNetwork)
                    TryAddCandidate(e, found);
            }
        }

        return found;
    }

    private static void TryAddCandidate(Element? element, Dictionary<long, FamilyInstance> found)
    {
        if (element is not FamilyInstance fi) return;
        if (fi.Category?.BuiltInCategory != BuiltInCategory.OST_MechanicalEquipment) return;
        found[fi.Id.Value] = fi;
    }

    private static List<ConnectorFacts> ReadConnectorFacts(FamilyInstance instance)
    {
        var facts = new List<ConnectorFacts>();
        var connectors = instance.MEPModel?.ConnectorManager?.Connectors;

        foreach (var connector in ConnectorIterator.Iterate(connectors))
        {
            try
            {
                if (connector.Domain != Domain.DomainPiping) continue;
                if (connector.ConnectorType == ConnectorType.Logical) continue;
                facts.Add(new ConnectorFacts(
                    connector.Direction,
                    connector.PipeSystemType,
                    connector.MEPSystem?.Id.Value));
            }
            catch
            {
                // Unsolved flow (or a connector without a system) can throw on read; skip it.
            }
        }

        return facts;
    }

    private static string SafeFamilyName(FamilyInstance instance)
    {
        try { return instance.Symbol?.FamilyName ?? string.Empty; }
        catch { return string.Empty; }
    }
}
