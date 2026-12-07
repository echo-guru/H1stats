import { Fragment, useCallback, useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AlertTriangle, Check, ChevronRight, ClipboardList, Copy, Info, Loader2, Pill, Plus, Search, X } from 'lucide-react'
import {
  applyClassOrder,
  categoryForMedication,
  DEFAULT_FREQUENCIES,
  defaultTestTypeSettings,
  FREQUENT_MEDICATIONS,
  MEDICATION_ORDER,
  MEDICATION_TEST_TYPES,
  parseTestTypeSettings,
  rankForMedication,
  type MedicationCategory,
  type MedicationTestTypeId,
  type MedicationTestTypeSettings,
} from '../data/drugClassOrder'
import { useAuth } from '../contexts/AuthContext'
import MedicationPbsInfo, { type PbsInfo } from '../components/MedicationPbsInfo'
import TimedMedicationRows from '../components/TimedMedicationRows'
import {
  addSegment,
  formatMedicationName,
  joinSegments,
  withFullStop,
  makeSegment,
  reconcileSegments,
  setTiming,
  sortSegments,
  type MedSegment,
  type MedTiming,
} from '../utils/medicationList'

type ConceptType = 'mp' | 'mpuu' | 'tp' | 'tpuu' | 'mpp' | 'tpp' | 'ctpp'

interface ConceptSummary {
  code: string
  display: string
  type: ConceptType
}

interface SearchGroup {
  type: ConceptType
  label: string
  total: number
  items: ConceptSummary[]
}

interface SearchResult {
  query: string
  groups: SearchGroup[]
}

interface Ingredient {
  name: string
  strength?: string | null
}

interface RelatedGroup {
  key: string
  label: string
  type: ConceptType
  total: number
  items: ConceptSummary[]
}

interface DrugClass {
  label: string
  term: string
}

interface ConceptDetail {
  code: string
  display: string
  fullySpecifiedName?: string | null
  type: ConceptType
  typeLabel: string
  active: boolean
  effectiveTime?: string | null
  doseForm?: string | null
  ingredients: Ingredient[]
  related: RelatedGroup[]
  drugClasses: DrugClass[]
  version?: string | null
}

interface AmtStatus {
  online: boolean
  message: string
  server: string
  version?: string | null
  authenticated: boolean
}

const PAGE_SIZE = 50
const ALL_TYPES: ConceptType[] = ['mp', 'mpuu', 'tp', 'tpuu', 'mpp', 'tpp', 'ctpp']

const TYPE_META: Record<ConceptType, { short: string; abbr: string; description: string; badge: string }> = {
  mp: {
    short: 'Medicine',
    abbr: 'MP',
    description: 'Active ingredient(s), e.g. "Metformin"',
    badge: 'bg-purple-100 text-purple-800',
  },
  mpuu: {
    short: 'Generic product',
    abbr: 'MPUU',
    description: 'Ingredient, strength and form, e.g. "Metformin 500 mg tablet"',
    badge: 'bg-sky-100 text-sky-800',
  },
  tp: {
    short: 'Brand',
    abbr: 'TP',
    description: 'A brand name, e.g. "Diabex"',
    badge: 'bg-amber-100 text-amber-800',
  },
  tpuu: {
    short: 'Branded product',
    abbr: 'TPUU',
    description: 'A brand at a specific strength and form',
    badge: 'bg-orange-100 text-orange-800',
  },
  mpp: {
    short: 'Generic pack',
    abbr: 'MPP',
    description: 'A generic product in a pack size, e.g. "Metformin 500 mg tablet, 100"',
    badge: 'bg-emerald-100 text-emerald-800',
  },
  tpp: {
    short: 'Branded pack',
    abbr: 'TPP',
    description: 'A branded product in a pack size',
    badge: 'bg-teal-100 text-teal-800',
  },
  ctpp: {
    short: 'Branded pack (container)',
    abbr: 'CTPP',
    description: 'A branded pack including its container, e.g. "bottle" or "blister pack"',
    badge: 'bg-rose-100 text-rose-800',
  },
}

function isConceptType(v: string | null): v is ConceptType {
  return v !== null && (ALL_TYPES as string[]).includes(v)
}

async function readError(res: Response): Promise<string> {
  try {
    const body = (await res.json()) as { message?: string }
    if (body.message) return body.message
  } catch {
    // fall through
  }
  return `Request failed (${res.status})`
}

/**
 * Copy text to the clipboard. The async Clipboard API only works on https or localhost, but this app is
 * often opened over plain http on the LAN, so fall back to a hidden textarea and execCommand.
 */
async function copyToClipboard(text: string): Promise<boolean> {
  try {
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(text)
      return true
    }
  } catch {
    // fall through to the legacy path
  }
  const el = document.createElement('textarea')
  el.value = text
  el.setAttribute('readonly', '')
  el.style.position = 'fixed'
  el.style.opacity = '0'
  document.body.appendChild(el)
  el.select()
  try {
    return document.execCommand('copy')
  } catch {
    return false
  } finally {
    document.body.removeChild(el)
  }
}

interface BuilderState {
  text: string
  segments: MedSegment[]
  /** The medication added most recently. Its frequency and status box is the only one shown. */
  activeId: string | null
}

const EMPTY_BUILDER: BuilderState = { text: '', segments: [], activeId: null }

function escapeRegExp(s: string): string {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

function Highlight({ text, query }: { text: string; query: string }) {
  const words = query
    .trim()
    .split(/\s+/)
    .filter((w) => w.length >= 2)
  if (words.length === 0) return <>{text}</>
  const re = new RegExp(`(${words.map(escapeRegExp).join('|')})`, 'ig')
  const parts = text.split(re)
  return (
    <>
      {parts.map((part, i) =>
        i % 2 === 1 ? (
          <mark key={i} className="bg-yellow-100 text-inherit rounded-sm">
            {part}
          </mark>
        ) : (
          <Fragment key={i}>{part}</Fragment>
        ),
      )}
    </>
  )
}

function TypeBadge({ type }: { type: ConceptType }) {
  const meta = TYPE_META[type]
  return (
    <span
      title={meta.description}
      className={`inline-block shrink-0 text-[11px] font-semibold px-1.5 py-0.5 rounded ${meta.badge}`}
    >
      {meta.abbr}
    </span>
  )
}

export default function Medications() {
  const { isAdmin, modules } = useAuth()
  const canEditCommon = isAdmin || modules.includes('administration')
  const [params, setParams] = useSearchParams()
  const q = params.get('q') ?? ''
  const selectedCode = params.get('code')
  const selectedTypeParam = params.get('ctype')
  const selectedType: ConceptType | null = isConceptType(selectedTypeParam) ? selectedTypeParam : null

  const [input, setInput] = useState(q)
  const [status, setStatus] = useState<AmtStatus | null>(null)

  const [groups, setGroups] = useState<SearchGroup[]>([])
  const [searching, setSearching] = useState(false)
  const [searchError, setSearchError] = useState<string | null>(null)
  const [loadingMore, setLoadingMore] = useState<ConceptType | null>(null)

  const [detail, setDetail] = useState<ConceptDetail | null>(null)
  const [detailLoading, setDetailLoading] = useState(false)
  const [detailError, setDetailError] = useState<string | null>(null)
  const [pbs, setPbs] = useState<PbsInfo | null>(null)
  const [pbsLoading, setPbsLoading] = useState(false)
  const [pbsError, setPbsError] = useState<string | null>(null)
  const [builder, setBuilder] = useState<BuilderState>(EMPTY_BUILDER)
  const [adding, setAdding] = useState<Set<string>>(() => new Set())
  const [builderError, setBuilderError] = useState<string | null>(null)
  const [listCopied, setListCopied] = useState(false)
  const [commonMedications, setCommonMedications] = useState<string[]>(FREQUENT_MEDICATIONS)
  const [testTypeSettings, setTestTypeSettings] = useState<MedicationTestTypeSettings[]>(() => defaultTestTypeSettings())
  const [selectedTestType, setSelectedTestType] = useState<MedicationTestTypeId>('se')
  const [frequencies, setFrequencies] = useState<string[]>(DEFAULT_FREQUENCIES)

  const activeTestType = testTypeSettings.find((t) => t.id === selectedTestType) ?? testTypeSettings[0]
  const medicationOrder: MedicationCategory[] = applyClassOrder(activeTestType?.classOrder ?? MEDICATION_ORDER.map((c) => c.label))
  const timedClasses = activeTestType?.timedClasses ?? []

  const inputRef = useRef<HTMLInputElement>(null)
  const debounceRef = useRef<number | null>(null)

  const updateParams = useCallback(
    (changes: Record<string, string | null>, replace = false) => {
      setParams(
        (prev) => {
          const next = new URLSearchParams(prev)
          for (const [k, v] of Object.entries(changes)) {
            if (v === null || v === '') next.delete(k)
            else next.set(k, v)
          }
          return next
        },
        { replace },
      )
    },
    [setParams],
  )

  useEffect(() => {
    inputRef.current?.focus()
    const controller = new AbortController()
    fetch('/api/medications/status', { signal: controller.signal })
      .then((r) => (r.ok ? (r.json() as Promise<AmtStatus>) : null))
      .then((s) => setStatus(s))
      .catch(() => undefined)
    fetch('/api/medications/settings', { signal: controller.signal })
      .then((r) =>
        r.ok
          ? (r.json() as Promise<{
              commonMedications?: unknown
              classOrder?: unknown
              frequencies?: unknown
              timedClasses?: unknown
              testTypes?: unknown
            }>)
          : null,
      )
      .then((data) => {
        if (!data) return
        if (Array.isArray(data.commonMedications)) {
          setCommonMedications(
            data.commonMedications.filter((n): n is string => typeof n === 'string' && n.trim().length > 0),
          )
        }
        if (Array.isArray(data.frequencies)) {
          setFrequencies(data.frequencies.filter((n): n is string => typeof n === 'string' && n.trim().length > 0))
        }
        if (Array.isArray(data.testTypes) && data.testTypes.length > 0) {
          setTestTypeSettings(parseTestTypeSettings(data.testTypes))
        } else {
          // Older API shape: a single class order / timed list meant SE.
          const defaults = defaultTestTypeSettings()
          const labels = Array.isArray(data.classOrder)
            ? data.classOrder.filter((n): n is string => typeof n === 'string' && n.trim().length > 0)
            : []
          const timed = Array.isArray(data.timedClasses)
            ? data.timedClasses.filter((n): n is string => typeof n === 'string')
            : defaults[0].timedClasses
          setTestTypeSettings(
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
      .catch(() => undefined)
    return () => controller.abort()
  }, [])

  // Keep the box in sync when the URL changes (back/forward, links).
  useEffect(() => {
    setInput(q)
  }, [q])

  // Search every AMT type whenever the committed query changes.
  useEffect(() => {
    const query = q.trim()
    if (query.length < 2) {
      setGroups([])
      setSearchError(null)
      setSearching(false)
      return
    }
    const controller = new AbortController()
    setSearching(true)
    setSearchError(null)
    const qs = new URLSearchParams({ q: query, limit: '10' })
    fetch(`/api/medications/search?${qs}`, { signal: controller.signal })
      .then(async (res) => {
        if (!res.ok) throw new Error(await readError(res))
        return (await res.json()) as SearchResult
      })
      .then((data) => setGroups(data.groups))
      .catch((e: unknown) => {
        if (e instanceof DOMException && e.name === 'AbortError') return
        setGroups([])
        setSearchError(e instanceof Error ? e.message : 'Search failed')
      })
      .finally(() => {
        if (!controller.signal.aborted) setSearching(false)
      })
    return () => controller.abort()
  }, [q])

  // Load the selected concept.
  useEffect(() => {
    if (!selectedCode) {
      setDetail(null)
      setDetailError(null)
      return
    }
    const controller = new AbortController()
    setDetailLoading(true)
    setDetailError(null)
    const qs = selectedType ? `?type=${selectedType}` : ''
    fetch(`/api/medications/${encodeURIComponent(selectedCode)}${qs}`, { signal: controller.signal })
      .then(async (res) => {
        if (!res.ok) throw new Error(await readError(res))
        return (await res.json()) as ConceptDetail
      })
      .then((d) => setDetail(d))
      .catch((e: unknown) => {
        if (e instanceof DOMException && e.name === 'AbortError') return
        setDetail(null)
        setDetailError(e instanceof Error ? e.message : 'Could not load medicine')
      })
      .finally(() => {
        if (!controller.signal.aborted) setDetailLoading(false)
      })
    return () => controller.abort()
  }, [selectedCode, selectedType])

  // PBS (ATC class and PBS uses) for the selected concept. Loaded separately so the AMT details never wait for it.
  useEffect(() => {
    setPbs(null)
    setPbsError(null)
    if (!selectedCode) {
      setPbsLoading(false)
      return
    }
    const controller = new AbortController()
    setPbsLoading(true)
    const qs = selectedType ? `?type=${selectedType}` : ''
    fetch(`/api/medications/${encodeURIComponent(selectedCode)}/pbs${qs}`, { signal: controller.signal })
      .then(async (res) => {
        if (!res.ok) throw new Error(await readError(res))
        return (await res.json()) as PbsInfo
      })
      .then((info) => setPbs(info))
      .catch((e: unknown) => {
        if (e instanceof DOMException && e.name === 'AbortError') return
        setPbsError(e instanceof Error ? e.message : 'Could not load PBS information')
      })
      .finally(() => {
        if (!controller.signal.aborted) setPbsLoading(false)
      })
    return () => controller.abort()
  }, [selectedCode, selectedType])

  const commitQuery = (value: string, replace = true) => {
    updateParams({ q: value.trim() || null }, replace)
  }

  const onInputChange = (value: string) => {
    setInput(value)
    if (debounceRef.current) window.clearTimeout(debounceRef.current)
    debounceRef.current = window.setTimeout(() => commitQuery(value), 350)
  }

  const clearAll = () => {
    if (debounceRef.current) window.clearTimeout(debounceRef.current)
    setInput('')
    updateParams({ q: null, code: null, ctype: null })
    inputRef.current?.focus()
  }

  const selectConcept = (c: { code: string; type: ConceptType }) => {
    updateParams({ code: c.code, ctype: c.type })
  }

  const loadMore = async (type: ConceptType) => {
    const group = groups.find((g) => g.type === type)
    if (!group || loadingMore) return
    setLoadingMore(type)
    try {
      const qs = new URLSearchParams({
        q: q.trim(),
        type,
        offset: String(group.items.length),
        limit: String(PAGE_SIZE),
      })
      const res = await fetch(`/api/medications/search?${qs}`)
      if (!res.ok) throw new Error(await readError(res))
      const data = (await res.json()) as SearchResult
      const more = data.groups.find((g) => g.type === type)?.items ?? data.groups[0]?.items ?? []
      setGroups((prev) =>
        prev.map((g) => (g.type === type ? { ...g, items: [...g.items, ...more] } : g)),
      )
    } catch (e) {
      setSearchError(e instanceof Error ? e.message : 'Could not load more results')
    } finally {
      setLoadingMore(null)
    }
  }

  // ----- Medication list (sentence builder) -----

  const isInList = (code: string) => builder.segments.some((s) => s.codes.includes(code))

  const frequentInList = (name: string) => {
    const needle = name.trim().toLowerCase()
    return builder.segments.some((s) => s.text.toLowerCase().includes(needle) || s.name.toLowerCase().includes(needle))
  }

  /** Medications in a timed class get frequency and taken/withheld options. */
  const isTimed = (classes: { label: string; term: string }[], names: string[]) => {
    const category = categoryForMedication(classes, names, medicationOrder)
    return !!category && timedClasses.includes(category.label)
  }

  /**
   * Apply a test type's class order and timed ticks to the current list: re-rank every known medication and
   * refresh which ones are timed. Free-text pieces with no original name keep their place.
   */
  const selectTestType = (id: MedicationTestTypeId) => {
    if (id === selectedTestType) return
    const settings = testTypeSettings.find((t) => t.id === id) ?? defaultTestTypeSettings().find((t) => t.id === id)
    if (!settings) return
    const order = applyClassOrder(settings.classOrder)
    const timed = settings.timedClasses
    setSelectedTestType(id)
    setBuilder((prev) => {
      if (prev.segments.length === 0) return prev
      const segments = sortSegments(
        prev.segments.map((seg) => {
          if (!seg.name) return seg
          const rank = rankForMedication([], [seg.name], order)
          const category = categoryForMedication([], [seg.name], order)
          const nextTimed = !!category && timed.includes(category.label)
          return { ...seg, rank, timed: nextTimed }
        }),
      )
      return { ...prev, segments, text: joinSegments(segments) }
    })
  }

  const addFrequent = (name: string) => {
    if (frequentInList(name)) return
    setBuilderError(null)
    const rank = rankForMedication([], [name], medicationOrder)
    const timed = isTimed([], [name])
    const added = makeSegment(name, [], rank, timed)
    setBuilder((prev) => {
      const needle = name.trim().toLowerCase()
      if (prev.segments.some((s) => s.text.toLowerCase().includes(needle))) return prev
      const segments = addSegment(prev.segments, added)
      return { segments, text: joinSegments(segments), activeId: added.id }
    })
  }

  const fetchDetail = async (code: string, type: ConceptType): Promise<ConceptDetail> => {
    if (detail && detail.code === code) return detail
    const res = await fetch(`/api/medications/${encodeURIComponent(code)}?type=${type}`)
    if (!res.ok) throw new Error(await readError(res))
    return (await res.json()) as ConceptDetail
  }

  const addConcept = async (concept: { code: string; type: ConceptType }) => {
    if (isInList(concept.code) || adding.has(concept.code)) return
    setBuilderError(null)
    setAdding((prev) => new Set(prev).add(concept.code))
    try {
      const d = await fetchDetail(concept.code, concept.type)
      let name = d.display
      let classes = d.drugClasses
      const codes = [concept.code]

      // Packs are added as the product inside them (a list of medicines does not want pack sizes), and
      // brands carry no class of their own, so take both from the related unit-of-use product.
      const isPack = d.type === 'mpp' || d.type === 'tpp' || d.type === 'ctpp'
      const matchNames = [d.display, ...d.ingredients.map((i) => i.name)]
      if (isPack || d.type === 'tp') {
        const group = d.related.find((g) => g.type === 'tpuu' || g.type === 'mpuu')
        const unit = group?.items[0]
        if (group && unit) {
          const unitDetail = await fetchDetail(unit.code, group.type)
          classes = [...classes, ...unitDetail.drugClasses]
          matchNames.push(unitDetail.display, ...unitDetail.ingredients.map((i) => i.name))
          // Only a pack is added *as* its unit-of-use product. For a brand the unit is just where the class
          // came from, so it must not be shown as "already added".
          if (isPack) {
            codes.push(unit.code)
            name = unitDetail.display
          }
        }
      }

      const text = formatMedicationName(name)
      const rank = rankForMedication(classes, matchNames, medicationOrder)
      const timed = isTimed(classes, matchNames)
      const added = makeSegment(text, codes, rank, timed)
      setBuilder((prev) => {
        if (prev.segments.some((s) => codes.some((c) => s.codes.includes(c)))) return prev
        const segments = addSegment(prev.segments, added)
        return { segments, text: joinSegments(segments), activeId: added.id }
      })
    } catch (e) {
      setBuilderError(e instanceof Error ? e.message : 'Could not add medication')
    } finally {
      setAdding((prev) => {
        const next = new Set(prev)
        next.delete(concept.code)
        return next
      })
    }
  }

  const onBuilderTextChange = (value: string) => {
    setBuilder((prev) => ({
      ...prev,
      text: value,
      segments: reconcileSegments(value, prev.segments, frequencies),
    }))
  }

  /** Set the frequency and/or status of one timed medication from its chips. */
  const updateTiming = (id: string, patch: Partial<MedTiming>) => {
    setBuilder((prev) => {
      const segments = prev.segments.map((s) => (s.id === id ? setTiming(s, patch) : s))
      return { ...prev, segments, text: joinSegments(segments) }
    })
  }

  /** Mark every timed medication with this frequency as taken. Withheld ones are left alone. */
  const markAllTaken = (frequency: string) => {
    setBuilder((prev) => {
      const segments = prev.segments.map((s) =>
        s.timed && s.frequency === frequency && s.status === null ? setTiming(s, { status: 'taken' }) : s,
      )
      return { ...prev, segments, text: joinSegments(segments) }
    })
  }

  const clearBuilder = () => {
    setBuilder(EMPTY_BUILDER)
    setBuilderError(null)
  }

  const copyList = async () => {
    if (!builder.text.trim()) return
    if (await copyToClipboard(withFullStop(builder.text))) {
      setListCopied(true)
      window.setTimeout(() => setListCopied(false), 1500)
    } else {
      setBuilderError('Could not copy automatically. Select the text and press Ctrl+C.')
    }
  }

  const addIconButton = (item: { code: string; type: ConceptType }) => {
    const inList = isInList(item.code)
    const busy = adding.has(item.code)
    return (
      <button
        type="button"
        disabled={inList || busy}
        onClick={() => void addConcept(item)}
        title={inList ? 'Already in the medication list' : 'Add to medication list'}
        aria-label={inList ? 'Already in the medication list' : 'Add to medication list'}
        className="shrink-0 px-3 border-l border-gray-100 text-brand-primary hover:bg-brand-primary hover:text-white disabled:text-gray-400 disabled:hover:bg-transparent disabled:hover:text-gray-400"
      >
        {busy ? (
          <Loader2 className="h-4 w-4 animate-spin" />
        ) : inList ? (
          <Check className="h-4 w-4" />
        ) : (
          <Plus className="h-4 w-4" />
        )}
      </button>
    )
  }

  const hasResults = groups.some((g) => g.items.length > 0)

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <Pill className="h-8 w-8 text-brand-primary" />
          <div>
            <h2 className="text-2xl font-semibold text-brand-accent">Medications</h2>
          </div>
        </div>
        {status && (
          <span
            className={`inline-flex items-center gap-1.5 text-xs px-2.5 py-1 rounded-full border ${
              status.online
                ? 'bg-green-50 text-green-800 border-green-200'
                : 'bg-red-50 text-red-800 border-red-200'
            }`}
            title={`${status.server}${status.authenticated ? ' (authenticated)' : ''}`}
          >
            <span className={`h-2 w-2 rounded-full ${status.online ? 'bg-green-500' : 'bg-red-500'}`} />
            {status.online
              ? `AMT release ${status.version ?? 'unknown'}`
              : 'AMT server unavailable'}
          </span>
        )}
      </div>

      {status && !status.online && (
        <div className="flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-800">
          <AlertTriangle className="h-4 w-4 mt-0.5 shrink-0" />
          <span>{status.message}</span>
        </div>
      )}

      <section
        aria-label="Medication list"
        className="bg-white rounded-lg border border-brand-primary-border shadow-sm p-4 space-y-2"
      >
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 className="flex items-center gap-2 text-sm font-semibold text-brand-primary">
            <ClipboardList className="h-4 w-4" />
            Medication list
            {builder.segments.length > 0 && (
              <span className="text-xs font-normal text-gray-500">
                {builder.segments.length} {builder.segments.length === 1 ? 'medication' : 'medications'}
              </span>
            )}
          </h3>
          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void copyList()}
              disabled={!builder.text.trim()}
              title="Copy to clipboard"
              aria-label="Copy medication list to clipboard"
              className="inline-flex items-center gap-1.5 text-sm px-3 py-1.5 rounded-md border border-brand-primary text-brand-primary hover:bg-brand-primary hover:text-white disabled:opacity-40 disabled:hover:bg-transparent disabled:hover:text-brand-primary transition-colors"
            >
              {listCopied ? <Check className="h-4 w-4" /> : <Copy className="h-4 w-4" />}
              {listCopied ? 'Copied' : 'Copy'}
            </button>
            <button
              type="button"
              onClick={clearBuilder}
              disabled={!builder.text}
              className="inline-flex items-center gap-1 text-sm px-3 py-1.5 rounded-md border border-gray-300 text-gray-600 hover:bg-gray-50 disabled:opacity-40"
            >
              <X className="h-4 w-4" />
              Clear
            </button>
          </div>
        </div>

        <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Test type">
          <span className="text-xs font-medium text-gray-500">Test type</span>
          {MEDICATION_TEST_TYPES.map((t) => {
            const active = selectedTestType === t.id
            return (
              <button
                key={t.id}
                type="button"
                aria-pressed={active}
                onClick={() => selectTestType(t.id)}
                className={`text-xs px-2.5 py-1 rounded-full border transition-colors ${
                  active
                    ? 'bg-brand-primary text-white border-brand-primary'
                    : 'bg-white text-gray-700 border-gray-300 hover:border-brand-primary hover:text-brand-primary'
                }`}
              >
                {t.label}
              </button>
            )
          })}
        </div>

        <textarea
          value={builder.text}
          onChange={(e) => onBuilderTextChange(e.target.value)}
          rows={Math.min(8, Math.max(3, Math.ceil(builder.text.length / 100)))}
          placeholder="Press + on a medication to add it here. Medications are separated by commas and ordered by drug class. You can edit this text, for example to add when a medication was last taken."
          className="w-full border border-gray-300 rounded-lg px-3 py-2 text-sm leading-relaxed focus:outline-none focus:ring-2 focus:ring-brand-primary resize-y"
          spellCheck={false}
          aria-label="Medication list text"
        />

        <TimedMedicationRows
          timedSegments={builder.segments.filter((s) => s.timed)}
          activeSegment={builder.segments.find((s) => s.id === builder.activeId && s.timed) ?? null}
          frequencies={frequencies}
          onChange={updateTiming}
          onMarkAllTaken={markAllTaken}
        />

        <div>
          <div className="flex items-center gap-2 mb-1.5">
            <p className="text-xs font-medium text-gray-500">Common</p>
            {canEditCommon && (
              <Link to="/admin/medications" className="text-xs text-brand-primary hover:text-brand-accent">
                Edit
              </Link>
            )}
          </div>
          <div className="flex flex-wrap gap-1.5">
            {commonMedications.map((name) => {
              const inList = frequentInList(name)
              return (
                <button
                  key={name}
                  type="button"
                  onClick={() => addFrequent(name)}
                  disabled={inList}
                  aria-label={inList ? `${name} already in the medication list` : `Add ${name} to the medication list`}
                  className={`inline-flex items-center gap-1 text-xs px-2.5 py-1 rounded-full border transition-colors ${
                    inList
                      ? 'bg-brand-primary/10 text-brand-primary border-brand-primary/30'
                      : 'bg-white text-gray-700 border-gray-300 hover:border-brand-primary hover:text-brand-primary'
                  } disabled:cursor-default`}
                >
                  {inList ? <Check className="h-3 w-3" /> : <Plus className="h-3 w-3" />}
                  {name}
                </button>
              )
            })}
          </div>
        </div>

        {builderError && (
          <p className="flex items-start gap-2 text-sm text-red-700">
            <AlertTriangle className="h-4 w-4 mt-0.5 shrink-0" />
            {builderError}
          </p>
        )}

      </section>

      <div className="bg-white rounded-lg border border-brand-primary-border shadow-sm p-4">
        <div className="relative">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 h-4 w-4 text-gray-400" />
          <input
            ref={inputRef}
            type="text"
            value={input}
            onChange={(e) => onInputChange(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                if (debounceRef.current) window.clearTimeout(debounceRef.current)
                commitQuery(input)
              }
              if (e.key === 'Escape') clearAll()
            }}
            placeholder="Search e.g. metformin 500, Augmentin Duo, amoxicillin suspension"
            aria-label="Search medications"
            className="w-full border border-gray-300 rounded-lg pl-9 pr-9 py-2.5 text-sm focus:outline-none focus:ring-2 focus:ring-brand-primary"
            autoComplete="off"
            spellCheck={false}
          />
          {(input || selectedCode) && (
            <button
              type="button"
              onClick={clearAll}
              className="absolute right-2 top-1/2 -translate-y-1/2 text-gray-400 hover:text-gray-700"
              aria-label="Clear search"
            >
              <X className="h-4 w-4" />
            </button>
          )}
        </div>
      </div>

      {(q.trim().length >= 2 || selectedCode) && (
      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.15fr)] items-start">
        {/* Results */}
        <section aria-label="Search results" className="space-y-4">
          {searching && (
            <p className="flex items-center gap-2 text-sm text-gray-500">
              <Loader2 className="h-4 w-4 animate-spin" /> Searching…
            </p>
          )}

          {searchError && (
            <div className="flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-800">
              <AlertTriangle className="h-4 w-4 mt-0.5 shrink-0" />
              <span>{searchError}</span>
            </div>
          )}

          {q.trim().length >= 2 && !searching && !searchError && !hasResults && (
            <div className="bg-white rounded-lg border border-gray-200 p-6 text-sm text-gray-600">
              No AMT concepts match “{q}”.
            </div>
          )}

          {groups.map((group) => {
            if (group.items.length === 0) return null
            const meta = TYPE_META[group.type]
            const more = group.total - group.items.length
            return (
              <div key={group.type} className="bg-white rounded-lg border border-gray-200 shadow-sm overflow-hidden">
                <div className="flex items-center justify-between gap-2 px-4 py-2 bg-brand-primary-light border-b border-brand-primary-border">
                  <div className="flex items-center gap-2 min-w-0">
                    <TypeBadge type={group.type} />
                    <h3 className="text-sm font-semibold text-brand-primary truncate">{meta.short}</h3>
                  </div>
                  <span className="text-xs text-gray-600 shrink-0">{group.total.toLocaleString()} found</span>
                </div>
                <ul>
                  {group.items.map((item) => {
                    const active = item.code === selectedCode
                    return (
                      <li key={item.code} className="border-b border-gray-100 last:border-0">
                        <div
                          className={`flex items-stretch transition-colors ${
                            active ? 'bg-brand-primary-light' : 'hover:bg-gray-50'
                          }`}
                        >
                          <button
                            type="button"
                            onClick={() => selectConcept(item)}
                            className="flex-1 min-w-0 flex items-center justify-between gap-2 text-left px-4 py-2 text-sm"
                          >
                            <span className={active ? 'font-semibold text-brand-accent' : 'text-gray-900'}>
                              <Highlight text={item.display} query={q} />
                            </span>
                            <ChevronRight className="h-4 w-4 text-gray-300 shrink-0" />
                          </button>
                          {addIconButton(item)}
                        </div>
                      </li>
                    )
                  })}
                </ul>
                {more > 0 && (
                  <div className="px-4 py-2 bg-gray-50 border-t border-gray-100">
                    <button
                      type="button"
                      onClick={() => void loadMore(group.type)}
                      disabled={loadingMore !== null}
                      className="text-sm text-brand-primary hover:text-brand-accent disabled:opacity-60"
                    >
                      {loadingMore === group.type
                        ? 'Loading…'
                        : `Load more (${more.toLocaleString()} remaining)`}
                    </button>
                  </div>
                )}
              </div>
            )
          })}
        </section>

        {/* Detail */}
        <section aria-label="Medicine detail" className="lg:sticky lg:top-4">
          {!selectedCode && (
            <div className="bg-white rounded-lg border border-dashed border-gray-300 p-8 text-center text-sm text-gray-500">
              Select a result to see its ingredients, strength, form and related products.
            </div>
          )}

          {selectedCode && detailLoading && !detail && (
            <p className="flex items-center gap-2 text-sm text-gray-500">
              <Loader2 className="h-4 w-4 animate-spin" /> Loading…
            </p>
          )}

          {selectedCode && detailError && (
            <div className="flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-800">
              <AlertTriangle className="h-4 w-4 mt-0.5 shrink-0" />
              <span>{detailError}</span>
            </div>
          )}

          {selectedCode && detail && !detailError && (
            <article
              className={`bg-white rounded-lg border border-brand-primary-border shadow-sm transition-opacity ${
                detailLoading ? 'opacity-60' : ''
              }`}
            >
              <header className="p-5 border-b border-gray-100 space-y-2">
                <div className="flex items-start justify-between gap-3">
                  <div className="flex items-center gap-2 flex-wrap">
                    <TypeBadge type={detail.type} />
                    <span className="text-xs text-gray-500">{TYPE_META[detail.type].short}</span>
                    {!detail.active && (
                      <span className="text-xs font-medium bg-red-100 text-red-800 px-2 py-0.5 rounded">Inactive</span>
                    )}
                  </div>
                  <button
                    type="button"
                    onClick={() => void addConcept({ code: detail.code, type: detail.type })}
                    disabled={isInList(detail.code) || adding.has(detail.code)}
                    className="shrink-0 inline-flex items-center gap-1.5 text-sm font-medium px-3 py-1.5 rounded-md bg-brand-primary text-white hover:bg-brand-primary-hover disabled:bg-gray-200 disabled:text-gray-500"
                  >
                    {adding.has(detail.code) ? (
                      <Loader2 className="h-4 w-4 animate-spin" />
                    ) : isInList(detail.code) ? (
                      <Check className="h-4 w-4" />
                    ) : (
                      <Plus className="h-4 w-4" />
                    )}
                    {isInList(detail.code) ? 'In list' : 'Add to list'}
                  </button>
                </div>
                <h3 className="text-xl font-semibold text-brand-accent leading-snug">{detail.display}</h3>
              </header>

              <dl className="p-5 grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm border-b border-gray-100">
                {detail.doseForm && (
                  <>
                    <dt className="text-gray-500">Dose form</dt>
                    <dd className="text-gray-900">{detail.doseForm}</dd>
                  </>
                )}
                {detail.fullySpecifiedName && (
                  <>
                    <dt className="text-gray-500">Full name</dt>
                    <dd className="text-gray-900">{detail.fullySpecifiedName}</dd>
                  </>
                )}
                {detail.effectiveTime && (
                  <>
                    <dt className="text-gray-500">Last changed</dt>
                    <dd className="text-gray-900">{detail.effectiveTime}</dd>
                  </>
                )}
              </dl>

              {detail.drugClasses.length > 0 && (
                <div className="p-5 border-b border-gray-100">
                  <h4 className="text-sm font-semibold text-brand-primary mb-2">Drug class</h4>
                  <ul className="flex flex-wrap gap-1.5">
                    {detail.drugClasses.map((c) => (
                      <li
                        key={c.term}
                        title={c.term}
                        className="text-xs font-medium bg-brand-primary-light text-brand-primary border border-brand-primary-border px-2 py-0.5 rounded-full"
                      >
                        {c.label}
                      </li>
                    ))}
                  </ul>
                </div>
              )}

              {detail.drugClasses.length === 0 && (detail.type === 'mp' || detail.type === 'mpuu') && (
                <div className="px-5 py-3 border-b border-gray-100 text-xs text-gray-500">
                  No drug class is recorded in AMT for this medicine.
                </div>
              )}

              <MedicationPbsInfo
                pbs={pbs}
                loading={pbsLoading}
                error={pbsError}
                tgaTerm={
                  detail.type === 'mp' || detail.ingredients.length === 0
                    ? detail.display
                    : detail.ingredients[0].name
                }
              />

              {detail.ingredients.length > 0 && (
                <div className="p-5 border-b border-gray-100">
                  <h4 className="text-sm font-semibold text-brand-primary mb-2">Active ingredients and strength</h4>
                  <table className="w-full text-sm">
                    <thead>
                      <tr className="text-left text-xs text-gray-500 border-b border-gray-200">
                        <th className="py-1 pr-4 font-medium">Ingredient</th>
                        <th className="py-1 font-medium">Strength</th>
                      </tr>
                    </thead>
                    <tbody>
                      {detail.ingredients.map((ing) => (
                        <tr key={`${ing.name}-${ing.strength ?? ''}`} className="border-b border-gray-100 last:border-0">
                          <td className="py-1.5 pr-4 text-gray-900">{ing.name}</td>
                          <td className="py-1.5 text-gray-900">{ing.strength ?? '—'}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}

              {detail.related.map((group) => (
                <div key={group.key} className="p-5 border-b border-gray-100 last:border-0">
                  <h4 className="text-sm font-semibold text-brand-primary mb-2 flex items-center gap-2">
                    {group.label}
                    <span className="text-xs font-normal text-gray-500">
                      {group.total > group.items.length
                        ? `showing ${group.items.length} of ${group.total.toLocaleString()}`
                        : group.total.toLocaleString()}
                    </span>
                  </h4>
                  <ul className="max-h-64 overflow-y-auto rounded border border-gray-100 divide-y divide-gray-100">
                    {group.items.map((item) => (
                      <li key={item.code}>
                        <button
                          type="button"
                          onClick={() => selectConcept({ code: item.code, type: group.type })}
                          className="w-full flex items-center justify-between gap-2 text-left px-3 py-1.5 text-sm text-gray-900 hover:bg-brand-primary-light"
                        >
                          <span>{item.display}</span>
                          <ChevronRight className="h-4 w-4 text-gray-300 shrink-0" />
                        </button>
                      </li>
                    ))}
                  </ul>
                </div>
              ))}

              <footer className="p-4 bg-gray-50 rounded-b-lg flex items-start gap-2 text-xs text-gray-600">
                <Info className="h-4 w-4 shrink-0 mt-0.5 text-brand-primary" />
                <p>
                  AMT identifies medicines, strengths, forms, brands and packs
                  {detail.version ? ` (release ${detail.version})` : ''}. It does not include dosing,
                  contraindications or interactions. PBS uses are subsidy criteria and may not cover every approved
                  indication; the TGA Product Information has the full approved indications. Consult an approved
                  prescribing reference for clinical decisions.
                </p>
              </footer>
            </article>
          )}
        </section>
      </div>
      )}
    </div>
  )
}
