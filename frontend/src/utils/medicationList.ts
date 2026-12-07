/**
 * Logic for the Medication list sentence builder.
 *
 * The sentence is plain, editable text: medications separated by commas. Behind it we keep a list of
 * segments (one per comma-separated piece) so that newly added medications can be slotted in by drug
 * class even after the tech has edited the text, e.g. added "(took this morning)".
 *
 * Timed medications (for example beta blockers) also carry a frequency (Mane, BD, Nocte) and a status
 * (taken or withheld). Those are written at the end of the piece, e.g. "Betaloc 200mg BD (taken)", and are
 * read back from the text if the tech edits it by hand.
 */

export type MedStatus = 'taken' | 'withheld'

export interface MedSegment {
  id: string
  /** The text currently in the sentence for this piece (may include the tech's edits). */
  text: string
  /** The text as first added; used to recognise this piece after the tech edits around it. */
  name: string
  /** AMT codes this piece stands for (used to show "already added"). Empty for typed-in text. */
  codes: string[]
  /** Sort rank from drug class (lower sorts first); null for text the tech typed themselves. */
  rank: number | null
  /** True for medications in a timed class: they get frequency and status options. */
  timed: boolean
  /** Frequency label, e.g. "BD". Null when none is recorded (including name-only entries). */
  frequency: string | null
  /** Taken or withheld. Null when none is recorded. */
  status: MedStatus | null
  /**
   * When the dose was taken, in the tech's words, e.g. "mane" or "Mon 30 Nov". With a taken status it reads
   * "taken this mane"; with withheld it reads "taken last mane". Null when not recorded.
   */
  when: string | null
}

export interface MedTiming {
  frequency: string | null
  status: MedStatus | null
  when: string | null
}

let nextId = 0
const newId = () => `seg-${++nextId}`

export function makeSegment(text: string, codes: string[], rank: number | null, timed = false): MedSegment {
  return { id: newId(), text, name: text, codes, rank, timed, frequency: null, status: null, when: null }
}

/** A tidy "when" for the sentence: trimmed and lower case, or null if blank. */
function cleanWhen(when: string | null | undefined): string | null {
  const value = when?.trim().toLowerCase() ?? ''
  return value.length > 0 ? value : null
}

/**
 * The status wording in brackets. Taken: "(taken)" or "(taken nocte)". Withheld: "(withheld)" or
 * "(taken last nocte)". Everything is lower case.
 */
function statusText(status: MedStatus, when: string | null): string {
  if (status === 'taken') return when ? `taken ${when}` : 'taken'
  return when ? `taken last ${when}` : 'withheld'
}

/** The suffix a segment's frequency and status add to its name, e.g. " BD (taken this mane)". */
function timingSuffix(frequency: string | null, status: MedStatus | null, when: string | null): string {
  const time = status ? cleanWhen(when) : null
  const bracket = status ? ` (${statusText(status, time)})` : ''
  return `${frequency ? ` ${frequency}` : ''}${bracket}`
}

/** The medicine text of a segment, without the frequency and status the chips add. */
export function baseText(seg: MedSegment): string {
  const suffix = timingSuffix(seg.frequency, seg.status, seg.when)
  if (suffix && seg.text.endsWith(suffix)) return seg.text.slice(0, -suffix.length)
  return seg.text
}

/**
 * Set a timed segment's frequency, status and/or when, and rewrite its text. Anything the tech typed before
 * the timing is kept. "When" only applies while there is a status, so clearing the status clears it too.
 * The "when" is stored as typed (so the box does not fight the tech while typing) and tidied in the sentence.
 */
export function setTiming(seg: MedSegment, patch: Partial<MedTiming>): MedSegment {
  const frequency = 'frequency' in patch ? patch.frequency ?? null : seg.frequency
  const status = 'status' in patch ? patch.status ?? null : seg.status
  const when = status ? ('when' in patch ? patch.when ?? null : seg.when) : null
  return {
    ...seg,
    frequency,
    status,
    when,
    text: `${baseText(seg)}${timingSuffix(frequency, status, when)}`,
  }
}

/**
 * Read a frequency, status and when from the end of a piece of text. Used after the tech edits the sentence
 * by hand, so the chips always match what the text says.
 */
export function parseTiming(piece: string, frequencies: string[]): MedTiming {
  let rest = piece.trim()
  let status: MedStatus | null = null
  let when: string | null = null

  const bracket = rest.match(/\s*\(([^()]*)\)$/)
  if (bracket) {
    const inner = bracket[1].trim().toLowerCase()
    let match: RegExpMatchArray | null
    if (inner === 'taken') {
      status = 'taken'
    } else if (inner === 'withheld') {
      status = 'withheld'
    } else if ((match = inner.match(/^taken last (.+)$/))) {
      status = 'withheld'
      when = cleanWhen(match[1])
    } else if ((match = inner.match(/^taken (?:this )?(.+)$/))) {
      // "taken nocte" is the current wording; "taken this nocte" is read too, for text written earlier.
      status = 'taken'
      when = cleanWhen(match[1])
    }
    if (status) rest = rest.slice(0, bracket.index).trimEnd()
  }

  let frequency: string | null = null
  const lower = rest.toLowerCase()
  // Longest first, so "Mane nocte" is not read as "Nocte".
  const sorted = [...frequencies].sort((a, b) => b.length - a.length)
  for (const f of sorted) {
    const label = f.trim()
    if (label && lower.endsWith(` ${label.toLowerCase()}`)) {
      frequency = label
      break
    }
  }
  return { frequency, status, when }
}

/** Dosage-form words that end an AMT name, e.g. "Betaloc 100 mg tablet" (lower case, for matching). */
const DOSAGE_FORM_WORDS = new Set([
  'tablet', 'tablets', 'capsule', 'capsules', 'injection', 'solution', 'suspension', 'powder', 'liquid',
  'cream', 'ointment', 'gel', 'drops', 'spray', 'patch', 'inhaler', 'syrup', 'emulsion', 'lozenge', 'lozenges',
  'suppository', 'sachet', 'granules', 'oral', 'for', 'orally', 'disintegrating', 'dispersible', 'chewable',
  'soluble', 'effervescent', 'film-coated', 'enteric-coated', 'modified-release', 'prolonged-release',
  'sustained-release', 'extended-release', 'controlled-release', 'eye', 'nasal', 'topical', 'vaginal',
])

/**
 * Remove dosage-form words from the end of a name: "Betaloc 100 mg tablet" becomes "Betaloc 100 mg".
 * At least one word is always kept.
 */
export function stripDosageForm(name: string): string {
  const words = name.trim().split(/\s+/)
  while (words.length > 1 && DOSAGE_FORM_WORDS.has(words[words.length - 1].toLowerCase())) words.pop()
  return words.join(' ')
}

/**
 * AMT names for liquids and some injections contain a comma ("... powder for oral liquid, 5 mL"), which
 * would be read as a separator. Move everything after the first comma into brackets. The dosage form is
 * dropped from the name itself, so "Betaloc 100 mg tablet" is listed as "Betaloc 100 mg".
 */
export function formatMedicationName(display: string): string {
  const i = display.indexOf(',')
  if (i < 0) return stripDosageForm(display)
  const rest = display.slice(i + 1).trim()
  const head = stripDosageForm(display.slice(0, i))
  return rest ? `${head} (${rest})` : head
}

/** The sentence pasted into CM2 ends with a full stop. An empty list stays empty. */
export function withFullStop(text: string): string {
  const body = text.trim()
  if (!body) return ''
  return body.endsWith('.') ? body : `${body}.`
}

/** Split on commas that are not inside (...) or [...]. Pieces are trimmed; empty pieces dropped. */
export function splitTopLevel(text: string): string[] {
  // The list's trailing full stop is punctuation, not part of the last medication.
  const source = text.replace(/\s*\.\s*$/, '')
  const pieces: string[] = []
  let depth = 0
  let current = ''
  for (const ch of source) {
    if (ch === '(' || ch === '[') depth++
    else if ((ch === ')' || ch === ']') && depth > 0) depth--

    if (ch === ',' && depth === 0) {
      pieces.push(current)
      current = ''
    } else {
      current += ch
    }
  }
  pieces.push(current)
  return pieces.map((p) => p.trim()).filter((p) => p.length > 0)
}

export function joinSegments(segments: MedSegment[]): string {
  return withFullStop(segments.map((s) => s.text).join(', '))
}

/**
 * Re-align segments with text the tech has just edited. A piece keeps its identity (and so its drug
 * class) if it still contains the original medication name; failing that, if the number of pieces is
 * unchanged, it is matched by position. Anything else becomes free text with no class of its own.
 * For timed medications the frequency and status are read back from the edited text.
 */
export function reconcileSegments(text: string, previous: MedSegment[], frequencies: string[] = []): MedSegment[] {
  const pieces = splitTopLevel(text)
  const used = new Set<number>()
  const matched: (number | null)[] = pieces.map(() => null)

  pieces.forEach((piece, i) => {
    const lower = piece.toLowerCase()
    const j = previous.findIndex(
      (seg, idx) => !used.has(idx) && seg.name.length > 0 && lower.includes(seg.name.toLowerCase()),
    )
    if (j >= 0) {
      used.add(j)
      matched[i] = j
    }
  })

  if (pieces.length === previous.length) {
    pieces.forEach((_, i) => {
      if (matched[i] === null && !used.has(i)) {
        used.add(i)
        matched[i] = i
      }
    })
  }

  return pieces.map((piece, i) => {
    const j = matched[i]
    if (j === null) return makeSegment(piece, [], null)
    const seg = previous[j]
    if (!seg.timed) return { ...seg, text: piece }
    const timing = parseTiming(piece, frequencies)
    return { ...seg, text: piece, frequency: timing.frequency, status: timing.status, when: timing.when }
  })
}

/**
 * Stable sort by drug-class rank. Text the tech typed (no rank) stays directly after whatever precedes
 * it, so notes are never pulled away from the medication they follow.
 */
export function sortSegments(segments: MedSegment[]): MedSegment[] {
  let carried = -1
  const keyed = segments.map((seg, index) => {
    const key = seg.rank ?? carried
    carried = key
    return { seg, key, index }
  })
  keyed.sort((a, b) => a.key - b.key || a.index - b.index)
  return keyed.map((k) => k.seg)
}

/** Add a medication and return the new, ordered segments. */
export function addSegment(segments: MedSegment[], segment: MedSegment): MedSegment[] {
  return sortSegments([...segments, segment])
}
