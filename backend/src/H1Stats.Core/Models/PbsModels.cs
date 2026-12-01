namespace H1Stats.Core.Models;

/// <summary>One level of the ATC hierarchy, e.g. "C07" / "Beta blocking agents".</summary>
public record PbsAtcLevel(string Code, string Description);

/// <summary>
/// An ATC (Anatomical Therapeutic Chemical) classification. <paramref name="Path"/> runs from the top level
/// (anatomical group) down to the code itself.
/// </summary>
public record PbsAtc(string Code, string Description, IReadOnlyList<PbsAtcLevel> Path);

/// <summary>
/// A PBS-subsidised use. This is the PBS restriction (subsidy criteria), not the full TGA-approved indication.
/// </summary>
public record PbsIndication(string Condition, string? Qualifier, string Authority, string? Text, int Items);

public record PbsStatus(
    bool KeyConfigured,
    bool DataLoaded,
    bool Importing,
    string? Schedule,
    DateTime? ImportedUtc,
    string? Progress,
    string? Error);

public record PbsInfo(
    PbsStatus Status,
    bool Listed,
    int ItemCount,
    IReadOnlyList<PbsAtc> Atc,
    IReadOnlyList<string> Benefits,
    IReadOnlyList<PbsIndication> Indications);
