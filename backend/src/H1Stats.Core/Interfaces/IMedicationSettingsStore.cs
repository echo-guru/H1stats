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
}
