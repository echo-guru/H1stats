using H1Stats.Core.Interfaces;
using H1Stats.Core.Models;
using Microsoft.AspNetCore.Mvc;

namespace H1Stats.Api.Controllers;

/// <summary>Australian Medicines Terminology (AMT) lookup.</summary>
[ApiController]
[Route("api/medications")]
public class MedicationsController : ControllerBase
{
    private readonly IAmtService _amt;
    private readonly IMedicationSettingsStore _settings;
    private readonly IPbsService _pbs;

    public MedicationsController(IAmtService amt, IMedicationSettingsStore settings, IPbsService pbs)
    {
        _amt = amt;
        _settings = settings;
        _pbs = pbs;
    }

    [HttpGet("pbs/status")]
    public IActionResult GetPbsStatus() => Ok(_pbs.GetStatus());

    /// <summary>Starts a background download of the current PBS schedule (takes a while: the PBS API allows one request per 20 seconds).</summary>
    [HttpPost("pbs/refresh")]
    public IActionResult RefreshPbs()
    {
        var status = _pbs.GetStatus();
        if (!status.KeyConfigured)
            return BadRequest(new { message = "No PBS subscription key is configured. Set PBS_SUBSCRIPTION_KEY and restart the API." });
        if (status.Importing)
            return Accepted(new { message = "A PBS download is already running." });
        return _pbs.StartImport()
            ? Accepted(new { message = "PBS download started." })
            : Accepted(new { message = "A PBS download is already running." });
    }

    /// <summary>
    /// PBS (ATC class and PBS-subsidised uses) for an AMT concept. PBS maps MP, MPUU, MPP, TPUU and TPP, so the
    /// concept's own id and its related products are all tried.
    /// </summary>
    [HttpGet("{code}/pbs")]
    public async Task<IActionResult> GetPbs(string code, [FromQuery] string? type, CancellationToken ct)
    {
        try
        {
            var detail = await _amt.GetDetailAsync(code, type, ct);
            if (detail is null)
                return NotFound(new { message = "No AMT medicine concept found for that code." });

            // The parent medicine ("mp") is ingredient-level only: it feeds the ATC class but not the indications.
            var product = new List<string> { detail.Code };
            var ingredient = new List<string>();
            foreach (var group in detail.Related)
            {
                var target = group.Key == "mp" ? ingredient : product;
                target.AddRange(group.Items.Select(i => i.Code));
            }
            return Ok(_pbs.Lookup(product, ingredient));
        }
        catch (AmtUnavailableException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message });
        }
    }

    [HttpGet("settings")]
    public IActionResult GetSettings() =>
        Ok(new
        {
            commonMedications = _settings.GetCommonMedications(),
            classOrder = _settings.GetClassOrder(),
            frequencies = _settings.GetFrequencies(),
            timedClasses = _settings.GetTimedClasses(),
        });

    [HttpPut("settings/frequencies")]
    public IActionResult SaveFrequencies([FromBody] FrequenciesRequest? request)
    {
        try
        {
            var saved = _settings.SaveFrequencies(request?.Frequencies);
            return Ok(new { frequencies = saved });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPut("settings/timed-classes")]
    public IActionResult SaveTimedClasses([FromBody] TimedClassesRequest? request)
    {
        try
        {
            var saved = _settings.SaveTimedClasses(request?.TimedClasses);
            return Ok(new { timedClasses = saved });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPut("settings/class-order")]
    public IActionResult SaveClassOrder([FromBody] ClassOrderRequest? request)
    {
        try
        {
            var saved = _settings.SaveClassOrder(request?.ClassOrder);
            return Ok(new { classOrder = saved });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPut("settings")]
    public IActionResult SaveSettings([FromBody] CommonMedicationsRequest? request)
    {
        try
        {
            var saved = _settings.SaveCommonMedications(request?.CommonMedications);
            return Ok(new { commonMedications = saved });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus(CancellationToken ct) =>
        Ok(await _amt.GetStatusAsync(ct));

    /// <param name="q">Search text (at least 2 characters) or an AMT/SNOMED concept id.</param>
    /// <param name="type">mp, mpuu, mpp, tp, tpuu, tpp, ctpp, or omitted/all for a short list per type.</param>
    [HttpGet("search")]
    public async Task<IActionResult> Search(
        [FromQuery] string? q,
        [FromQuery] string? type,
        [FromQuery] int offset = 0,
        [FromQuery] int limit = 10,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
            return BadRequest(new { message = "Enter at least 2 characters to search." });
        if (q.Length > 200)
            return BadRequest(new { message = "Search text is too long." });

        try
        {
            return Ok(await _amt.SearchAsync(q, type, offset, limit, ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (AmtUnavailableException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message });
        }
    }

    /// <param name="type">Optional known type (from a search result); avoids server round trips to detect it.</param>
    [HttpGet("{code}")]
    public async Task<IActionResult> GetDetail(string code, [FromQuery] string? type, CancellationToken ct)
    {
        try
        {
            var detail = await _amt.GetDetailAsync(code, type, ct);
            return detail is null
                ? NotFound(new { message = "No AMT medicine concept found for that code." })
                : Ok(detail);
        }
        catch (AmtUnavailableException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { message = ex.Message });
        }
    }
}

public sealed class CommonMedicationsRequest
{
    public List<string>? CommonMedications { get; set; }
}

public sealed class ClassOrderRequest
{
    public List<string>? ClassOrder { get; set; }
}

public sealed class FrequenciesRequest
{
    public List<string>? Frequencies { get; set; }
}

public sealed class TimedClassesRequest
{
    public List<string>? TimedClasses { get; set; }
}
