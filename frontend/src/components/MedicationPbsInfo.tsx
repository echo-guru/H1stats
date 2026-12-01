import { AlertTriangle, ChevronRight, ExternalLink, Loader2 } from 'lucide-react'

export interface PbsAtcLevel {
  code: string
  description: string
}

export interface PbsAtc {
  code: string
  description: string
  path: PbsAtcLevel[]
}

export interface PbsIndication {
  condition: string
  qualifier?: string | null
  authority: string
  text?: string | null
  items: number
}

export interface PbsStatus {
  keyConfigured: boolean
  dataLoaded: boolean
  importing: boolean
  schedule?: string | null
  importedUtc?: string | null
  progress?: string | null
  error?: string | null
}

export interface PbsInfo {
  status: PbsStatus
  listed: boolean
  itemCount: number
  atc: PbsAtc[]
  benefits: string[]
  indications: PbsIndication[]
}

/** TGA ARTG search (links through to each product's Product Information and CMI where published). */
export function tgaSearchUrl(term: string): string {
  return `https://www.tga.gov.au/resources/artg?keywords=${encodeURIComponent(term)}`
}

/** ATC often repeats a description on adjacent levels (e.g. C07 and C07A); show it once, keeping the deeper code. */
function collapseLevels(path: PbsAtcLevel[]): PbsAtcLevel[] {
  const result: PbsAtcLevel[] = []
  for (const level of path) {
    const last = result[result.length - 1]
    if (last && last.description.toLowerCase() === level.description.toLowerCase()) result[result.length - 1] = level
    else result.push(level)
  }
  return result
}

function formatSchedule(schedule?: string | null): string | null {
  if (!schedule) return null
  const d = new Date(schedule)
  return Number.isNaN(d.getTime())
    ? schedule
    : d.toLocaleDateString('en-AU', { day: 'numeric', month: 'long', year: 'numeric' })
}

interface Props {
  pbs: PbsInfo | null
  loading: boolean
  error: string | null
  /** Search term for the TGA Product Information link (usually the active ingredient). */
  tgaTerm: string
}

/**
 * ATC classification and PBS-subsidised uses for the selected medicine, plus a link to the TGA Product
 * Information, which is the only source of the full approved indications.
 */
export default function MedicationPbsInfo({ pbs, loading, error, tgaTerm }: Props) {
  const status = pbs?.status
  const schedule = formatSchedule(status?.schedule)

  return (
    <>
      <div className="p-5 border-b border-gray-100 space-y-4">
        <h4 className="text-sm font-semibold text-brand-primary">Therapeutic class and PBS uses</h4>

        {loading && !pbs && (
          <p className="flex items-center gap-2 text-sm text-gray-500">
            <Loader2 className="h-4 w-4 animate-spin" /> Loading PBS information…
          </p>
        )}

        {error && (
          <p className="flex items-start gap-2 text-sm text-red-800">
            <AlertTriangle className="h-4 w-4 mt-0.5 shrink-0" />
            <span>{error}</span>
          </p>
        )}

        {status && !status.dataLoaded && (
          <p className="text-sm text-gray-600">
            {status.importing
              ? `PBS data is being downloaded for the first time${status.progress ? ` (${status.progress})` : ''}. This can take a while; check back later.`
              : status.keyConfigured
                ? 'PBS data has not been downloaded yet.'
                : 'PBS data is not set up. An administrator needs to add a PBS subscription key (PBS_SUBSCRIPTION_KEY).'}
            {status.error && <span className="block mt-1 text-red-700">Last attempt failed: {status.error}</span>}
          </p>
        )}

        {pbs && status?.dataLoaded && (
          <>
            {pbs.atc.length > 0 ? (
              <div>
                <p className="text-xs font-medium text-gray-500 mb-1.5">ATC classification (WHO, as used by the PBS)</p>
                <ul className="space-y-2">
                  {pbs.atc.map((a) => (
                    <li key={a.code} className="text-sm">
                      <p className="flex flex-wrap items-center gap-x-1 gap-y-0.5 text-gray-900">
                        {collapseLevels(a.path).map((level, i, levels) => (
                          <span key={level.code} className="inline-flex items-center gap-1">
                            {i > 0 && <ChevronRight className="h-3 w-3 text-gray-400" aria-hidden="true" />}
                            <span title={level.code} className={i === levels.length - 1 ? 'font-medium' : 'text-gray-600'}>
                              {level.description}
                            </span>
                          </span>
                        ))}
                        {a.path.length === 0 && <span className="font-medium">{a.description}</span>}
                      </p>
                      <p className="text-xs text-gray-500 mt-0.5">ATC code {a.code}</p>
                    </li>
                  ))}
                </ul>
              </div>
            ) : (
              <p className="text-sm text-gray-600">No ATC class found in the PBS schedule for this medicine.</p>
            )}

            {pbs.listed ? (
              <div>
                <p className="text-xs font-medium text-gray-500 mb-1.5">
                  PBS-subsidised uses
                  {pbs.itemCount > 0 && ` (${pbs.itemCount} PBS listing${pbs.itemCount === 1 ? '' : 's'})`}
                </p>
                {pbs.benefits.length > 0 && (
                  <ul className="flex flex-wrap gap-1.5 mb-2">
                    {pbs.benefits.map((b) => (
                      <li
                        key={b}
                        className="text-xs font-medium bg-gray-100 text-gray-700 border border-gray-200 px-2 py-0.5 rounded-full"
                      >
                        {b}
                      </li>
                    ))}
                  </ul>
                )}
                {pbs.indications.length > 0 ? (
                  <ul className="rounded border border-gray-100 divide-y divide-gray-100">
                    {pbs.indications.map((ind) => (
                      <li key={`${ind.condition}|${ind.qualifier ?? ''}|${ind.authority}`} className="px-3 py-2 text-sm">
                        <details>
                          <summary className="cursor-pointer text-gray-900 marker:text-gray-400">
                            <span className="font-medium">{ind.condition}</span>
                            {ind.qualifier && <span className="text-gray-600"> ({ind.qualifier})</span>}
                            <span className="ml-2 text-xs text-gray-500">{ind.authority}</span>
                          </summary>
                          {ind.text && <p className="mt-2 text-xs leading-relaxed text-gray-700">{ind.text}</p>}
                        </details>
                      </li>
                    ))}
                  </ul>
                ) : (
                  <p className="text-sm text-gray-600">
                    {pbs.benefits.some((b) => b.toLowerCase() === 'unrestricted')
                      ? 'Unrestricted PBS benefit: no indication criteria apply.'
                      : 'No restriction text is recorded for this medicine.'}
                  </p>
                )}
              </div>
            ) : (
              <p className="text-sm text-gray-600">
                No PBS data is linked to this medicine, so PBS uses are not shown. Check the PBS schedule for subsidy
                details.
              </p>
            )}

            {schedule && (
              <p className="text-xs text-gray-500">
                PBS schedule effective {schedule}
                {status.importing ? ' (a newer schedule is being downloaded)' : ''}.
              </p>
            )}
          </>
        )}

        <a
          href={tgaSearchUrl(tgaTerm)}
          target="_blank"
          rel="noopener noreferrer"
          className="inline-flex items-center gap-1.5 text-sm font-medium text-brand-primary hover:underline"
        >
          Approved indications: TGA Product Information for “{tgaTerm}”
          <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
        </a>
      </div>
    </>
  )
}
