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

    public MedicationsController(IAmtService amt, IMedicationSettingsStore settings)
    {
        _amt = amt;
        _settings = settings;
    }

    [HttpGet("settings")]
    public IActionResult GetSettings() =>
        Ok(new
        {
            commonMedications = _settings.GetCommonMedications(),
            classOrder = _settings.GetClassOrder(),
        });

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
