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

    public static readonly IReadOnlyList<string> DefaultFrequencies =
    [
        "mane",
        "BD",
        "nocte",
    ];

    public static readonly IReadOnlyList<string> DefaultTimedClasses =
    [
        "Beta-blockers",
        "Calcium channel blocker (Verapamil / Diltiazem / Cardizem)",
        "Anti-arrhythmics",
    ];

    public const int MaxFrequencies = 12;
    public const int MaxFrequencyLength = 20;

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

    public IReadOnlyList<string> GetFrequencies()
    {
        lock (_gate)
        {
            var loaded = Read();
            // Null means never saved. An empty list is a deliberate choice of no frequencies.
            if (loaded?.Frequencies is null) return DefaultFrequencies;
            return CleanFrequencies(loaded.Frequencies, strict: false);
        }
    }

    public IReadOnlyList<string> SaveFrequencies(IReadOnlyList<string>? names)
    {
        var clean = CleanFrequencies(names, strict: true);
        lock (_gate)
        {
            var current = Read() ?? new StoredSettings();
            current.Frequencies = clean;
            Write(current);
        }

        return clean;
    }

    public IReadOnlyList<string> GetTimedClasses()
    {
        lock (_gate)
        {
            var loaded = Read();
            if (loaded?.TimedClasses is null) return DefaultTimedClasses;
            return NormalizeTimedClasses(loaded.TimedClasses, strict: false);
        }
    }

    public IReadOnlyList<string> SaveTimedClasses(IReadOnlyList<string>? labels)
    {
        var clean = NormalizeTimedClasses(labels, strict: true);
        lock (_gate)
        {
            var current = Read() ?? new StoredSettings();
            current.TimedClasses = clean;
            Write(current);
        }

        return clean;
    }

    /// <summary>
    /// Keep only built-in class labels, in built-in order. Strict mode rejects unknown names and blanks.
    /// </summary>
    private static List<string> NormalizeTimedClasses(IReadOnlyList<string>? labels, bool strict)
    {
        if (labels is null)
        {
            if (strict) throw new ArgumentException("Send the timed class list.");
            return DefaultTimedClasses.ToList();
        }

        var canonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var label in DefaultClassOrder)
            canonical[label] = label;

        var chosen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in labels)
        {
            var name = (raw ?? "").Trim();
            if (name.Length == 0)
            {
                if (strict) throw new ArgumentException("Each timed class needs a name.");
                continue;
            }

            if (!canonical.TryGetValue(name, out var known))
            {
                if (strict) throw new ArgumentException($"\"{name}\" is not a medication class.");
                continue;
            }

            chosen.Add(known);
        }

        return DefaultClassOrder.Where(chosen.Contains).ToList();
    }

    private static List<string> CleanFrequencies(IReadOnlyList<string>? names, bool strict)
    {
        if (names is null)
        {
            if (strict) throw new ArgumentException("Send the frequency list.");
            return DefaultFrequencies.ToList();
        }

        if (strict && names.Count > MaxFrequencies)
            throw new ArgumentException($"Keep the frequency list to {MaxFrequencies} items or fewer.");

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in names)
        {
            if (result.Count >= MaxFrequencies) break;
            var name = (raw ?? "").Trim();
            if (name.Length == 0)
            {
                if (strict) throw new ArgumentException("Each frequency needs a name.");
                continue;
            }

            if (name.Length > MaxFrequencyLength)
            {
                if (strict)
                    throw new ArgumentException($"\"{name}\" is too long. Use {MaxFrequencyLength} characters or fewer.");
                name = name[..MaxFrequencyLength].Trim();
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
        public List<string>? Frequencies { get; set; }
        public List<string>? TimedClasses { get; set; }
    }
}
