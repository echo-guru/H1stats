using System.Text.Json;
using H1Stats.Core.Interfaces;

namespace H1Stats.Infrastructure.Amt;

/// <summary>
/// Common medications saved as JSON under App_Data. Missing file means the built-in list.
/// </summary>
public sealed class MedicationSettingsStore : IMedicationSettingsStore
{
    public const int MaxMedications = 40;
    public const int MaxNameLength = 80;

    public static readonly IReadOnlyList<string> DefaultClassOrder =
    [
        "Anti-coagulants",
        "Beta-blockers",
        "Calcium channel blocker (Verapamil / Diltiazem / Cardizem)",
        "Anti-arrhythmics",
        "Anti-hypertensives",
        "Other anti-platelet",
        "Diuretics",
        "Cholesterol",
        "Diabetes",
        "Other prescriptions",
        "Vitamins / Minerals",
    ];

    public static readonly IReadOnlyList<string> DefaultCommonMedications =
    [
        "Aspirin",
        "Rosuvastatin",
        "Ezetimibe",
        "Amlodipine",
        "Tirzepatide",
        "Telmisartan",
        "Atorvastatin",
        "Metoprolol",
        "Puffers",
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _filePath;
    private readonly object _gate = new();

    public MedicationSettingsStore(string filePath) => _filePath = filePath;

    public IReadOnlyList<string> GetCommonMedications()
    {
        lock (_gate)
        {
            var loaded = Read();
            // Null means the common list has never been saved. An empty list is a deliberate clear.
            if (loaded?.CommonMedications is null) return DefaultCommonMedications;
            return Clean(loaded.CommonMedications, strict: false);
        }
    }

    public IReadOnlyList<string> SaveCommonMedications(IReadOnlyList<string>? names)
    {
        var clean = Clean(names, strict: true);
        lock (_gate)
        {
            var current = Read() ?? new StoredSettings();
            current.CommonMedications = clean;
            Write(current);
        }

        return clean;
    }

    public IReadOnlyList<string> GetClassOrder()
    {
        lock (_gate)
        {
            var loaded = Read();
            if (loaded?.ClassOrder is not { Count: > 0 }) return DefaultClassOrder;
            return NormalizeClassOrder(loaded.ClassOrder, strict: false);
        }
    }

    public IReadOnlyList<string> SaveClassOrder(IReadOnlyList<string>? labels)
    {
        var clean = NormalizeClassOrder(labels, strict: true);
        lock (_gate)
        {
            var current = Read() ?? new StoredSettings();
            current.ClassOrder = clean;
            Write(current);
        }

        return clean;
    }

    private StoredSettings? Read()
    {
        try
        {
            if (!File.Exists(_filePath)) return null;
            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<StoredSettings>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private void Write(StoredSettings settings)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }

    /// <summary>
    /// Keep only known class labels, in the given order. Missing classes are appended in their built-in order.
    /// Strict mode rejects blanks, duplicates and names that are not a built-in class.
    /// </summary>
    private static List<string> NormalizeClassOrder(IReadOnlyList<string>? labels, bool strict)
    {
        if (labels is null)
        {
            if (strict) throw new ArgumentException("Send the class order.");
            return DefaultClassOrder.ToList();
        }

        var canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var label in DefaultClassOrder)
            canonical[label] = label;

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in labels)
        {
            var name = (raw ?? "").Trim();
            if (name.Length == 0)
            {
                if (strict) throw new ArgumentException("Each class needs a name.");
                continue;
            }

            if (!canonical.TryGetValue(name, out var known))
            {
                if (strict) throw new ArgumentException($"\"{name}\" is not a medication class.");
                continue;
            }

            if (!seen.Add(known))
            {
                if (strict) throw new ArgumentException($"\"{known}\" is listed more than once.");
                continue;
            }

            result.Add(known);
        }

        foreach (var label in DefaultClassOrder)
        {
            if (seen.Add(label)) result.Add(label);
        }

        return result;
    }

    private static List<string> Clean(IReadOnlyList<string>? names, bool strict)
    {
        if (names is null)
        {
            if (strict) throw new ArgumentException("Send the common medication list.");
            return [];
        }

        if (strict && names.Count > MaxMedications)
            throw new ArgumentException($"Keep the common list to {MaxMedications} medications or fewer.");

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in names)
        {
            if (result.Count >= MaxMedications) break;
            var name = (raw ?? "").Trim();
            if (name.Length == 0)
            {
                if (strict) throw new ArgumentException("Each common medication needs a name.");
                continue;
            }

            if (name.Length > MaxNameLength)
            {
                if (strict)
                    throw new ArgumentException($"\"{name}\" is too long. Use {MaxNameLength} characters or fewer.");
                name = name[..MaxNameLength].Trim();
            }

            if (!seen.Add(name))
            {
                if (strict) throw new ArgumentException($"\"{name}\" is listed more than once.");
                continue;
            }

            result.Add(name);
        }

        return result;
    }

    private sealed class StoredSettings
    {
        public List<string>? CommonMedications { get; set; }
        public List<string>? ClassOrder { get; set; }
    }
}
