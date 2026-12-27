using SbPlus.Core.Model;

namespace SbPlus.Core.Electrical;

public enum CircuitKind { Circuit, Spare, Space }

/// <summary>One circuit (or spare/space) on a panel, as read from the model.</summary>
public sealed record CircuitRecord
{
    public required long Id { get; init; }
    public CircuitKind Kind { get; init; } = CircuitKind.Circuit;

    /// <summary>Label for a spare or space, which has no connected element to name it.</summary>
    public string? Label { get; init; }

    public IReadOnlyList<long> ElementIds { get; init; } = [];
    public Dictionary<string, object?>? Metadata { get; init; }
}

/// <summary>An element connected to a circuit, as read from the model.</summary>
public sealed record ElectricalElement(
    NodeKind Kind, string? Name, string? Category, Dictionary<string, object?>? Metadata = null);

/// <summary>
/// Builds the distribution graph below a panel from circuit membership. Each circuit
/// connects its panel directly to every element on it: membership says nothing about the
/// order of the loads, so none is implied. An element fed by several circuits keeps one
/// incoming edge per circuit, which is what makes a second feed visible.
/// </summary>
public static class ElectricalGraphAssembler
{
    public static string NodeId(long elementId) => $"elem_{elementId}";

    /// <param name="describe">Reads an element, or returns null when it no longer exists.</param>
    public static void Assemble(
        SystemGraphBuilder builder,
        long rootPanelId,
        IReadOnlyDictionary<long, List<CircuitRecord>> circuitsByPanel,
        Func<long, ElectricalElement?> describe)
    {
        var known = new Dictionary<long, bool>();
        if (!TryAddElement(rootPanelId))
            return;

        builder.SetRootNodeId(NodeId(rootPanelId));

        var pending = new Queue<long>();
        pending.Enqueue(rootPanelId);

        while (pending.TryDequeue(out var panelId))
        {
            foreach (var circuit in circuitsByPanel[panelId])
            {
                builder.AddSystemId(circuit.Id);

                if (circuit.Kind != CircuitKind.Circuit)
                {
                    AddUnusedWay(builder, panelId, circuit);
                    continue;
                }

                foreach (var elementId in circuit.ElementIds.Distinct())
                {
                    if (elementId == panelId) continue;

                    var isNew = !known.ContainsKey(elementId);
                    if (!TryAddElement(elementId)) continue;

                    builder.AddEdge(NodeId(panelId), NodeId(elementId), EdgeKind.Modeled, null, circuit.Metadata);

                    if (isNew && circuitsByPanel.ContainsKey(elementId))
                        pending.Enqueue(elementId);
                }
            }
        }

        bool TryAddElement(long id)
        {
            if (known.TryGetValue(id, out var exists)) return exists;

            var element = describe(id);
            known[id] = element is not null;
            if (element is null) return false;

            var isPanel = circuitsByPanel.ContainsKey(id);
            builder.AddNode(NodeId(id), id, isPanel ? NodeKind.Panel : element.Kind,
                element.Name, element.Category, element.Metadata);
            return true;
        }
    }

    private static void AddUnusedWay(SystemGraphBuilder builder, long panelId, CircuitRecord circuit)
    {
        var id = $"circuit_{circuit.Id}";
        var metadata = circuit.Metadata is null
            ? new Dictionary<string, object?>()
            : new Dictionary<string, object?>(circuit.Metadata);
        metadata[OneLineView.CircuitKindKey] = circuit.Kind.ToString();

        builder.AddNode(id, circuit.Id, NodeKind.CircuitSummary,
            circuit.Label ?? circuit.Kind.ToString(), null, metadata);
        builder.AddEdge(NodeId(panelId), id, EdgeKind.Modeled, null, metadata);
    }
}
