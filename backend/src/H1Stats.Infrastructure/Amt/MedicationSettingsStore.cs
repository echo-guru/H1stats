using System.Text.Json;
using H1Stats.Core.Interfaces;

namespace H1Stats.Infrastructure.Amt;

/// <summary>
/// Medication settings saved as JSON under App_Data. Missing file means the built-in lists.
/// Class order and timed classes are stored per test type (SE, Holter, BP).
/// </summary>
public sealed class MedicationSettingsStore : IMedicationSettingsStore
{
    public const int MaxMedications = 40;
    public const int MaxNameLength = 80;
    public const int MaxFrequencies = 12;
    public const int MaxFrequencyLength = 20;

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

    /// <summary>Supported test types, in the order shown in settings and on the Medications page.</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> TestTypes =
    [
        ("se", "SE"),
        ("holter", "Holter"),
        ("bp", "BP"),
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

    public IReadOnlyList<MedicationTestTypeSettings> GetTestTypeSettings()
    {
        lock (_gate)
        {
            return ResolveTestTypes(Read());
        }
    }

    public MedicationTestTypeSettings SaveTestTypeSettings(
        string? testType,
        IReadOnlyList<string>? classOrder,
        IReadOnlyList<string>? timedClasses)
    {
        var id = NormalizeTestTypeId(testType, strict: true);
        var order = NormalizeClassOrder(classOrder, strict: true);
        var timed = NormalizeTimedClasses(timedClasses, strict: true);
        var label = TestTypes.First(t => t.Id == id).Label;

        lock (_gate)
        {
            var current = Read() ?? new StoredSettings();
            current.TestTypes ??= new Dictionary<string, StoredTestType>(StringComparer.OrdinalIgnoreCase);
            current.TestTypes[id] = new StoredTestType
            {
                ClassOrder = order,
                TimedClasses = timed,
            };

            // Keep the legacy SE fields in sync so older copies of the file stay readable.
            if (id == "se")
            {
                current.ClassOrder = order;
                current.TimedClasses = timed;
            }

            Write(current);
        }

        return new MedicationTestTypeSettings(id, label, order, timed);
    }

    private static List<MedicationTestTypeSettings> ResolveTestTypes(StoredSettings? loaded)
    {
        var byId = new Dictionary<string, StoredTestType>(StringComparer.OrdinalIgnoreCase);
        if (loaded?.TestTypes is not null)
        {
            foreach (var (key, value) in loaded.TestTypes)
            {
                if (!string.IsNullOrWhiteSpace(key) && value is not null)
                    byId[key.Trim()] = value;
            }
        }

        // Older saves only had a single class order / timed list. Treat that as SE.
        if (!byId.ContainsKey("se") && (loaded?.ClassOrder is { Count: > 0 } || loaded?.TimedClasses is not null))
        {
            byId["se"] = new StoredTestType
            {
                ClassOrder = loaded.ClassOrder,
                TimedClasses = loaded.TimedClasses,
            };
        }

        var result = new List<MedicationTestTypeSettings>();
        foreach (var (id, label) in TestTypes)
        {
            byId.TryGetValue(id, out var stored);
            var order = stored?.ClassOrder is { Count: > 0 }
                ? NormalizeClassOrder(stored.ClassOrder, strict: false)
                : DefaultClassOrder.ToList();
            var timed = stored?.TimedClasses is null
                ? DefaultTimedClasses.ToList()
                : NormalizeTimedClasses(stored.TimedClasses, strict: false);
            result.Add(new MedicationTestTypeSettings(id, label, order, timed));
        }

        return result;
    }

    private static string NormalizeTestTypeId(string? testType, bool strict)
    {
        var raw = (testType ?? "").Trim().ToLowerInvariant();
        if (TestTypes.Any(t => t.Id == raw)) return raw;
        if (strict) throw new ArgumentException("Test type must be se, holter or bp.");
        return "se";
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
        /// <summary>Legacy SE class order. Kept for older files; prefer <see cref="TestTypes"/>.</summary>
        public List<string>? ClassOrder { get; set; }
        public List<string>? Frequencies { get; set; }
        /// <summary>Legacy SE timed classes. Kept for older files; prefer <see cref="TestTypes"/>.</summary>
        public List<string>? TimedClasses { get; set; }
        public Dictionary<string, StoredTestType>? TestTypes { get; set; }
    }

    private sealed class StoredTestType
    {
        public List<string>? ClassOrder { get; set; }
        public List<string>? TimedClasses { get; set; }
    }
}
