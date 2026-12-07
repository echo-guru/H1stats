namespace H1Stats.Core.Interfaces;

/// <summary>Clinic-wide medication list settings, shared by every signed-in user.</summary>
public interface IMedicationSettingsStore
{
    /// <summary>Common medication names, in button order. The built-in list when nothing has been saved.</summary>
    IReadOnlyList<string> GetCommonMedications();

    /// <summary>Replace the common list. Names are trimmed. Throws <see cref="ArgumentException"/> when invalid.</summary>
    IReadOnlyList<string> SaveCommonMedications(IReadOnlyList<string>? names);

    /// <summary>Frequency labels offered on timed medications (e.g. Mane, BD, Nocte). Built-in list when nothing has been saved.</summary>
    IReadOnlyList<string> GetFrequencies();

    /// <summary>Replace the frequency list. Names are trimmed; blanks and duplicates are rejected. Throws <see cref="ArgumentException"/> when invalid.</summary>
    IReadOnlyList<string> SaveFrequencies(IReadOnlyList<string>? names);

    /// <summary>
    /// Class order and timed classes for every test type (SE, Holter, BP). Missing types use the built-in defaults.
    /// Older saves that only had a single class order are treated as the SE settings.
    /// </summary>
    IReadOnlyList<MedicationTestTypeSettings> GetTestTypeSettings();

    /// <summary>
    /// Replace the class order and timed classes for one test type (se, holter or bp).
    /// Throws <see cref="ArgumentException"/> when the test type or lists are invalid.
    /// </summary>
    MedicationTestTypeSettings SaveTestTypeSettings(
        string? testType,
        IReadOnlyList<string>? classOrder,
        IReadOnlyList<string>? timedClasses);
}

/// <summary>Class order and timed-class ticks for one test type on the Medications page.</summary>
public sealed record MedicationTestTypeSettings(
    string Id,
    string Label,
    IReadOnlyList<string> ClassOrder,
    IReadOnlyList<string> TimedClasses);
