using H1Stats.Core.Models;

namespace H1Stats.Core.Interfaces;

/// <summary>PBS schedule data (ATC classes and PBS indications), held locally and refreshed monthly.</summary>
public interface IPbsService
{
    PbsStatus GetStatus();

    /// <summary>
    /// PBS information for AMT concept ids (PBS maps MP, MPUU, MPP, TPUU and TPP).
    /// <paramref name="productCodes"/> select the PBS items used for indications and benefit type;
    /// <paramref name="ingredientCodes"/> (e.g. the parent medicine) are added when choosing the ATC class.
    /// </summary>
    PbsInfo Lookup(IEnumerable<string> productCodes, IEnumerable<string> ingredientCodes);

    /// <summary>Starts a background download of the current schedule. False if no key is set or one is already running.</summary>
    bool StartImport();

    /// <summary>Downloads the schedule if the local copy is missing or older than the current PBS schedule.</summary>
    Task EnsureCurrentAsync(CancellationToken ct);
}
