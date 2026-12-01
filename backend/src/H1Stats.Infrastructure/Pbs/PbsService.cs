using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using H1Stats.Core.Configuration;
using H1Stats.Core.Interfaces;
using H1Stats.Core.Models;
using Microsoft.Extensions.Logging;

namespace H1Stats.Infrastructure.Pbs;

/// <summary>
/// PBS schedule data held locally. The Department of Health PBS API is rate limited (one request per 20 seconds
/// for everyone), so the tables we need are downloaded once per monthly schedule in the background, condensed into
/// a single JSON file and served from memory. Lookups never call the PBS API.
/// </summary>
public sealed class PbsService : IPbsService
{
    private sealed record Schedule(string Code, string? EffectiveDate);

    private sealed record Page(List<Row> Rows, int? Total);

    /// <summary>Largest page the API accepts (verified against the live API).</summary>
    private const int PageLimit = 5000;

    private sealed record IndicationAccumulator(string Condition, string? Qualifier, string Authority, string? Text, int Items);

    private sealed class PbsImportException : Exception
    {
        public PbsImportException(string message, Exception? inner = null) : base(message, inner) { }
    }

    private const int MaxPages = 600;
    private const int MaxRestrictionTextLength = 2000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly Regex TagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex SpaceRegex = new(@"\s+", RegexOptions.Compiled);

    private static readonly Dictionary<string, (string Label, int Order)> Benefits = new(StringComparer.OrdinalIgnoreCase)
    {
        ["U"] = ("Unrestricted", 0),
        ["R"] = ("Restricted benefit", 1),
        ["S"] = ("Authority required (streamlined)", 2),
        ["A"] = ("Authority required", 3),
    };

    private readonly Func<HttpClient> _httpFactory;
    private readonly PbsSettings _settings;
    private readonly string _dataPath;
    private readonly string _stagingDir;
    private readonly ILogger<PbsService> _log;

    private readonly object _gate = new();
    private PbsDataset? _data;
    private bool _loaded;
    private bool _importing;
    private string? _progress;
    private string? _lastError;
    private DateTime _notBeforeUtc = DateTime.MinValue;

    // Some deployments of the API may reject optional query parameters; step down until the request is accepted.
    // 0 = fields + schedule filter, 1 = schedule filter only, 2 = paging only.
    private int _paramMode;

    public PbsService(Func<HttpClient> httpFactory, PbsSettings settings, string dataPath, ILogger<PbsService> log)
    {
        _httpFactory = httpFactory;
        _settings = settings;
        _dataPath = dataPath;
        _stagingDir = Path.Combine(Path.GetDirectoryName(dataPath) ?? ".", "pbs-staging");
        _log = log;
    }

    // ---------- status & lookup ----------

    public PbsStatus GetStatus()
    {
        var data = LoadData();
        lock (_gate)
        {
            return new PbsStatus(
                _settings.IsConfigured,
                data is not null,
                _importing,
                data?.EffectiveDate ?? data?.ScheduleCode,
                data?.ImportedUtc,
                _importing ? _progress : null,
                _lastError);
        }
    }

    public PbsInfo Lookup(IEnumerable<string> productCodes, IEnumerable<string> ingredientCodes)
    {
        var status = GetStatus();
        var data = LoadData();
        if (data is null)
            return new PbsInfo(status, false, 0, [], [], []);

        // Indications and benefit type are specific to the product (and its packs and brands); the ATC class
        // is a property of the ingredient, so it can also come from the ingredient's other PBS listings.
        var productItems = ResolveItems(data, productCodes);
        var ingredientItems = ResolveItems(data, ingredientCodes);
        ingredientItems.UnionWith(productItems);
        if (ingredientItems.Count == 0)
            return new PbsInfo(status, false, 0, [], [], []);

        var atcWeight = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var pbsCode in ingredientItems)
        {
            if (!data.Items.TryGetValue(pbsCode, out var item)) continue;
            foreach (var link in item.Atc)
                atcWeight[link.Code] = atcWeight.GetValueOrDefault(link.Code) + (link.Pct > 0 ? link.Pct : 100);
        }

        var benefitSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var indications = new Dictionary<string, IndicationAccumulator>(StringComparer.Ordinal);

        foreach (var pbsCode in productItems)
        {
            if (!data.Items.TryGetValue(pbsCode, out var item)) continue;

            var benefit = item.Benefit ?? "";
            if (benefit.Length > 0) benefitSet.Add(benefit);
            var authority = Benefits.TryGetValue(benefit, out var b) ? b.Label : "PBS listed";

            foreach (var resCode in item.Res)
            {
                if (!data.Restrictions.TryGetValue(resCode, out var res) || string.IsNullOrWhiteSpace(res.Condition))
                    continue;
                var key = $"{res.Condition}|{res.Qualifier}|{authority}";
                indications[key] = indications.TryGetValue(key, out var existing)
                    ? existing with { Items = existing.Items + 1 }
                    : new IndicationAccumulator(res.Condition, res.Qualifier, authority, res.Text, 1);
            }
        }
        var atc = atcWeight
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(5)
            .Select(kv => BuildAtc(data, kv.Key))
            .ToList();

        var benefits = benefitSet
            .Select(code => Benefits.TryGetValue(code, out var info) ? info : (Label: code, Order: 99))
            .OrderBy(x => x.Order)
            .Select(x => x.Label)
            .Distinct()
            .ToList();

        var indicationList = indications.Values
            .OrderByDescending(i => i.Items)
            .ThenBy(i => i.Condition, StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .Select(i => new PbsIndication(i.Condition, i.Qualifier, i.Authority, i.Text, i.Items))
            .ToList();

        return new PbsInfo(status, productItems.Count > 0, productItems.Count, atc, benefits, indicationList);
    }

    private static HashSet<string> ResolveItems(PbsDataset data, IEnumerable<string> amtCodes)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in amtCodes.Distinct())
        {
            if (data.AmtToItems.TryGetValue(code, out var items))
                foreach (var item in items) result.Add(item);
        }
        return result;
    }

    /// <summary>ATC codes are hierarchical by prefix length: 1, 3, 4, 5 and 7 characters.</summary>
    private static PbsAtc BuildAtc(PbsDataset data, string code)
    {
        var path = new List<PbsAtcLevel>();
        foreach (var length in new[] { 1, 3, 4, 5, 7 })
        {
            if (code.Length < length) break;
            var prefix = code[..length];
            if (data.Atc.TryGetValue(prefix, out var description))
                path.Add(new PbsAtcLevel(prefix, description));
        }
        var self = data.Atc.GetValueOrDefault(code) ?? code;
        return new PbsAtc(code, self, path);
    }

    // ---------- scheduling ----------

    public bool StartImport()
    {
        if (!_settings.IsConfigured) return false;
        if (!TryBeginImport()) return false;

        _ = Task.Run(async () =>
        {
            try
            {
                var schedule = await GetLatestScheduleAsync(CancellationToken.None);
                await BuildAsync(schedule, CancellationToken.None);
            }
            catch (Exception ex)
            {
                RecordFailure(ex);
            }
            finally
            {
                EndImport();
            }
        });
        return true;
    }

    public async Task EnsureCurrentAsync(CancellationToken ct)
    {
        if (!_settings.IsConfigured) return;
        if (!TryBeginImport()) return;

        try
        {
            var schedule = await GetLatestScheduleAsync(ct);
            var current = LoadData();
            if (current is not null && current.ScheduleCode == schedule.Code)
            {
                _lastError = null;
                return;
            }
            await BuildAsync(schedule, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            RecordFailure(ex);
        }
        finally
        {
            EndImport();
        }
    }

    private bool TryBeginImport()
    {
        lock (_gate)
        {
            if (_importing) return false;
            _importing = true;
            _progress = "Checking the PBS schedule";
            return true;
        }
    }

    private void EndImport()
    {
        lock (_gate)
        {
            _importing = false;
            _progress = null;
        }
    }

    private void RecordFailure(Exception ex)
    {
        _log.LogWarning(ex, "PBS import failed");
        lock (_gate) _lastError = ex.Message;
    }

    private void Progress(string message)
    {
        lock (_gate) _progress = message;
    }

    // ---------- download ----------

    private async Task<Schedule> GetLatestScheduleAsync(CancellationToken ct)
    {
        // The schedules table has one row per revision of each month's schedule (about 13 months in the API).
        var page = await GetRowsAsync("schedules", null, null, 1, ct, paged: true);
        var rows = page.Rows;
        if (rows.Count == 0)
            throw new PbsImportException("The PBS API returned no schedules.");

        // Latest effective schedule wins; within a month the highest revision is the current one.
        Schedule? best = null;
        DateTime? bestDate = null;
        long bestRevision = -1;
        var today = DateTime.UtcNow.Date.AddDays(1);
        foreach (var row in rows)
        {
            if (!row.TryGetValue("schedule_code", out var code) || string.IsNullOrWhiteSpace(code)) continue;
            row.TryGetValue("effective_date", out var effective);
            row.TryGetValue("revision_number", out var revisionText);
            DateTime? date = DateTime.TryParse(effective, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
            if (date is null || date > today) continue; // not yet effective
            long revision = long.TryParse(revisionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : 0;
            if (best is null || date > bestDate || (date == bestDate && revision > bestRevision))
            {
                best = new Schedule(code!, effective);
                bestDate = date;
                bestRevision = revision;
            }
        }
        return best ?? throw new PbsImportException("The PBS API did not return a usable schedule code.");
    }

    private async Task BuildAsync(Schedule schedule, CancellationToken ct)
    {
        var amtItems = await FetchTableAsync(schedule, "amt-items", ["li_item_id", "amt_code"], ct);
        var items = await FetchTableAsync(schedule, "items", ["li_item_id", "pbs_code", "benefit_type_code"], ct);
        var itemAtc = await FetchTableAsync(schedule, "item-atc-relationships", ["pbs_code", "atc_code", "atc_priority_pct"], ct);
        var atcCodes = await FetchTableAsync(schedule, "atc-codes", ["atc_code", "atc_description"], ct);
        var itemRes = await FetchTableAsync(schedule, "item-restriction-relationships", ["pbs_code", "res_code", "benefit_type_code"], ct);
        var restrictions = await FetchTableAsync(schedule, "restrictions", ["res_code", "li_html_text"], ct);
        var resTexts = await FetchTableAsync(schedule, "restriction-prescribing-text-relationships",
            ["res_code", "prescribing_text_id", "pt_position"], ct);
        var indications = await FetchTableAsync(schedule, "indications",
            ["indication_prescribing_txt_id", "condition", "episodicity", "severity"], ct);

        Progress("Building the local PBS index");
        var dataset = await Task.Run(() => BuildDataset(schedule, amtItems, items, itemAtc, atcCodes, itemRes, restrictions, resTexts, indications), ct);

        Directory.CreateDirectory(Path.GetDirectoryName(_dataPath)!);
        var temp = _dataPath + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(dataset, JsonOptions), ct);
        File.Move(temp, _dataPath, overwrite: true);

        lock (_gate)
        {
            _data = dataset;
            _loaded = true;
            _lastError = null;
        }
        try { Directory.Delete(_stagingDir, recursive: true); } catch { /* staging is only a cache */ }
        _log.LogInformation("PBS schedule {Schedule} imported: {Amt} AMT codes, {Items} items",
            schedule.Code, dataset.AmtToItems.Count, dataset.Items.Count);
    }

    private static PbsDataset BuildDataset(
        Schedule schedule,
        List<Row> amtItems, List<Row> items, List<Row> itemAtc, List<Row> atcCodes,
        List<Row> itemRes, List<Row> restrictions, List<Row> resTexts, List<Row> indications)
    {
        var data = new PbsDataset
        {
            ScheduleCode = schedule.Code,
            EffectiveDate = schedule.EffectiveDate,
            ImportedUtc = DateTime.UtcNow,
        };

        // pbs_code -> item record; li_item_id -> pbs_code
        var liToPbs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in items)
        {
            var pbs = Get(row, "pbs_code");
            if (pbs is null) continue;
            if (Get(row, "li_item_id") is { } li) liToPbs[li] = pbs;
            if (!data.Items.TryGetValue(pbs, out var rec))
                data.Items[pbs] = rec = new PbsItemRecord();
            rec.Benefit ??= Get(row, "benefit_type_code");
        }

        foreach (var row in amtItems)
        {
            var amt = Get(row, "amt_code");
            var li = Get(row, "li_item_id");
            if (amt is null || li is null || !liToPbs.TryGetValue(li, out var pbs)) continue;
            if (!data.AmtToItems.TryGetValue(amt, out var list))
                data.AmtToItems[amt] = list = [];
            if (!list.Contains(pbs)) list.Add(pbs);
        }

        foreach (var row in atcCodes)
        {
            if (Get(row, "atc_code") is { } code)
                data.Atc[code] = Get(row, "atc_description") ?? code;
        }

        foreach (var row in itemAtc)
        {
            var pbs = Get(row, "pbs_code");
            var atc = Get(row, "atc_code");
            if (pbs is null || atc is null || !data.Items.TryGetValue(pbs, out var rec)) continue;
            if (rec.Atc.Any(a => a.Code == atc)) continue;
            double.TryParse(Get(row, "atc_priority_pct"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pct);
            rec.Atc.Add(new PbsAtcLink { Code = atc, Pct = pct });
        }

        var usedRes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in itemRes)
        {
            var pbs = Get(row, "pbs_code");
            var res = Get(row, "res_code");
            // Restrictions end in R; notes (N) and cautions (C) are not indications.
            if (pbs is null || res is null || !res.EndsWith('R') || !data.Items.TryGetValue(pbs, out var rec)) continue;
            rec.Benefit ??= Get(row, "benefit_type_code");
            if (!rec.Res.Contains(res)) rec.Res.Add(res);
            usedRes.Add(res);
        }

        var indicationById = new Dictionary<string, (string Condition, string? Qualifier)>(StringComparer.Ordinal);
        foreach (var row in indications)
        {
            var id = Get(row, "indication_prescribing_txt_id");
            var condition = Get(row, "condition");
            if (id is null || condition is null) continue;
            var qualifier = string.Join(", ",
                new[] { Get(row, "severity"), Get(row, "episodicity") }.Where(s => !string.IsNullOrWhiteSpace(s)));
            indicationById[id] = (condition, qualifier.Length == 0 ? null : qualifier);
        }

        var textByRes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in restrictions)
        {
            var res = Get(row, "res_code");
            if (res is null || !usedRes.Contains(res)) continue;
            var text = PlainText(Get(row, "li_html_text"));
            if (text.Length > 0) textByRes[res] = text;
        }

        var indicationByRes = new Dictionary<string, (int Position, string Condition, string? Qualifier)>(StringComparer.Ordinal);
        foreach (var row in resTexts)
        {
            var res = Get(row, "res_code");
            var id = Get(row, "prescribing_text_id");
            if (res is null || id is null || !usedRes.Contains(res) || !indicationById.TryGetValue(id, out var ind)) continue;
            int.TryParse(Get(row, "pt_position"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var position);
            if (!indicationByRes.TryGetValue(res, out var current) || position < current.Position)
                indicationByRes[res] = (position, ind.Condition, ind.Qualifier);
        }

        foreach (var res in usedRes)
        {
            textByRes.TryGetValue(res, out var text);
            if (indicationByRes.TryGetValue(res, out var ind))
            {
                data.Restrictions[res] = new PbsRestrictionRecord { Condition = ind.Condition, Qualifier = ind.Qualifier, Text = text };
            }
            else if (text is not null)
            {
                // No structured indication: fall back to the first sentence of the restriction text.
                var end = text.IndexOf(". ", StringComparison.Ordinal);
                var first = end > 0 && end < 160 ? text[..end] : text.Length > 160 ? text[..160] + "…" : text;
                data.Restrictions[res] = new PbsRestrictionRecord { Condition = first, Text = text };
            }
        }

        return data;
    }

    private static string? Get(Row row, string key) =>
        row.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    private static string PlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var text = WebUtility.HtmlDecode(TagRegex.Replace(html, " "));
        text = SpaceRegex.Replace(text, " ").Trim();
        return text.Length > MaxRestrictionTextLength ? text[..MaxRestrictionTextLength] + "…" : text;
    }

    // ---------- HTTP ----------

    private async Task<List<Row>> FetchTableAsync(Schedule schedule, string table, string[] fields, CancellationToken ct)
    {
        var stagePath = Path.Combine(_stagingDir, $"{schedule.Code}-{table}.json");
        if (File.Exists(stagePath))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<List<Row>>(await File.ReadAllTextAsync(stagePath, ct));
                if (cached is not null)
                {
                    Progress($"Using downloaded {table}");
                    return cached;
                }
            }
            catch (JsonException)
            {
                // Corrupt staging file: download again.
            }
        }

        var all = new List<Row>();
        string? previousSignature = null;
        for (var page = 1; page <= MaxPages; page++)
        {
            Progress($"Downloading {table} (page {page}, {all.Count:N0} rows)");
            var result = await GetRowsAsync(table, schedule.Code, fields, page, ct, paged: true);
            var rows = result.Rows;
            if (rows.Count == 0) break;

            // A server that ignores the page parameter would repeat page 1 forever.
            var signature = JsonSerializer.Serialize(rows[0]);
            if (signature == previousSignature) break;
            previousSignature = signature;

            foreach (var row in rows)
            {
                if (row.TryGetValue("schedule_code", out var sc) && !string.IsNullOrWhiteSpace(sc) && sc != schedule.Code)
                    continue;
                all.Add(row);
            }

            // Stop on the reported total when the API gives one; otherwise on a short page.
            if (result.Total is int total ? all.Count >= total : rows.Count < PageLimit) break;
        }

        Directory.CreateDirectory(_stagingDir);
        await File.WriteAllTextAsync(stagePath, JsonSerializer.Serialize(all, JsonOptions), ct);
        return all;
    }

    private async Task<Page> GetRowsAsync(
        string table, string? schedule, string[]? fields, int page, CancellationToken ct, bool paged)
    {
        const int maxAttempts = 6;
        for (var attempt = 1; ; attempt++)
        {
            var url = BuildUrl(table, schedule, fields, page, paged);
            await ThrottleAsync(ct);

            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("Subscription-Key", _settings.SubscriptionKey);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                response = await _httpFactory().SendAsync(request, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                if (attempt >= maxAttempts)
                    throw new PbsImportException($"Could not reach the PBS API: {ex.Message}", ex);
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                continue;
            }

            using (response)
            {
                var status = response.StatusCode;
                NoteRateLimit(response);
                if (status == HttpStatusCode.TooManyRequests || status == HttpStatusCode.ServiceUnavailable)
                {
                    if (attempt >= maxAttempts)
                        throw new PbsImportException($"The PBS API is busy (HTTP {(int)status}). It will be retried later.");
                    // Wait for the window the API reports (or 20 seconds if it reports nothing), then try again.
                    var fallback = DateTime.UtcNow.AddSeconds(20);
                    lock (_gate) if (fallback > _notBeforeUtc) _notBeforeUtc = fallback;
                    _log.LogInformation("PBS API busy for {Table} (HTTP {Status}); waiting for the rate-limit window", table, (int)status);
                    continue;
                }
                if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    throw new PbsImportException(
                        $"The PBS API rejected the subscription key (HTTP {(int)status}). Check PBS_SUBSCRIPTION_KEY.");
                if (status is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity
                    && paged && _paramMode < 2 && attempt < maxAttempts)
                {
                    _paramMode++;
                    _log.LogWarning("PBS API rejected {Table} request (HTTP {Status}); retrying with fewer query parameters (mode {Mode})",
                        table, (int)status, _paramMode);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new PbsImportException($"The PBS API returned HTTP {(int)status} for {table}.");

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var rows = ExtractRows(doc.RootElement, out var total);
                return new Page(rows, total);
            }
        }
    }

    private string BuildUrl(string table, string? schedule, string[]? fields, int page, bool paged)
    {
        var sb = new StringBuilder(_settings.BaseUrl.TrimEnd('/')).Append('/').Append(table);
        var query = new List<string>();
        if (paged)
        {
            query.Add($"page={page}");
            query.Add($"limit={PageLimit}");
            if (schedule is not null && _paramMode <= 1)
                query.Add($"schedule_code={Uri.EscapeDataString(schedule)}");
            if (fields is { Length: > 0 } && _paramMode == 0)
                query.Add("fields=" + string.Join(",", fields.Append("schedule_code")));
        }
        if (query.Count > 0) sb.Append('?').Append(string.Join("&", query));
        return sb.ToString();
    }

    /// <summary>
    /// The API reports its limit on every response (X-Rate-Limit-Limit / -Remaining / -Reset, where Reset is seconds
    /// until the window renews). When the window is used up, the next request waits for the reset.
    /// </summary>
    private void NoteRateLimit(HttpResponseMessage response)
    {
        var remaining = HeaderInt(response, "X-Rate-Limit-Remaining");
        if (remaining is null) return;
        if (remaining <= 0)
        {
            var reset = HeaderInt(response, "X-Rate-Limit-Reset") ?? 20;
            var until = DateTime.UtcNow.AddSeconds(Math.Clamp(reset, 1, 120) + 1);
            lock (_gate)
                if (until > _notBeforeUtc) _notBeforeUtc = until;
        }
    }

    private static int? HeaderInt(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values)
        && int.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : null;

    private async Task ThrottleAsync(CancellationToken ct)
    {
        DateTime notBefore;
        lock (_gate) notBefore = _notBeforeUtc;
        var wait = notBefore - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, ct);
    }

    /// <summary>
    /// The response is expected to be an array or an object wrapping an array (commonly "data"); property names
    /// are matched case-insensitively and values are flattened to strings.
    /// </summary>
    private static List<Row> ExtractRows(JsonElement root, out int? total)
    {
        total = null;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("_meta", out var meta)
            && meta.ValueKind == JsonValueKind.Object
            && meta.TryGetProperty("total_records", out var totalElement)
            && totalElement.ValueKind == JsonValueKind.Number
            && totalElement.TryGetInt32(out var t))
            total = t;

        JsonElement array = default;
        if (root.ValueKind == JsonValueKind.Array)
        {
            array = root;
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var preferred in new[] { "data", "results", "items" })
            {
                foreach (var p in root.EnumerateObject())
                {
                    if (string.Equals(p.Name, preferred, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Array)
                    {
                        array = p.Value;
                        break;
                    }
                }
                if (array.ValueKind == JsonValueKind.Array) break;
            }
            if (array.ValueKind != JsonValueKind.Array)
                foreach (var p in root.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.Array) { array = p.Value; break; }
        }

        var rows = new List<Row>();
        if (array.ValueKind != JsonValueKind.Array) return rows;
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;
            var row = new Row();
            foreach (var p in element.EnumerateObject())
            {
                row[p.Name] = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number => p.Value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => null,
                };
            }
            rows.Add(row);
        }
        return rows;
    }

    // ---------- local copy ----------

    private PbsDataset? LoadData()
    {
        lock (_gate)
        {
            if (_loaded) return _data;
            _loaded = true;
            if (!File.Exists(_dataPath)) return null;
            try
            {
                _data = JsonSerializer.Deserialize<PbsDataset>(File.ReadAllText(_dataPath), JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                _log.LogWarning(ex, "Could not read the local PBS data file; it will be downloaded again");
            }
            return _data;
        }
    }
}

/// <summary>A downloaded table row; keys are case-insensitive column names.</summary>
internal sealed class Row : Dictionary<string, string?>
{
    public Row() : base(StringComparer.OrdinalIgnoreCase) { }
    public Row(IEqualityComparer<string> comparer) : base(comparer) { }
}

internal sealed class PbsDataset
{
    public string ScheduleCode { get; set; } = "";
    public string? EffectiveDate { get; set; }
    public DateTime ImportedUtc { get; set; }
    public Dictionary<string, string> Atc { get; set; } = new();
    public Dictionary<string, List<string>> AmtToItems { get; set; } = new();
    public Dictionary<string, PbsItemRecord> Items { get; set; } = new();
    public Dictionary<string, PbsRestrictionRecord> Restrictions { get; set; } = new();
}

internal sealed class PbsItemRecord
{
    public string? Benefit { get; set; }
    public List<PbsAtcLink> Atc { get; set; } = [];
    public List<string> Res { get; set; } = [];
}

internal sealed class PbsAtcLink
{
    public string Code { get; set; } = "";
    public double Pct { get; set; }
}

internal sealed class PbsRestrictionRecord
{
    public string Condition { get; set; } = "";
    public string? Qualifier { get; set; }
    public string? Text { get; set; }
}
