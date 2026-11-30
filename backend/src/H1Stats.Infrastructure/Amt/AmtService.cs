using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using H1Stats.Core.Configuration;
using H1Stats.Core.Interfaces;
using H1Stats.Core.Models;
using Microsoft.Extensions.Options;

namespace H1Stats.Infrastructure.Amt;

/// <summary>
/// AMT lookup over a FHIR terminology server (Ontoserver). AMT concept types are SNOMED CT-AU reference sets,
/// searched with ValueSet/$expand using ECL; detail comes from CodeSystem/$lookup.
/// </summary>
public sealed class AmtService : IAmtService
{
    private sealed record TypeInfo(string Type, string Label, string RefsetId);

    // Display order for grouped results. Refset ids are the AMT reference sets in SNOMED CT-AU.
    private static readonly TypeInfo[] Types =
    [
        new(AmtConceptTypes.Mp, "Medicines (ingredient level)", "929360061000036106"),
        new(AmtConceptTypes.Mpuu, "Generic products (unit of use)", "929360071000036103"),
        new(AmtConceptTypes.Tp, "Brands", "929360021000036102"),
        new(AmtConceptTypes.Tpuu, "Branded products (unit of use)", "929360031000036100"),
        new(AmtConceptTypes.Mpp, "Generic packs", "929360081000036101"),
        new(AmtConceptTypes.Tpp, "Branded packs", "929360041000036105"),
        new(AmtConceptTypes.Ctpp, "Branded packs (containered)", "929360051000036108"),
    ];

    private static readonly Dictionary<string, TypeInfo> TypeByCode =
        Types.ToDictionary(t => t.Type, StringComparer.OrdinalIgnoreCase);

    private static readonly Regex SctIdRegex = new(@"^\d{6,18}$", RegexOptions.Compiled);
    private static readonly Regex CodeNameRegex = new(@"\d+\|([^|]+)\|", RegexOptions.Compiled);
    private static readonly Regex NumeratorRegex = new(@"Has numerator units\|=\d+\|([^|]+)\|", RegexOptions.Compiled);
    private static readonly Regex DenominatorRegex = new(@"Has denominator units\|=\d+\|([^|]+)\|", RegexOptions.Compiled);
    private static readonly Regex DispositionRegex = new(@"726542003\|Has disposition\|=\d+\|([^|]+)\|", RegexOptions.Compiled);

    // SNOMED attribute ids used in AMT normal forms.
    private const string AttrBasisOfStrength = "732943007";
    private const string AttrActiveIngredient = "127489000";
    private const string AttrQuantityValue = "999000041000168106";
    private const string AttrQuantityUnit = "999000051000168108";
    private const string AttrConcentrationValue = "999000021000168100";
    private const string AttrConcentrationUnit = "999000031000168102";
    private const string AttrContainsUnit = "774160008";
    private const string AttrProductName = "774158006";
    private const string FsnUseCode = "900000000000003001";

    // Process-wide caches: concept types/displays never change within a terminology release.
    private static readonly ConcurrentDictionary<string, string> DisplayCache = new();
    private static readonly ConcurrentDictionary<string, string> TypeCache = new();
    private sealed record CachedResponse(string Json, DateTime ExpiresUtc);

    private const int MaxRetries = 4;
    private const int MaxCachedResponses = 2000;
    private static readonly TimeSpan ResponseCacheTtl = TimeSpan.FromHours(6);
    private static readonly ConcurrentDictionary<string, CachedResponse> ResponseCache = new();
    private static readonly SemaphoreSlim RequestGate = new(3, 3);
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static string? _token;
    private static DateTime _tokenExpiresUtc = DateTime.MinValue;
    private static AmtStatus? _statusCache;
    private static DateTime _statusCachedUtc = DateTime.MinValue;

    private readonly HttpClient _http;
    private readonly AmtSettings _settings;

    public AmtService(HttpClient http, IOptions<AmtSettings> settings)
    {
        _http = http;
        _settings = settings.Value;
    }

    public async Task<AmtStatus> GetStatusAsync(CancellationToken ct = default)
    {
        if (_statusCache is { Online: true } cached && DateTime.UtcNow - _statusCachedUtc < TimeSpan.FromMinutes(5))
            return cached;

        AmtStatus status;
        try
        {
            // Paracetamol (MP) is a stable concept; its lookup also reports the loaded release.
            using var doc = await LookupAsync("90332006", "inactive", ct);
            var version = doc?.RootElement.TryGetProperty("parameter", out var ps) == true
                ? ps.EnumerateArray().Where(p => Name(p) == "version").Select(p => Str(p, "valueString")).FirstOrDefault()
                : null;
            status = new AmtStatus(
                true,
                "AMT terminology server is online.",
                _settings.BaseUrl,
                ReleaseFromVersion(version),
                _settings.UsesAuthentication);
        }
        catch (AmtUnavailableException ex)
        {
            status = new AmtStatus(false, ex.Message, _settings.BaseUrl, null, _settings.UsesAuthentication);
        }

        _statusCache = status;
        _statusCachedUtc = DateTime.UtcNow;
        return status;
    }

    public async Task<AmtSearchResult> SearchAsync(
        string query, string? type, int offset, int limit, CancellationToken ct = default)
    {
        query = (query ?? "").Trim();
        if (query.Length < 2)
            return new AmtSearchResult(query, []);

        offset = Math.Max(0, offset);

        // Pasting an SCTID jumps straight to that concept.
        if (SctIdRegex.IsMatch(query))
        {
            var found = await ResolveSummaryAsync(query, ct);
            if (found is null)
                return new AmtSearchResult(query, []);
            var info = TypeByCode[found.Type];
            return new AmtSearchResult(query, [new AmtSearchGroup(info.Type, info.Label, 1, [found])]);
        }

        if (!string.IsNullOrWhiteSpace(type) && !string.Equals(type, "all", StringComparison.OrdinalIgnoreCase))
        {
            if (!TypeByCode.TryGetValue(type.Trim(), out var info))
                throw new ArgumentException($"Unknown medicine type '{type}'.");
            var group = await SearchTypeAsync(info, query, offset, Math.Clamp(limit, 1, 200), ct);
            return new AmtSearchResult(query, [group]);
        }

        var perGroup = Math.Clamp(limit, 1, 25);
        var groups = await Task.WhenAll(Types.Select(t => SearchTypeAsync(t, query, 0, perGroup, ct)));
        return new AmtSearchResult(query, groups.Where(g => g.Total > 0).ToList());
    }

    public async Task<AmtConceptDetail?> GetDetailAsync(
        string code, string? typeHint = null, CancellationToken ct = default)
    {
        code = (code ?? "").Trim();
        if (!SctIdRegex.IsMatch(code))
            return null;

        // The lookup doubles as the existence check when the caller already knows the type.
        using var doc = await LookupAsync(code, "inactive&property=designation&property=effectiveTime&property=normalForm&property=411116001", ct);
        if (doc is null)
            return null;

        var type = !string.IsNullOrWhiteSpace(typeHint) && TypeByCode.ContainsKey(typeHint.Trim())
            ? typeHint.Trim().ToLowerInvariant()
            : await ResolveTypeAsync(code, ct);
        if (type is null)
            return null;
        var info = TypeByCode[type];

        var root = doc.RootElement;
        var parameters = root.GetProperty("parameter").EnumerateArray().ToList();

        var display = parameters.Where(p => Name(p) == "display").Select(p => Str(p, "valueString")).FirstOrDefault() ?? code;
        DisplayCache[code] = display;
        var version = parameters.Where(p => Name(p) == "version").Select(p => Str(p, "valueString")).FirstOrDefault();

        string? fsn = null;
        foreach (var d in parameters.Where(p => Name(p) == "designation"))
        {
            if (!d.TryGetProperty("part", out var parts)) continue;
            var use = parts.EnumerateArray().FirstOrDefault(x => Name(x) == "use");
            var useCode = use.ValueKind == JsonValueKind.Object && use.TryGetProperty("valueCoding", out var vc)
                ? Str(vc, "code") : null;
            if (useCode == FsnUseCode)
                fsn = parts.EnumerateArray().Where(x => Name(x) == "value").Select(x => Str(x, "valueString")).FirstOrDefault();
        }

        bool active = true;
        string? effective = null, normalForm = null, doseFormCode = null;
        foreach (var p in parameters.Where(p => Name(p) == "property"))
        {
            if (!p.TryGetProperty("part", out var parts)) continue;
            var arr = parts.EnumerateArray().ToList();
            var propCode = arr.Where(x => Name(x) == "code").Select(x => Str(x, "valueCode")).FirstOrDefault();
            var value = arr.FirstOrDefault(x => Name(x) == "value");
            switch (propCode)
            {
                case "inactive":
                    active = !(value.ValueKind == JsonValueKind.Object
                               && value.TryGetProperty("valueBoolean", out var b) && b.GetBoolean());
                    break;
                case "effectiveTime":
                    effective = FormatEffectiveTime(value.ValueKind == JsonValueKind.Object ? Str(value, "valueString") : null);
                    break;
                case "normalForm":
                    normalForm = value.ValueKind == JsonValueKind.Object ? Str(value, "valueString") : null;
                    break;
                case "411116001":
                    doseFormCode = value.ValueKind == JsonValueKind.Object ? Str(value, "valueCode") : null;
                    break;
            }
        }

        string? doseForm = null;
        if (doseFormCode is not null)
        {
            doseForm = await GetDisplayAsync(doseFormCode, ct);
            if (doseForm is not null)
                doseForm = Capitalise(doseForm);
        }

        var related = await LoadRelatedAsync(code, info, ct);

        return new AmtConceptDetail(
            code,
            display,
            fsn,
            info.Type,
            info.Label,
            active,
            effective,
            doseForm,
            // An MP is the ingredient itself, so listing it as its own ingredient adds nothing.
            info.Type == AmtConceptTypes.Mp ? [] : ParseIngredients(normalForm),
            related,
            ParseDrugClasses(normalForm),
            ReleaseFromVersion(version));
    }

    // ---------- search ----------

    private async Task<AmtSearchGroup> SearchTypeAsync(
        TypeInfo info, string query, int offset, int limit, CancellationToken ct)
    {
        using var doc = await ExpandAsync($"^ {info.RefsetId}", query, offset, limit, ct);
        var (total, items) = ReadExpansion(doc, info.Type);
        return new AmtSearchGroup(info.Type, info.Label, total, items);
    }

    /// <param name="emptyOnRejected">
    /// Treat a 4xx rejection (e.g. ECL naming a concept that does not exist) as an empty expansion
    /// instead of a server failure.
    /// </param>
    private async Task<JsonDocument> ExpandAsync(
        string ecl, string? filter, int offset, int count, CancellationToken ct, bool emptyOnRejected = false)
    {
        var vs = Uri.EscapeDataString($"{_settings.EditionUri}?fhir_vs=ecl/{ecl}");
        var url = $"ValueSet/$expand?url={vs}&count={count}&offset={offset}";
        if (!string.IsNullOrWhiteSpace(filter))
            url += "&filter=" + Uri.EscapeDataString(filter);
        return await GetJsonAsync(url, ct, notFoundIsNull: emptyOnRejected, rejectedIsNull: emptyOnRejected)
               ?? JsonDocument.Parse("{}");
    }

    private static (int Total, List<AmtConceptSummary> Items) ReadExpansion(JsonDocument doc, string type)
    {
        var items = new List<AmtConceptSummary>();
        var total = 0;
        if (doc.RootElement.TryGetProperty("expansion", out var expansion))
        {
            if (expansion.TryGetProperty("total", out var t) && t.TryGetInt32(out var n))
                total = n;
            if (expansion.TryGetProperty("contains", out var contains))
            {
                foreach (var c in contains.EnumerateArray())
                {
                    var code = Str(c, "code");
                    var display = Str(c, "display");
                    if (code is null || display is null) continue;
                    DisplayCache.TryAdd(code, display);
                    items.Add(new AmtConceptSummary(code, display, type));
                }
            }
        }
        if (total < items.Count) total = items.Count;
        return (total, items);
    }

    // ---------- type resolution ----------

    private async Task<AmtConceptSummary?> ResolveSummaryAsync(string code, CancellationToken ct)
    {
        var type = await ResolveTypeAsync(code, ct);
        if (type is null) return null;
        var display = await GetDisplayAsync(code, ct) ?? code;
        return new AmtConceptSummary(code, display, type);
    }

    /// <summary>Which AMT type (if any) a SCTID belongs to, by testing membership of each reference set.</summary>
    private async Task<string?> ResolveTypeAsync(string code, CancellationToken ct)
    {
        if (TypeCache.TryGetValue(code, out var cached))
            return cached.Length == 0 ? null : cached;

        var checks = await Task.WhenAll(Types.Select(async t =>
        {
            using var doc = await ExpandAsync($"{code} AND ^ {t.RefsetId}", null, 0, 1, ct, emptyOnRejected: true);
            var (total, _) = ReadExpansion(doc, t.Type);
            return total > 0 ? t.Type : null;
        }));

        var type = checks.FirstOrDefault(t => t is not null);
        TypeCache[code] = type ?? "";
        return type;
    }

    // ---------- related concepts ----------

    private sealed record RelationSpec(string Key, string Label, string TargetType, string Ecl, int Limit);

    private async Task<IReadOnlyList<AmtRelatedGroup>> LoadRelatedAsync(string code, TypeInfo info, CancellationToken ct)
    {
        string R(string type) => TypeByCode[type].RefsetId;
        var specs = new List<RelationSpec>();

        switch (info.Type)
        {
            case AmtConceptTypes.Mp:
                specs.Add(new("mpuu", "Generic products", AmtConceptTypes.Mpuu, $"<< {code} AND ^ {R("mpuu")}", 100));
                specs.Add(new("tpuu", "Branded products", AmtConceptTypes.Tpuu, $"<< {code} AND ^ {R("tpuu")}", 50));
                break;
            case AmtConceptTypes.Mpuu:
                specs.Add(new("mp", "Medicine", AmtConceptTypes.Mp, $"> {code} AND ^ {R("mp")}", 10));
                specs.Add(new("tpuu", "Branded products", AmtConceptTypes.Tpuu, $"< {code} AND ^ {R("tpuu")}", 100));
                specs.Add(new("mpp", "Generic packs", AmtConceptTypes.Mpp, $"(^ {R("mpp")}) : {AttrContainsUnit} = {code}", 50));
                break;
            case AmtConceptTypes.Mpp:
                specs.Add(new("mpuu", "Generic product in this pack", AmtConceptTypes.Mpuu, $"{code} . {AttrContainsUnit}", 10));
                specs.Add(new("tpp", "Branded packs", AmtConceptTypes.Tpp, $"< {code} AND ^ {R("tpp")}", 100));
                break;
            case AmtConceptTypes.Tp:
                specs.Add(new("tpuu", "Branded products", AmtConceptTypes.Tpuu, $"(^ {R("tpuu")}) : {AttrProductName} = {code}", 100));
                break;
            case AmtConceptTypes.Tpuu:
                specs.Add(new("mp", "Medicine", AmtConceptTypes.Mp, $"> {code} AND ^ {R("mp")}", 10));
                specs.Add(new("mpuu", "Generic equivalent", AmtConceptTypes.Mpuu, $"> {code} AND ^ {R("mpuu")}", 10));
                specs.Add(new("tp", "Brand", AmtConceptTypes.Tp, $"({code} . {AttrProductName}) AND ^ {R("tp")}", 10));
                specs.Add(new("tpp", "Branded packs", AmtConceptTypes.Tpp, $"(^ {R("tpp")}) : {AttrContainsUnit} = {code}", 50));
                specs.Add(new("ctpp", "Containered packs", AmtConceptTypes.Ctpp, $"(^ {R("ctpp")}) : {AttrContainsUnit} = {code}", 50));
                break;
            case AmtConceptTypes.Tpp:
                specs.Add(new("tpuu", "Branded product in this pack", AmtConceptTypes.Tpuu, $"{code} . {AttrContainsUnit}", 10));
                specs.Add(new("mpp", "Generic pack", AmtConceptTypes.Mpp, $"> {code} AND ^ {R("mpp")}", 10));
                specs.Add(new("ctpp", "Containered packs", AmtConceptTypes.Ctpp, $"< {code} AND ^ {R("ctpp")}", 50));
                break;
            case AmtConceptTypes.Ctpp:
                specs.Add(new("tpuu", "Branded product in this pack", AmtConceptTypes.Tpuu, $"{code} . {AttrContainsUnit}", 10));
                specs.Add(new("tpp", "Branded pack", AmtConceptTypes.Tpp, $"> {code} AND ^ {R("tpp")}", 10));
                specs.Add(new("mpp", "Generic pack", AmtConceptTypes.Mpp, $"> {code} AND ^ {R("mpp")}", 10));
                break;
        }

        var groups = await Task.WhenAll(specs.Select(async s =>
        {
            try
            {
                using var doc = await ExpandAsync(s.Ecl, null, 0, s.Limit, ct);
                var (total, items) = ReadExpansion(doc, s.TargetType);
                return new AmtRelatedGroup(s.Key, s.Label, s.TargetType, total, items);
            }
            catch (AmtUnavailableException)
            {
                // One failed relation must not hide the rest of the concept.
                return new AmtRelatedGroup(s.Key, s.Label, s.TargetType, 0, []);
            }
        }));

        return groups
            .Where(g => g.Total > 0)
            .Select(g => g with { Items = g.Items.OrderBy(i => i.Display, StringComparer.OrdinalIgnoreCase).ToList() })
            .ToList();
    }

    // ---------- ingredient / strength parsing ----------

    /// <summary>
    /// Reads ingredient groups from an AMT normal form, e.g.
    /// <c>{732943007|Has basis of strength substance|=(372687004|Amoxicillin|:...),999000041000168106|...|=#500.0,...}</c>.
    /// </summary>
    internal static IReadOnlyList<AmtIngredient> ParseIngredients(string? normalForm)
    {
        var result = new List<AmtIngredient>();
        if (string.IsNullOrWhiteSpace(normalForm)) return result;

        foreach (var group in TopLevelGroups(normalForm))
        {
            string? name = null, strengthValue = null, unit = null;
            foreach (var item in SplitTopLevel(group, ','))
            {
                var eq = item.IndexOf("|=", StringComparison.Ordinal);
                if (eq < 0) continue;
                var attr = item[..item.IndexOf('|')];
                var value = item[(eq + 2)..];

                switch (attr)
                {
                    case AttrBasisOfStrength:
                        name = FirstName(value) ?? name;
                        break;
                    case AttrActiveIngredient:
                        name ??= FirstName(value);
                        break;
                    case AttrQuantityValue:
                    case AttrConcentrationValue:
                        strengthValue = value.TrimStart('#');
                        break;
                    case AttrQuantityUnit:
                        unit = FirstName(value) is { } u ? AbbreviateUnit(u) : null;
                        break;
                    case AttrConcentrationUnit:
                        var num = NumeratorRegex.Match(value);
                        var den = DenominatorRegex.Match(value);
                        if (num.Success)
                        {
                            var n = AbbreviateUnit(num.Groups[1].Value);
                            unit = den.Success ? $"{n}/{AbbreviateUnit(den.Groups[1].Value)}" : n;
                        }
                        break;
                }
            }

            if (name is null) continue;
            string? strength = null;
            if (strengthValue is not null
                && decimal.TryParse(strengthValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            {
                strength = $"{amount.ToString("0.####", CultureInfo.InvariantCulture)} {unit}".Trim();
            }

            if (!result.Any(r => r.Name == name && r.Strength == strength))
                result.Add(new AmtIngredient(Capitalise(name), strength));
        }

        return result;
    }

    /// <summary>
    /// Friendly names for common SNOMED "Has disposition" terms. Matched in order, case-insensitively.
    /// Anything not listed is shown with its SNOMED term unchanged.
    /// </summary>
    private static readonly (Regex Pattern, string Label)[] DrugClassLabels =
    [
        (new Regex(@"^beta-?\d?\s*(adrenergic|adrenoceptor|adrenoreceptor).*antagonist", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Beta blocker"),
        (new Regex(@"^angiotensin-converting enzyme inhibitor", RegexOptions.IgnoreCase | RegexOptions.Compiled), "ACE inhibitor"),
        (new Regex(@"^angiotensin II receptor antagonist", RegexOptions.IgnoreCase | RegexOptions.Compiled), "ARB (angiotensin II receptor blocker)"),
        (new Regex(@"^3-hydroxy-3-methylglutaryl-coenzyme A reductase inhibitor", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Statin"),
        (new Regex(@"^calcium channel blocker", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Calcium channel blocker"),
        (new Regex(@"^serotonin reuptake inhibitor", RegexOptions.IgnoreCase | RegexOptions.Compiled), "SSRI (serotonin reuptake inhibitor)"),
    ];

    /// <summary>
    /// Pharmacological classes from the "Has disposition" attributes in a normal form, e.g. metoprolol →
    /// "Beta-1 adrenergic receptor antagonist" (shown as "Beta blocker"). Duplicates across ingredients are removed.
    /// </summary>
    internal static IReadOnlyList<AmtDrugClass> ParseDrugClasses(string? normalForm)
    {
        if (string.IsNullOrWhiteSpace(normalForm)) return [];

        var terms = DispositionRegex.Matches(normalForm)
            .Select(m => m.Groups[1].Value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);

        return terms
            .Select(term =>
            {
                var rule = DrugClassLabels.FirstOrDefault(r => r.Pattern.IsMatch(term));
                return new AmtDrugClass(rule.Label ?? term, term);
            })
            .DistinctBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? FirstName(string value)
    {
        var m = CodeNameRegex.Match(value);
        return m.Success ? m.Groups[1].Value : null;
    }

    // AMT unit concept names → conventional abbreviations. "microgram" is deliberately not shortened
    // ("mcg" is on the do-not-use list for prescribing).
    private static readonly Dictionary<string, string> UnitAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["milligram"] = "mg",
        ["gram"] = "g",
        ["kilogram"] = "kg",
        ["milliliter"] = "mL",
        ["millilitre"] = "mL",
        ["liter"] = "L",
        ["litre"] = "L",
        ["millimole"] = "mmol",
        ["mole"] = "mol",
        ["milliequivalent"] = "mEq",
        ["megabecquerel"] = "MBq",
        ["gigabecquerel"] = "GBq",
        ["kilobecquerel"] = "kBq",
        ["milliunit"] = "milliunit",
    };

    private static string AbbreviateUnit(string unit) =>
        UnitAbbreviations.TryGetValue(unit.Trim(), out var abbr) ? abbr : unit.Trim();

    /// <summary>The <c>{...}</c> blocks that sit outside any parentheses or other braces.</summary>
    private static IEnumerable<string> TopLevelGroups(string s)
    {
        int paren = 0, brace = 0, start = -1;
        for (var i = 0; i < s.Length; i++)
        {
            switch (s[i])
            {
                case '(': paren++; break;
                case ')': paren--; break;
                case '{':
                    if (paren == 0 && brace == 0) start = i + 1;
                    brace++;
                    break;
                case '}':
                    brace--;
                    if (paren == 0 && brace == 0 && start >= 0)
                    {
                        yield return s[start..i];
                        start = -1;
                    }
                    break;
            }
        }
    }

    private static IEnumerable<string> SplitTopLevel(string s, char separator)
    {
        int depth = 0, start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '(' or '{') depth++;
            else if (c is ')' or '}') depth--;
            else if (c == separator && depth == 0)
            {
                yield return s[start..i];
                start = i + 1;
            }
        }
        if (start < s.Length) yield return s[start..];
    }

    // ---------- FHIR plumbing ----------

    private async Task<JsonDocument?> LookupAsync(string code, string properties, CancellationToken ct)
    {
        var url = "CodeSystem/$lookup?system=" + Uri.EscapeDataString("http://snomed.info/sct")
                  + "&version=" + Uri.EscapeDataString(_settings.EditionUri)
                  + "&code=" + Uri.EscapeDataString(code)
                  + "&property=" + properties;
        return await GetJsonAsync(url, ct, notFoundIsNull: true);
    }

    private async Task<string?> GetDisplayAsync(string code, CancellationToken ct)
    {
        if (DisplayCache.TryGetValue(code, out var cached)) return cached;
        using var doc = await LookupAsync(code, "inactive", ct);
        var display = doc?.RootElement.TryGetProperty("parameter", out var ps) == true
            ? ps.EnumerateArray().Where(p => Name(p) == "display").Select(p => Str(p, "valueString")).FirstOrDefault()
            : null;
        if (display is not null) DisplayCache[code] = display;
        return display;
    }

    private async Task<JsonDocument?> GetJsonAsync(
        string relativeUrl, CancellationToken ct, bool notFoundIsNull = false, bool rejectedIsNull = false)
    {
        // Terminology content is static within a release, so successful responses are safe to reuse.
        if (ResponseCache.TryGetValue(relativeUrl, out var hit) && DateTime.UtcNow < hit.ExpiresUtc)
            return JsonDocument.Parse(hit.Json);

        // Servers (especially the public CSIRO one) throttle bursts, so cap concurrency and back off on 429/503.
        await RequestGate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var token = await GetTokenAsync(ct);
                using var request = new HttpRequestMessage(HttpMethod.Get, BuildUri(relativeUrl));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/fhir+json"));
                if (token is not null)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                HttpResponseMessage response;
                try
                {
                    response = await _http.SendAsync(request, ct);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new AmtUnavailableException("The AMT terminology server timed out.");
                }
                catch (HttpRequestException ex)
                {
                    throw new AmtUnavailableException($"Could not reach the AMT terminology server: {ex.Message}", ex);
                }

                using (response)
                {
                    var status = response.StatusCode;

                    if (status is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable)
                    {
                        if (attempt >= MaxRetries)
                            throw new AmtUnavailableException(
                                "The AMT terminology server is busy (rate limited). Please try again in a moment.");
                        var wait = response.Headers.RetryAfter?.Delta
                                   ?? TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt));
                        await Task.Delay(wait > TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : wait, ct);
                        continue;
                    }

                    if (status == System.Net.HttpStatusCode.NotFound && notFoundIsNull)
                        return null;
                    if (rejectedIsNull
                        && status is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.UnprocessableEntity)
                        return null;
                    if (status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
                    {
                        _token = null; // force a fresh token next time
                        throw new AmtUnavailableException(
                            "The AMT terminology server rejected the credentials. Check the NCTS client id and secret.");
                    }
                    if (!response.IsSuccessStatusCode)
                        throw new AmtUnavailableException($"The AMT terminology server returned {(int)status}.");

                    var json = await response.Content.ReadAsStringAsync(ct);
                    if (ResponseCache.Count >= MaxCachedResponses)
                        ResponseCache.Clear();
                    ResponseCache[relativeUrl] = new CachedResponse(json, DateTime.UtcNow + ResponseCacheTtl);
                    return JsonDocument.Parse(json);
                }
            }
        }
        finally
        {
            RequestGate.Release();
        }
    }

    private Uri BuildUri(string relativeUrl) =>
        new($"{_settings.BaseUrl.TrimEnd('/')}/{relativeUrl}", UriKind.Absolute);

    private async Task<string?> GetTokenAsync(CancellationToken ct)
    {
        if (!_settings.UsesAuthentication) return null;
        if (_token is not null && DateTime.UtcNow < _tokenExpiresUtc) return _token;

        await TokenLock.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTime.UtcNow < _tokenExpiresUtc) return _token;

            using var request = new HttpRequestMessage(HttpMethod.Post, _settings.TokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = _settings.ClientId,
                    ["client_secret"] = _settings.ClientSecret,
                }),
            };

            try
            {
                using var response = await _http.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                    throw new AmtUnavailableException(
                        $"Could not obtain an NCTS access token ({(int)response.StatusCode}). Check the client id and secret.");
                using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                _token = Str(doc.RootElement, "access_token")
                         ?? throw new AmtUnavailableException("NCTS token response had no access token.");
                var seconds = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 300;
                _tokenExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(30, seconds - 60));
                return _token;
            }
            catch (HttpRequestException ex)
            {
                throw new AmtUnavailableException($"Could not reach the NCTS token endpoint: {ex.Message}", ex);
            }
        }
        finally
        {
            TokenLock.Release();
        }
    }

    // ---------- small helpers ----------

    private static string? Name(JsonElement e) => Str(e, "name");

    private static string? Str(JsonElement e, string property) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static string Capitalise(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>"http://snomed.info/sct/32506021000036107/version/20261130" → "30 Nov 2026".</summary>
    private static string? ReleaseFromVersion(string? version)
    {
        var idx = version?.LastIndexOf('/') ?? -1;
        return idx >= 0 ? FormatEffectiveTime(version![(idx + 1)..]) : null;
    }

    private static string? FormatEffectiveTime(string? yyyymmdd) =>
        yyyymmdd is not null
        && DateTime.TryParseExact(yyyymmdd, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : yyyymmdd;
}
