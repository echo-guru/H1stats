/**
 * Logic for the Medication list sentence builder.
 *
 * The sentence is plain, editable text: medications separated by commas. Behind it we keep a list of
 * segments (one per comma-separated piece) so that newly added medications can be slotted in by drug
 * class even after the tech has edited the text, e.g. added "(took this morning)".
 */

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
}

let nextId = 0
const newId = () => `seg-${++nextId}`

export function makeSegment(text: string, codes: string[], rank: number | null): MedSegment {
  return { id: newId(), text, name: text, codes, rank }
}

/**
 * AMT names for liquids and some injections contain a comma ("... powder for oral liquid, 5 mL"), which
 * would be read as a separator. Move everything after the first comma into brackets.
 */
export function formatMedicationName(display: string): string {
  const i = display.indexOf(',')
  if (i < 0) return display.trim()
  const rest = display.slice(i + 1).trim()
  return rest ? `${display.slice(0, i).trim()} (${rest})` : display.slice(0, i).trim()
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
 */
export function reconcileSegments(text: string, previous: MedSegment[]): MedSegment[] {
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
    return { ...previous[j], text: piece }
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
