namespace H1Stats.Core.Models;

/// <summary>
/// AMT concept types. Codes are lowercase and used in API query strings.
/// MP = medicinal product (ingredient level), MPUU = medicinal product unit of use (e.g. "Paracetamol 500 mg tablet"),
/// MPP = medicinal product pack, TP = trade product (brand), TPUU = trade product unit of use,
/// TPP = trade product pack, CTPP = containered trade product pack.
/// </summary>
public static class AmtConceptTypes
{
    public const string Mp = "mp";
    public const string Mpuu = "mpuu";
    public const string Mpp = "mpp";
    public const string Tp = "tp";
    public const string Tpuu = "tpuu";
    public const string Tpp = "tpp";
    public const string Ctpp = "ctpp";
}

public record AmtConceptSummary(string Code, string Display, string Type);

public record AmtSearchGroup(
    string Type,
    string Label,
    int Total,
    IReadOnlyList<AmtConceptSummary> Items);

public record AmtSearchResult(
    string Query,
    IReadOnlyList<AmtSearchGroup> Groups);

/// <summary>One active ingredient with its strength where AMT defines one (e.g. "500 mg" or "80 mg/mL").</summary>
public record AmtIngredient(string Name, string? Strength);

public record AmtRelatedGroup(
    string Key,
    string Label,
    string Type,
    int Total,
    IReadOnlyList<AmtConceptSummary> Items);

/// <summary>
/// A pharmacological class from AMT's "Has disposition" attribute. <paramref name="Label"/> is a friendly name
/// (e.g. "Beta blocker") where known; <paramref name="Term"/> is the SNOMED CT term it came from.
/// </summary>
public record AmtDrugClass(string Label, string Term);

public record AmtConceptDetail(
    string Code,
    string Display,
    string? FullySpecifiedName,
    string Type,
    string TypeLabel,
    bool Active,
    string? EffectiveTime,
    string? DoseForm,
    IReadOnlyList<AmtIngredient> Ingredients,
    IReadOnlyList<AmtRelatedGroup> Related,
    IReadOnlyList<AmtDrugClass> DrugClasses,
    string? Version);

public record AmtStatus(
    bool Online,
    string Message,
    string Server,
    string? Version,
    bool Authenticated);

/// <summary>Thrown when the terminology server cannot be reached or rejects the request.</summary>
public class AmtUnavailableException : Exception
{
    public AmtUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}
