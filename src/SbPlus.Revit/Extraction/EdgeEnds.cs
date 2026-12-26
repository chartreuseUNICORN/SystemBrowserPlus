using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// The two connectors an edge is about to be recorded with, plus the system that edge belongs
/// to. Carried through the BFS queue so the connector pair discovered while enumerating a
/// neighbour survives until the edge is actually added, one dequeue later.
/// <see cref="Source"/> always describes the element the edge leaves, <see cref="Target"/> the
/// element it arrives at; either is null when the traversal genuinely does not know it.
/// </summary>
internal sealed record EdgeEnds(
    EdgeEndpoint? Source,
    EdgeEndpoint? Target,
    long? SystemId,
    string? Classification);
