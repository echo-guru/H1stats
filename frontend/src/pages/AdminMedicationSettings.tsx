import { useEffect, useRef, useState } from 'react'
import { ChevronDown, ChevronUp, Pill, Plus, Save, Trash2 } from 'lucide-react'
import { AdminBackLink } from '../components/AdminBackLink'
import { Button } from '../components/ui/button'
import {
  applyClassOrder,
  DEFAULT_FREQUENCIES,
  defaultTestTypeSettings,
  FREQUENT_MEDICATIONS,
  MEDICATION_ORDER,
  parseTestTypeSettings,
  type MedicationTestTypeId,
  type MedicationTestTypeSettings,
} from '../data/drugClassOrder'

interface Row {
  id: number
  name: string
}

let nextRowId = 1
const newRow = (name = ''): Row => ({ id: nextRowId++, name })

const MAX_MEDICATIONS = 40
const MAX_NAME_LENGTH = 80
const MAX_FREQUENCIES = 12
const MAX_FREQUENCY_LENGTH = 20

async function readError(res: Response, action: 'load' | 'save'): Promise<string> {
  try {
    const body = (await res.json()) as { message?: string }
    if (body.message) return body.message
  } catch {
    /* not json */
  }
  if (res.status === 404) return 'Medication settings are not available. Restart the API, then try again.'
  return action === 'load'
    ? `Could not load medication settings (${res.status})`
    : `Could not save medication settings (${res.status})`
}

const fallbackLabel = MEDICATION_ORDER.find((c) => c.fallback)?.label ?? ''

export default function AdminMedicationSettings() {
  const [tab, setTab] = useState<'common' | 'order' | 'frequencies'>('common')
  const [rows, setRows] = useState<Row[]>([])
  const [testTypes, setTestTypes] = useState<MedicationTestTypeSettings[]>(() => defaultTestTypeSettings())
  const [frequencyRows, setFrequencyRows] = useState<Row[]>([])
  const [savingFrequencies, setSavingFrequencies] = useState(false)
  const [frequencyError, setFrequencyError] = useState<string | null>(null)
  const [frequencySaved, setFrequencySaved] = useState(false)
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [saved, setSaved] = useState(false)
  const [savingTestType, setSavingTestType] = useState<MedicationTestTypeId | null>(null)
  const [orderError, setOrderError] = useState<string | null>(null)
  const [orderSavedId, setOrderSavedId] = useState<MedicationTestTypeId | null>(null)
  const addRef = useRef<HTMLInputElement>(null)
  const pendingFocus = useRef(false)

  useEffect(() => {
    const controller = new AbortController()
    fetch('/api/medications/settings', { signal: controller.signal })
      .then(async (res) => {
        if (!res.ok) throw new Error(await readError(res, 'load'))
        return (await res.json()) as {
          commonMedications?: unknown
          frequencies?: unknown
          testTypes?: unknown
          classOrder?: unknown
          timedClasses?: unknown
        }
      })
      .then((data) => {
        const names = Array.isArray(data.commonMedications)
          ? data.commonMedications.filter((n): n is string => typeof n === 'string')
          : [...FREQUENT_MEDICATIONS]
        setRows(names.map((name) => newRow(name)))
        const frequencies = Array.isArray(data.frequencies)
          ? data.frequencies.filter((n): n is string => typeof n === 'string')
          : [...DEFAULT_FREQUENCIES]
        setFrequencyRows(frequencies.map((name) => newRow(name)))

        if (Array.isArray(data.testTypes) && data.testTypes.length > 0) {
          setTestTypes(parseTestTypeSettings(data.testTypes))
        } else {
          // Older API shape: a single class order / timed list meant SE.
          const defaults = defaultTestTypeSettings()
          const labels = Array.isArray(data.classOrder)
            ? data.classOrder.filter((n): n is string => typeof n === 'string')
            : []
          const timed = Array.isArray(data.timedClasses)
            ? data.timedClasses.filter((n): n is string => typeof n === 'string')
            : [...defaults[0].timedClasses]
          setTestTypes(
            defaults.map((d) =>
              d.id === 'se'
                ? {
                    ...d,
                    classOrder: applyClassOrder(labels.length > 0 ? labels : d.classOrder).map((c) => c.label),
                    timedClasses: timed,
                  }
                : d,
            ),
          )
        }
      })
      .catch((e: unknown) => {
        if (e instanceof DOMException && e.name === 'AbortError') return
        setError(e instanceof Error ? e.message : 'Could not load medication settings')
        setRows(FREQUENT_MEDICATIONS.map((name) => newRow(name)))
        setFrequencyRows(DEFAULT_FREQUENCIES.map((name) => newRow(name)))
      })
      .finally(() => setLoading(false))
    return () => controller.abort()
  }, [])

  useEffect(() => {
    if (pendingFocus.current) {
      pendingFocus.current = false
      addRef.current?.focus()
    }
  }, [rows])

  const updateName = (id: number, name: string) => {
    setSaved(false)
    setRows((prev) => prev.map((row) => (row.id === id ? { ...row, name } : row)))
  }

  const removeRow = (id: number) => {
    setSaved(false)
    setError(null)
    setRows((prev) => prev.filter((row) => row.id !== id))
  }

  const moveRow = (index: number, direction: -1 | 1) => {
    setSaved(false)
    setRows((prev) => {
      const next = index + direction
      if (next < 0 || next >= prev.length) return prev
      const copy = [...prev]
      const [item] = copy.splice(index, 1)
      copy.splice(next, 0, item)
      return copy
    })
  }

  const addRow = () => {
    if (rows.length >= MAX_MEDICATIONS) {
      setError(`Keep the common list to ${MAX_MEDICATIONS} medications or fewer.`)
      return
    }
    setSaved(false)
    setError(null)
    pendingFocus.current = true
    setRows((prev) => [...prev, newRow()])
  }

  const save = async () => {
    const names = rows.map((row) => row.name.trim())
    const blank = names.findIndex((name) => name.length === 0)
    if (blank >= 0) {
      setError('Each common medication needs a name. Remove the empty row, or type a name.')
      return
    }
    const tooLong = names.find((name) => name.length > MAX_NAME_LENGTH)
    if (tooLong) {
      setError(`"${tooLong}" is too long. Use ${MAX_NAME_LENGTH} characters or fewer.`)
      return
    }
    const seen = new Set<string>()
    for (const name of names) {
      const key = name.toLowerCase()
      if (seen.has(key)) {
        setError(`"${name}" is listed more than once.`)
        return
      }
      seen.add(key)
    }

    setSaving(true)
    setError(null)
    setSaved(false)
    try {
      const res = await fetch('/api/medications/settings', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ commonMedications: names }),
      })
      if (!res.ok) throw new Error(await readError(res, 'save'))
      const data = (await res.json()) as { commonMedications?: unknown }
      const savedNames = Array.isArray(data.commonMedications)
        ? data.commonMedications.filter((n): n is string => typeof n === 'string')
        : names
      setRows(savedNames.map((name) => newRow(name)))
      setSaved(true)
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not save medication settings')
    } finally {
      setSaving(false)
    }
  }

  const updateTestType = (id: MedicationTestTypeId, patch: Partial<Pick<MedicationTestTypeSettings, 'classOrder' | 'timedClasses'>>) => {
    setOrderSavedId(null)
    setOrderError(null)
    setTestTypes((prev) => prev.map((t) => (t.id === id ? { ...t, ...patch } : t)))
  }

  const moveClass = (id: MedicationTestTypeId, index: number, direction: -1 | 1) => {
    const current = testTypes.find((t) => t.id === id)
    if (!current) return
    const next = index + direction
    if (next < 0 || next >= current.classOrder.length) return
    const copy = [...current.classOrder]
    const [item] = copy.splice(index, 1)
    copy.splice(next, 0, item)
    updateTestType(id, { classOrder: copy })
  }

  const toggleTimed = (id: MedicationTestTypeId, label: string) => {
    const current = testTypes.find((t) => t.id === id)
    if (!current) return
    const timedClasses = current.timedClasses.includes(label)
      ? current.timedClasses.filter((l) => l !== label)
      : [...current.timedClasses, label]
    updateTestType(id, { timedClasses })
  }

  const saveTestType = async (id: MedicationTestTypeId) => {
    const current = testTypes.find((t) => t.id === id)
    if (!current) return
    setSavingTestType(id)
    setOrderError(null)
    setOrderSavedId(null)
    try {
      const res = await fetch('/api/medications/settings/test-type', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          testType: current.id,
          classOrder: current.classOrder,
          timedClasses: current.timedClasses,
        }),
      })
      if (!res.ok) throw new Error(await readError(res, 'save'))
      const data = (await res.json()) as {
        id?: unknown
        label?: unknown
        classOrder?: unknown
        timedClasses?: unknown
      }
      const saved = parseTestTypeSettings([
        {
          id: typeof data.id === 'string' ? data.id : current.id,
          label: typeof data.label === 'string' ? data.label : current.label,
          classOrder: data.classOrder,
          timedClasses: data.timedClasses,
        },
      ]).find((t) => t.id === id)
      if (saved) {
        setTestTypes((prev) => prev.map((t) => (t.id === id ? saved : t)))
      }
      setOrderSavedId(id)
    } catch (e) {
      setOrderError(e instanceof Error ? e.message : 'Could not save the class order')
    } finally {
      setSavingTestType(null)
    }
  }

  const updateFrequency = (id: number, name: string) => {
    setFrequencySaved(false)
    setFrequencyRows((prev) => prev.map((row) => (row.id === id ? { ...row, name } : row)))
  }

  const removeFrequency = (id: number) => {
    setFrequencySaved(false)
    setFrequencyError(null)
    setFrequencyRows((prev) => prev.filter((row) => row.id !== id))
  }

  const moveFrequency = (index: number, direction: -1 | 1) => {
    setFrequencySaved(false)
    setFrequencyRows((prev) => {
      const next = index + direction
      if (next < 0 || next >= prev.length) return prev
      const copy = [...prev]
      const [item] = copy.splice(index, 1)
      copy.splice(next, 0, item)
      return copy
    })
  }

  const addFrequency = () => {
    if (frequencyRows.length >= MAX_FREQUENCIES) {
      setFrequencyError(`Keep the frequency list to ${MAX_FREQUENCIES} items or fewer.`)
      return
    }
    setFrequencySaved(false)
    setFrequencyError(null)
    setFrequencyRows((prev) => [...prev, newRow()])
  }

  const saveFrequencies = async () => {
    const names = frequencyRows.map((row) => row.name.trim())
    if (names.some((name) => name.length === 0)) {
      setFrequencyError('Each frequency needs a name. Remove the empty row, or type a name.')
      return
    }
    const tooLong = names.find((name) => name.length > MAX_FREQUENCY_LENGTH)
    if (tooLong) {
      setFrequencyError(`"${tooLong}" is too long. Use ${MAX_FREQUENCY_LENGTH} characters or fewer.`)
      return
    }
    const seen = new Set<string>()
    for (const name of names) {
      const key = name.toLowerCase()
      if (seen.has(key)) {
        setFrequencyError(`"${name}" is listed more than once.`)
        return
      }
      seen.add(key)
    }

    setSavingFrequencies(true)
    setFrequencyError(null)
    setFrequencySaved(false)
    try {
      const res = await fetch('/api/medications/settings/frequencies', {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ frequencies: names }),
      })
      if (!res.ok) throw new Error(await readError(res, 'save'))
      const data = (await res.json()) as { frequencies?: unknown }
      const savedNames = Array.isArray(data.frequencies)
        ? data.frequencies.filter((n): n is string => typeof n === 'string')
        : names
      setFrequencyRows(savedNames.map((name) => newRow(name)))
      setFrequencySaved(true)
    } catch (e) {
      setFrequencyError(e instanceof Error ? e.message : 'Could not save the frequencies')
    } finally {
      setSavingFrequencies(false)
    }
  }

  const tabClass = (active: boolean) =>
    `px-4 py-2 text-sm font-medium border-b-2 -mb-px transition-colors ${
      active ? 'border-brand-primary text-brand-primary' : 'border-transparent text-gray-500 hover:text-gray-800'
    }`

  return (
    <div className="space-y-6">
      <AdminBackLink />
      <div className="flex items-center gap-3">
        <Pill className="h-8 w-8 text-brand-primary" />
        <div>
          <h2 className="text-2xl font-semibold text-brand-accent">Medication settings</h2>
          <p className="text-sm text-gray-600">Shared by everyone using the Medications page</p>
        </div>
      </div>

      <div role="tablist" aria-label="Medication settings" className="flex gap-1 border-b border-gray-200">
        <button
          type="button"
          role="tab"
          id="medication-settings-tab-common"
          aria-selected={tab === 'common'}
          aria-controls="medication-settings-panel-common"
          onClick={() => setTab('common')}
          className={tabClass(tab === 'common')}
        >
          Common medications
        </button>
        <button
          type="button"
          role="tab"
          id="medication-settings-tab-order"
          aria-selected={tab === 'order'}
          aria-controls="medication-settings-panel-order"
          onClick={() => setTab('order')}
          className={tabClass(tab === 'order')}
        >
          Class order
        </button>
        <button
          type="button"
          role="tab"
          id="medication-settings-tab-frequencies"
          aria-selected={tab === 'frequencies'}
          aria-controls="medication-settings-panel-frequencies"
          onClick={() => setTab('frequencies')}
          className={tabClass(tab === 'frequencies')}
        >
          Frequencies
        </button>
      </div>

      {tab === 'common' && (
        <section
          role="tabpanel"
          id="medication-settings-panel-common"
          aria-labelledby="medication-settings-tab-common"
          className="bg-white rounded-lg border border-brand-primary-border shadow-sm p-5 max-w-2xl space-y-4"
        >
          <p className="text-sm text-gray-600">
            These appear as one-click buttons under the medication list, in this order. The sentence itself still
            sorts by the class order for the chosen test type (SE, Holter or BP). The name is written into the list as
            you type it here.
          </p>

          {loading ? (
            <p className="text-sm text-gray-500">Loading…</p>
          ) : (
            <ul className="space-y-2">
              {rows.map((row, index) => (
                <li key={row.id} className="flex items-center gap-2">
                  <input
                    ref={index === rows.length - 1 ? addRef : undefined}
                    value={row.name}
                    onChange={(e) => updateName(row.id, e.target.value)}
                    maxLength={MAX_NAME_LENGTH}
                    aria-label={`Common medication ${index + 1}`}
                    placeholder="Medication name"
                    className="flex-1 border border-gray-300 rounded-md px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-brand-primary"
                  />
                  <button
                    type="button"
                    onClick={() => moveRow(index, -1)}
                    disabled={index === 0}
                    aria-label={`Move ${row.name || 'medication'} up`}
                    className="p-2 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-30"
                  >
                    <ChevronUp className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => moveRow(index, 1)}
                    disabled={index === rows.length - 1}
                    aria-label={`Move ${row.name || 'medication'} down`}
                    className="p-2 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-30"
                  >
                    <ChevronDown className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => removeRow(row.id)}
                    aria-label={`Remove ${row.name || 'medication'}`}
                    className="p-2 rounded-md border border-gray-300 text-red-700 hover:bg-red-50"
                  >
                    <Trash2 className="h-4 w-4" />
                  </button>
                </li>
              ))}
              {rows.length === 0 && (
                <li className="text-sm text-gray-500">No common medications. The Medications page will not show quick-add buttons.</li>
              )}
            </ul>
          )}

          {error && <p className="text-sm text-red-700">{error}</p>}
          {saved && !error && <p className="text-sm text-brand-primary">Saved. Open Medications to use this list.</p>}

          <div className="flex flex-wrap items-center gap-2">
            <Button type="button" variant="outline" onClick={addRow} disabled={loading || rows.length >= MAX_MEDICATIONS}>
              <Plus className="h-4 w-4 mr-1" />
              Add
            </Button>
            <Button type="button" variant="brand" onClick={() => void save()} disabled={loading || saving}>
              <Save className="h-4 w-4 mr-1" />
              {saving ? 'Saving…' : 'Save'}
            </Button>
          </div>
        </section>
      )}

      {tab === 'order' && (
        <section
          role="tabpanel"
          id="medication-settings-panel-order"
          aria-labelledby="medication-settings-tab-order"
          className="space-y-4"
        >
          <p className="text-sm text-gray-600 max-w-2xl">
            Each test type has its own class order and Timed ticks. SE is the current clinic default. Holter and BP
            start from the same built-in list until you save a different order. On the Medications page, pick the test
            type before building the list.
          </p>

          {orderError && <p className="text-sm text-red-700">{orderError}</p>}

          {loading ? (
            <p className="text-sm text-gray-500">Loading…</p>
          ) : (
            <div className="grid gap-4 xl:grid-cols-3">
              {testTypes.map((testType) => (
                <div
                  key={testType.id}
                  className="bg-white rounded-lg border border-brand-primary-border shadow-sm p-5 space-y-4"
                >
                  <div>
                    <h3 className="text-base font-semibold text-brand-accent">{testType.label}</h3>
                    <p className="text-xs text-gray-500 mt-1">
                      Move a class up to list it sooner. Tick Timed for frequency and taken/withheld options.
                      Unmatched medicines stay with {fallbackLabel || 'Other prescriptions'}.
                    </p>
                  </div>

                  <ol className="space-y-2">
                    {testType.classOrder.map((label, index) => (
                      <li key={label} className="flex items-center gap-2">
                        <span className="w-5 text-right text-xs text-gray-400">{index + 1}</span>
                        <span className="flex-1 text-sm text-gray-900 min-w-0">
                          <span className="break-words">{label}</span>
                          {label === fallbackLabel && (
                            <span className="ml-2 text-xs text-gray-500">Unmatched</span>
                          )}
                        </span>
                        <label className="flex shrink-0 items-center gap-1 text-xs text-gray-600">
                          <input
                            type="checkbox"
                            checked={testType.timedClasses.includes(label)}
                            onChange={() => toggleTimed(testType.id, label)}
                            className="h-4 w-4 rounded border-gray-300 text-brand-primary focus:ring-brand-primary"
                          />
                          Timed
                        </label>
                        <button
                          type="button"
                          onClick={() => moveClass(testType.id, index, -1)}
                          disabled={index === 0}
                          aria-label={`Move ${label} up for ${testType.label}`}
                          className="p-2 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-30"
                        >
                          <ChevronUp className="h-4 w-4" />
                        </button>
                        <button
                          type="button"
                          onClick={() => moveClass(testType.id, index, 1)}
                          disabled={index === testType.classOrder.length - 1}
                          aria-label={`Move ${label} down for ${testType.label}`}
                          className="p-2 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-30"
                        >
                          <ChevronDown className="h-4 w-4" />
                        </button>
                      </li>
                    ))}
                  </ol>

                  {orderSavedId === testType.id && !orderError && (
                    <p className="text-sm text-brand-primary">Saved. Open Medications and choose {testType.label} to use this order.</p>
                  )}

                  <Button
                    type="button"
                    variant="brand"
                    onClick={() => void saveTestType(testType.id)}
                    disabled={savingTestType !== null}
                  >
                    <Save className="h-4 w-4 mr-1" />
                    {savingTestType === testType.id ? 'Saving…' : `Save ${testType.label}`}
                  </Button>
                </div>
              ))}
            </div>
          )}
        </section>
      )}

      {tab === 'frequencies' && (
        <section
          role="tabpanel"
          id="medication-settings-panel-frequencies"
          aria-labelledby="medication-settings-tab-frequencies"
          className="bg-white rounded-lg border border-brand-primary-border shadow-sm p-5 max-w-2xl space-y-4"
        >
          <p className="text-sm text-gray-600">
            The frequency choices for timed medications, in the order they appear on the Medications page, for
            example mane, BD, nocte. Leave a medication without a frequency if it is not known. Frequencies are shared
            across SE, Holter and BP.
          </p>

          {loading ? (
            <p className="text-sm text-gray-500">Loading…</p>
          ) : (
            <ul className="space-y-2">
              {frequencyRows.map((row, index) => (
                <li key={row.id} className="flex items-center gap-2">
                  <input
                    value={row.name}
                    onChange={(e) => updateFrequency(row.id, e.target.value)}
                    maxLength={MAX_FREQUENCY_LENGTH}
                    aria-label={`Frequency ${index + 1}`}
                    placeholder="Frequency, e.g. BD"
                    className="flex-1 border border-gray-300 rounded-md px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-brand-primary"
                  />
                  <button
                    type="button"
                    onClick={() => moveFrequency(index, -1)}
                    disabled={index === 0}
                    aria-label={`Move ${row.name || 'frequency'} up`}
                    className="p-2 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-30"
                  >
                    <ChevronUp className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => moveFrequency(index, 1)}
                    disabled={index === frequencyRows.length - 1}
                    aria-label={`Move ${row.name || 'frequency'} down`}
                    className="p-2 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-30"
                  >
                    <ChevronDown className="h-4 w-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => removeFrequency(row.id)}
                    aria-label={`Remove ${row.name || 'frequency'}`}
                    className="p-2 rounded-md border border-gray-300 text-red-700 hover:bg-red-50"
                  >
                    <Trash2 className="h-4 w-4" />
                  </button>
                </li>
              ))}
              {frequencyRows.length === 0 && (
                <li className="text-sm text-gray-500">No frequencies. Timed medications will show only the taken or withheld options.</li>
              )}
            </ul>
          )}

          {frequencyError && <p className="text-sm text-red-700">{frequencyError}</p>}
          {frequencySaved && !frequencyError && (
            <p className="text-sm text-brand-primary">Saved. Open Medications to use these frequencies.</p>
          )}

          <div className="flex flex-wrap items-center gap-2">
            <Button
              type="button"
              variant="outline"
              onClick={addFrequency}
              disabled={loading || frequencyRows.length >= MAX_FREQUENCIES}
            >
              <Plus className="h-4 w-4 mr-1" />
              Add
            </Button>
            <Button
              type="button"
              variant="brand"
              onClick={() => void saveFrequencies()}
              disabled={loading || savingFrequencies}
            >
              <Save className="h-4 w-4 mr-1" />
              {savingFrequencies ? 'Saving…' : 'Save'}
            </Button>
          </div>
        </section>
      )}
    </div>
  )
}
