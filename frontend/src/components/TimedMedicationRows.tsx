import { X } from 'lucide-react'
import {
  baseText,
  formatLastTakenDate,
  lastTakenToIsoDate,
  type MedSegment,
  type MedStatus,
  type MedTiming,
} from '../utils/medicationList'

interface TimedMedicationRowsProps {
  /** Every timed medication in the list, in list order. Used for the bulk buttons. */
  timedSegments: MedSegment[]
  /** The medication added most recently, if it is timed. Only its box is shown. */
  activeSegment: MedSegment | null
  frequencies: string[]
  onChange: (id: string, patch: Partial<MedTiming>) => void
  onMarkAllTaken: (frequency: string) => void
}

const STATUS_OPTIONS: { value: MedStatus; label: string }[] = [
  { value: 'taken', label: 'Taken' },
  { value: 'withheld', label: 'Withheld' },
]

function chipClass(active: boolean) {
  return `text-xs px-2.5 py-1 rounded-full border transition-colors ${
    active
      ? 'bg-brand-primary text-white border-brand-primary'
      : 'bg-white text-gray-700 border-gray-300 hover:border-brand-primary hover:text-brand-primary'
  }`
}

/**
 * Frequency and taken/withheld options for the timed medication just added. The box moves on when the next
 * medication is added, so earlier ones are not shown here (edit their text in the sentence to change them).
 * Leaving both blank lists the medication by name only. Tapping the selected chip clears it.
 */
export default function TimedMedicationRows({
  timedSegments,
  activeSegment,
  frequencies,
  onChange,
  onMarkAllTaken,
}: TimedMedicationRowsProps) {
  if (timedSegments.length === 0) return null

  // Bulk "All BD taken" buttons, for frequencies that have medications still waiting for a status.
  const pendingFrequencies = frequencies.filter((f) =>
    timedSegments.some((s) => s.frequency === f && s.status === null),
  )

  const seg = activeSegment
  const hasTiming = seg
    ? seg.frequency !== null || seg.status !== null || (seg.dosage != null && seg.dosage.trim() !== '')
    : false

  return (
    <div className="rounded-lg border border-gray-200 bg-gray-50/60 p-3 space-y-2" aria-label="Timed medications">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-xs text-gray-600">
          {seg
            ? 'Dosage, frequency and status are optional: leave them blank to list the name only.'
            : 'Timed medications are listed in the sentence. Add one to set its dosage, frequency and status.'}
        </p>
        {pendingFrequencies.length > 0 && (
          <div className="flex flex-wrap gap-1.5">
            {pendingFrequencies.map((f) => (
              <button
                key={f}
                type="button"
                onClick={() => onMarkAllTaken(f)}
                className="text-xs px-2.5 py-1 rounded-md border border-brand-primary text-brand-primary hover:bg-brand-primary hover:text-white transition-colors"
              >
                All {f} taken
              </button>
            ))}
          </div>
        )}
      </div>

      {seg && frequencies.length === 0 && (
        <p className="text-xs text-amber-800">
          No frequencies are set up. Add them in Medication settings, under Frequencies.
        </p>
      )}

      {seg && (
        <div className="bg-white rounded-md border border-gray-200 px-3 py-2 space-y-1.5">
          <div className="flex items-start justify-between gap-2">
            <span className="text-sm font-medium text-gray-900">{baseText(seg)}</span>
            {hasTiming && (
              <button
                type="button"
                onClick={() => onChange(seg.id, { frequency: null, status: null, dosage: null })}
                aria-label={`Clear dosage, frequency and status for ${baseText(seg)}`}
                title="Clear dosage, frequency and status"
                className="shrink-0 p-1 rounded text-gray-400 hover:text-gray-700 hover:bg-gray-100"
              >
                <X className="h-3.5 w-3.5" />
              </button>
            )}
          </div>

          <div className="flex flex-wrap items-center gap-1.5">
            <label htmlFor={`dosage-${seg.id}`} className="w-20 text-xs text-gray-500">
              Dosage
            </label>
            <input
              id={`dosage-${seg.id}`}
              type="text"
              value={seg.dosage ?? ''}
              onChange={(e) => onChange(seg.id, { dosage: e.target.value || null })}
              placeholder="for example 200mg"
              maxLength={40}
              className="w-56 border border-gray-300 rounded-md px-2 py-1 text-xs focus:outline-none focus:ring-2 focus:ring-brand-primary"
            />
          </div>

          {frequencies.length > 0 && (
            <div className="flex flex-wrap items-center gap-1.5">
              <span className="w-20 text-xs text-gray-500">Frequency</span>
              {frequencies.map((f) => {
                const active = seg.frequency === f
                return (
                  <button
                    key={f}
                    type="button"
                    aria-pressed={active}
                    onClick={() => onChange(seg.id, { frequency: active ? null : f })}
                    className={chipClass(active)}
                  >
                    {f}
                  </button>
                )
              })}
            </div>
          )}

          <div className="flex flex-wrap items-center gap-1.5">
            <span className="w-20 text-xs text-gray-500">Status</span>
            {STATUS_OPTIONS.map((opt) => {
              const active = seg.status === opt.value
              return (
                <button
                  key={opt.value}
                  type="button"
                  aria-pressed={active}
                  onClick={() => onChange(seg.id, { status: active ? null : opt.value })}
                  className={chipClass(active)}
                >
                  {opt.label}
                </button>
              )
            })}
          </div>

          {seg.status === 'withheld' && (
            <div className="flex flex-wrap items-center gap-1.5">
              <label htmlFor={`when-${seg.id}`} className="w-20 text-xs text-gray-500">
                Last taken
              </label>
              <input
                id={`when-${seg.id}`}
                type="date"
                value={lastTakenToIsoDate(seg.when)}
                onChange={(e) =>
                  onChange(seg.id, { when: e.target.value ? formatLastTakenDate(e.target.value) : null })
                }
                className="border border-gray-300 rounded-md px-2 py-1 text-xs focus:outline-none focus:ring-2 focus:ring-brand-primary"
              />
            </div>
          )}
        </div>
      )}
    </div>
  )
}
