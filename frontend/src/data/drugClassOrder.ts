/**
 * Order in which medications appear in the Medication list sentence (first = listed first).
 *
 * This is the Holter / SE medication order. To re-order, move whole entries up or down. To change what
 * belongs in a category, edit its `keywords` (ingredient / medicine names) or `classes` (the "Drug class"
 * label shown on the Medications page).
 *
 * A medication goes in the first category (top to bottom) that it matches:
 *  - `keywords`: matches the START of a word in the medicine name or any of its ingredients,
 *    case-insensitive. "vitamin" matches "Vitamin D3" and "vitamins"; "apixaban" matches "Apixaban 5 mg tablet".
 *  - `classes`: matches the AMT "Drug class" label exactly (case-insensitive). AMT's class data is patchy,
 *    so keywords are what really do the work; classes just catch drugs not listed by name.
 * A medication that matches nothing goes in the category marked `fallback` ("Other prescriptions").
 */
export interface MedicationCategory {
  label: string
  keywords?: string[]
  classes?: string[]
  /** Where medications that match no other category are placed. Exactly one category should set this. */
  fallback?: boolean
}

export const MEDICATION_ORDER: MedicationCategory[] = [
  {
    label: 'Anti-coagulants',
    keywords: [
      'warfarin', 'apixaban', 'eliquis', 'rivaroxaban', 'xarelto', 'dabigatran', 'pradaxa', 'edoxaban', 'lixiana',
      'enoxaparin', 'clexane', 'heparin', 'dalteparin', 'fondaparinux',
    ],
  },
  {
    label: 'Beta-blockers',
    classes: ['Beta blocker'],
    keywords: [
      'metoprolol', 'bisoprolol', 'atenolol', 'carvedilol', 'nebivolol', 'propranolol', 'sotalol', 'labetalol',
      'oxprenolol', 'pindolol', 'acebutolol', 'nadolol', 'timolol',
    ],
  },
  {
    label: 'Calcium channel blocker (Verapamil / Diltiazem / Cardizem)',
    keywords: ['verapamil', 'diltiazem', 'cardizem', 'isoptin', 'anpec', 'veracaps'],
  },
  {
    label: 'Anti-arrhythmics',
    keywords: [
      'digoxin', 'lanoxin', 'amiodarone', 'cordarone', 'flecainide', 'tambocor', 'propafenone', 'rythmonorm',
      'dronedarone', 'multaq', 'disopyramide', 'quinidine', 'mexiletine', 'procainamide', 'ivabradine', 'procoralan',
    ],
  },
  {
    label: 'Anti-hypertensives',
    classes: ['ACE inhibitor', 'ARB (angiotensin II receptor blocker)'],
    keywords: [
      'amlodipine', 'felodipine', 'nifedipine', 'lercanidipine', 'lacidipine', 'nimodipine',
      'prazosin', 'doxazosin', 'terazosin', 'clonidine', 'moxonidine', 'methyldopa', 'hydralazine', 'minoxidil',
      'sacubitril', 'entresto', 'aliskiren',
      // ACE inhibitors / ARBs by name, in case AMT has no class for them
      'pril', 'sartan',
    ],
  },
  {
    label: 'Other anti-platelet',
    keywords: [
      'clopidogrel', 'plavix', 'iscover', 'aspirin', 'cartia', 'astrix', 'ticagrelor', 'brilinta', 'prasugrel',
      'effient', 'dipyridamole', 'persantin', 'aggrenox', 'cilostazol',
    ],
  },
  {
    label: 'Diuretics',
    keywords: [
      'furosemide', 'frusemide', 'lasix', 'spironolactone', 'aldactone', 'eplerenone', 'inspra', 'hydrochlorothiazide',
      'indapamide', 'natrilix', 'chlorthalidone', 'amiloride', 'bumetanide', 'torsemide', 'metolazone', 'chlorothiazide',
    ],
  },
  {
    label: 'Cholesterol',
    classes: ['Statin'],
    keywords: [
      'atorvastatin', 'lipitor', 'rosuvastatin', 'crestor', 'simvastatin', 'zocor', 'pravastatin', 'pravachol', 'fluvastatin',
      'pitavastatin', 'ezetimibe', 'ezetrol', 'fenofibrate', 'gemfibrozil', 'cholestyramine', 'colestipol',
      'evolocumab', 'repatha', 'alirocumab', 'praluent', 'bempedoic', 'nexletol', 'inclisiran', 'omega-3', 'fish oil',
    ],
  },
  {
    label: 'Diabetes',
    keywords: [
      'metformin', 'diabex', 'glucophage', 'gliclazide', 'glimepiride', 'glipizide', 'glibenclamide', 'pioglitazone',
      'acarbose', 'sitagliptin', 'januvia', 'linagliptin', 'trajenta', 'vildagliptin', 'saxagliptin', 'alogliptin',
      'empagliflozin', 'jardiance', 'dapagliflozin', 'forxiga', 'canagliflozin', 'ertugliflozin',
      'semaglutide', 'ozempic', 'liraglutide', 'victoza', 'dulaglutide', 'trulicity', 'exenatide', 'tirzepatide', 'mounjaro',
      'insulin',
    ],
  },
  {
    label: 'Other prescriptions',
    fallback: true,
  },
  {
    label: 'Vitamins / Minerals',
    keywords: [
      'vitamin', 'colecalciferol', 'cholecalciferol', 'calcitriol', 'ergocalciferol', 'folic', 'folate', 'cyanocobalamin',
      'thiamine', 'pyridoxine', 'riboflavin', 'niacin', 'ascorbic', 'iron', 'ferrous', 'ferric', 'magnesium', 'calcium',
      'zinc', 'selenium', 'multivitamin', 'coenzyme q10', 'ubiquinone',
    ],
  },
]

/**
 * Built-in common medications, used until Settings → Medication settings has been saved
 * and whenever that list cannot be loaded. The saved list replaces this one for everyone.
 * "Puffers" is the clinic shorthand, not an AMT name. Button order follows the saved list.
 * The sentence still sorts by MEDICATION_ORDER.
 */
export const FREQUENT_MEDICATIONS: string[] = [
  'Aspirin',
  'Rosuvastatin',
  'Ezetimibe',
  'Amlodipine',
  'Tirzepatide',
  'Telmisartan',
  'Atorvastatin',
  'Metoprolol',
  'Puffers',
]

export interface DrugClassLike {
  label: string
  term: string
}

const escapeRegex = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/** Does `keyword` appear at the start of a word in `text`? (Short stems like "pril" match anywhere in a word.) */
function keywordMatches(text: string, keyword: string): boolean {
  const k = keyword.trim().toLowerCase()
  if (!k) return false
  // "pril" / "sartan" are stems that END drug names (ramipril, losartan).
  if (k === 'pril' || k === 'sartan') return new RegExp(`${escapeRegex(k)}\\b`, 'i').test(text)
  return new RegExp(`(^|[^a-z0-9])${escapeRegex(k)}`, 'i').test(text)
}

/**
 * Reorder the built-in categories to match a saved label list. Unknown labels are ignored.
 * Categories missing from the saved list keep their built-in position at the end.
 */
export function applyClassOrder(labels: string[]): MedicationCategory[] {
  const byLabel = new Map(MEDICATION_ORDER.map((c) => [c.label.trim().toLowerCase(), c]))
  const used = new Set<string>()
  const ordered: MedicationCategory[] = []
  for (const raw of labels) {
    const key = raw.trim().toLowerCase()
    const cat = byLabel.get(key)
    if (!cat || used.has(key)) continue
    used.add(key)
    ordered.push(cat)
  }
  for (const cat of MEDICATION_ORDER) {
    const key = cat.label.trim().toLowerCase()
    if (!used.has(key)) ordered.push(cat)
  }
  return ordered
}

/**
 * The category a medication falls into: the first category (top to bottom) it matches, or the fallback.
 * `names` are the texts to match keywords against (medicine name, ingredient names, ...).
 */
export function categoryForMedication(
  classes: DrugClassLike[],
  names: string[],
  order: MedicationCategory[] = MEDICATION_ORDER,
): MedicationCategory | undefined {
  const labels = classes.map((c) => c.label.trim().toLowerCase())
  const haystack = names.filter(Boolean).join(' | ')

  for (const cat of order) {
    if (cat.fallback) continue
    if (cat.classes?.some((c) => labels.includes(c.trim().toLowerCase()))) return cat
    if (cat.keywords?.some((k) => keywordMatches(haystack, k))) return cat
  }
  return order.find((c) => c.fallback)
}

/**
 * Sort rank for a medication: the position of the first category it matches.
 * `names` are the texts to match keywords against (medicine name, ingredient names, ...).
 */
export function rankForMedication(
  classes: DrugClassLike[],
  names: string[],
  order: MedicationCategory[] = MEDICATION_ORDER,
): number {
  let fallback = order.findIndex((c) => c.fallback)
  if (fallback < 0) fallback = order.length

  const cat = categoryForMedication(classes, names, order)
  const index = cat ? order.indexOf(cat) : -1
  return index >= 0 ? index : fallback
}

/** Frequencies offered on timed medications until Medication settings has been saved. */
export const DEFAULT_FREQUENCIES: string[] = ['mane', 'BD', 'nocte']

/**
 * Categories whose medications get frequency and taken/withheld options. Labels must match the category
 * labels above. Used until Medication settings has been saved.
 */
export const DEFAULT_TIMED_CLASSES: string[] = [
  'Beta-blockers',
  'Calcium channel blocker (Verapamil / Diltiazem / Cardizem)',
  'Anti-arrhythmics',
]

/** Test types that each have their own class order and timed-class ticks. */
export type MedicationTestTypeId = 'se' | 'holter' | 'bp'

export interface MedicationTestTypeInfo {
  id: MedicationTestTypeId
  label: string
}

export const MEDICATION_TEST_TYPES: MedicationTestTypeInfo[] = [
  { id: 'se', label: 'SE' },
  { id: 'holter', label: 'Holter' },
  { id: 'bp', label: 'BP' },
]

export interface MedicationTestTypeSettings {
  id: MedicationTestTypeId
  label: string
  classOrder: string[]
  timedClasses: string[]
}

export function isMedicationTestTypeId(value: string | null | undefined): value is MedicationTestTypeId {
  return value === 'se' || value === 'holter' || value === 'bp'
}

/** Built-in SE / Holter / BP settings until Medication settings has been saved for that test type. */
export function defaultTestTypeSettings(): MedicationTestTypeSettings[] {
  const order = MEDICATION_ORDER.map((c) => c.label)
  return MEDICATION_TEST_TYPES.map((t) => ({
    id: t.id,
    label: t.label,
    classOrder: [...order],
    timedClasses: [...DEFAULT_TIMED_CLASSES],
  }))
}

/** Read the API's testTypes array (or fall back to defaults). Unknown ids are ignored. */
export function parseTestTypeSettings(raw: unknown): MedicationTestTypeSettings[] {
  const defaults = defaultTestTypeSettings()
  if (!Array.isArray(raw)) return defaults
  const byId = new Map<string, MedicationTestTypeSettings>()
  for (const item of raw) {
    if (!item || typeof item !== 'object') continue
    const row = item as {
      id?: unknown
      label?: unknown
      classOrder?: unknown
      timedClasses?: unknown
    }
    const id = typeof row.id === 'string' ? row.id : null
    if (!isMedicationTestTypeId(id)) continue
    const orderLabels = Array.isArray(row.classOrder)
      ? row.classOrder.filter((n): n is string => typeof n === 'string')
      : []
    const timed = Array.isArray(row.timedClasses)
      ? row.timedClasses.filter((n): n is string => typeof n === 'string')
      : []
    byId.set(id, {
      id,
      label:
        typeof row.label === 'string' && row.label.trim()
          ? row.label
          : MEDICATION_TEST_TYPES.find((t) => t.id === id)?.label ?? id,
      classOrder: applyClassOrder(orderLabels.length > 0 ? orderLabels : MEDICATION_ORDER.map((c) => c.label)).map(
        (c) => c.label,
      ),
      timedClasses: timed,
    })
  }
  return defaults.map((d) => byId.get(d.id) ?? d)
}
