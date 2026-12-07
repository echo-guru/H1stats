namespace H1Stats.Core.Interfaces;

/// <summary>Clinic-wide medication list settings, shared by every signed-in user.</summary>
public interface IMedicationSettingsStore
{
    /// <summary>Common medication names, in button order. The built-in list when nothing has been saved.</summary>
    IReadOnlyList<string> GetCommonMedications();

    /// <summary>Replace the common list. Names are trimmed. Throws <see cref="ArgumentException"/> when invalid.</summary>
    IReadOnlyList<string> SaveCommonMedications(IReadOnlyList<string>? names);

    /// <summary>Class labels in sentence order. The built-in Holter/SE order when nothing has been saved.</summary>
    IReadOnlyList<string> GetClassOrder();

    /// <summary>
    /// Replace the class order. Every built-in class must appear once. Throws <see cref="ArgumentException"/> when invalid.
    /// </summary>
    IReadOnlyList<string> SaveClassOrder(IReadOnlyList<string>? labels);

    /// <summary>Frequency labels offered on timed medications (e.g. Mane, BD, Nocte). Built-in list when nothing has been saved.</summary>
    IReadOnlyList<string> GetFrequencies();

    /// <summary>Replace the frequency list. Names are trimmed; blanks and duplicates are rejected. Throws <see cref="ArgumentException"/> when invalid.</summary>
    IReadOnlyList<string> SaveFrequencies(IReadOnlyList<string>? names);

    /// <summary>Class labels whose medications get frequency and taken/withheld options. Built-in list when nothing has been saved.</summary>
    IReadOnlyList<string> GetTimedClasses();

    /// <summary>Replace the timed classes. Each must be a built-in class label. Throws <see cref="ArgumentException"/> when invalid.</summary>
    IReadOnlyList<string> SaveTimedClasses(IReadOnlyList<string>? labels);
}
