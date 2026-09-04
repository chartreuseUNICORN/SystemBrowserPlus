namespace SbPlus.Core.Model;

public sealed record SystemInfo(
    long SystemId,
    string Name,
    string SystemTypeName,
    Discipline Discipline,
    string? Classification = null);
