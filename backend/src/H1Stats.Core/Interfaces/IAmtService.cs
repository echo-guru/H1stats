using H1Stats.Core.Models;

namespace H1Stats.Core.Interfaces;

/// <summary>Search and detail lookup over the Australian Medicines Terminology.</summary>
public interface IAmtService
{
    Task<AmtStatus> GetStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Search by free text (or SCTID). With no <paramref name="type"/>, returns a short list per concept type;
    /// with a type, returns that type only, paged by <paramref name="offset"/>/<paramref name="limit"/>.
    /// </summary>
    Task<AmtSearchResult> SearchAsync(
        string query, string? type, int offset, int limit, CancellationToken ct = default);

    /// <summary>
    /// Concept detail, or null when the code is not an AMT medicine concept.
    /// <paramref name="typeHint"/> (a known type from a prior search) skips type detection, which is several
    /// server round trips; it is ignored if unrecognised.
    /// </summary>
    Task<AmtConceptDetail?> GetDetailAsync(string code, string? typeHint = null, CancellationToken ct = default);
}
