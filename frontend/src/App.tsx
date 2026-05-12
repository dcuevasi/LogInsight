import { useCallback, useEffect, useMemo, useState } from 'react'
import './App.css'

type Tender = {
  id: number
  title: string
  organization: string
  amount: number
  status: string
  publishedDate: string
  createdAt: string
}

type CsvImportSummary = {
  message: string
  totalRows: number
  inserted: number
  updatedExisting: number
  skippedDuplicates: number
  invalidRows: number
  unknownOrganizations: number
  unknownOrganizationPercentage: number
}

type IngestionStatus = {
  status?: string | null
  totalRecords: number
  successRate: number
  failureReasons: Record<string, number>
  lastIngestedAt?: string | null
  hasWarnings: boolean
  lastDurationSeconds?: number | null
  warningDetails: string[]
}

type IngestionErrorItem = {
  errorCode: string
  errorMessage: string
  retryable: boolean
  attemptCount: number
  createdAt: string
  failedData: string
}

type IngestionErrorsResponse = {
  auditId: number
  auditStatus: string
  auditStartedAt: string
  totalErrors: number
  errors: IngestionErrorItem[]
}

type CsvExportDiagnostics = {
  rowCount: number
  detailCandidates: number
  detailAttempts: number
  detailSucceeded: number
  detailTimeouts: number
  detailFailed: number
  detailRateLimited: number
}

type DataQuality = {
  total: number
  knownOrganizations: number
  unknownOrganizations: number
  knownOrganizationPercentage: number
  hasAmount: number
  zeroAmount: number
  hasAmountPercentage: number
}

type OrgMetric = {
  organization: string
  totalAmount: number
  tenderCount: number
}

type StatusMetric = {
  status: string
  count: number
}

type AverageMetric = {
  averageAmount: number
  totalCount: number
  minAmount: number
  maxAmount: number
}

const API_BASE = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5056'

const currency = new Intl.NumberFormat('es-CL', {
  style: 'currency',
  currency: 'CLP',
  maximumFractionDigits: 0,
})

const percent = new Intl.NumberFormat('es-CL', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 2,
})

const dateFmt = new Intl.DateTimeFormat('es-CL', {
  day: '2-digit',
  month: 'short',
  year: 'numeric',
})

const utcDateFmt = new Intl.DateTimeFormat('es-CL', {
  day: '2-digit',
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
})

const STATUS_OPTIONS = [
  { value: 'publicada', label: 'Publicada' },
  { value: 'activas', label: 'Activas' },
  { value: 'cerrada', label: 'Cerrada' },
  { value: 'adjudicada', label: 'Adjudicada' },
  { value: 'desierta', label: 'Desierta' },
  { value: 'revocada', label: 'Revocada' },
  { value: 'suspendida', label: 'Suspendida' },
  { value: '', label: 'Todos' },
] as const

const PAGE_SIZE = 50

function getLocalDateInputValue(date = new Date()): string {
  const year = date.getFullYear()
  const month = `${date.getMonth() + 1}`.padStart(2, '0')
  const day = `${date.getDate()}`.padStart(2, '0')
  return `${year}-${month}-${day}`
}

function toDdMmYyyy(value: string): string | null {
  if (!value) return null
  const [year, month, day] = value.split('-')
  if (!year || !month || !day) return null
  return `${day}${month}${year}`
}

function formatDateForDisplay(value: string): string {
  if (!value) return '-'
  const [year, month, day] = value.split('-')
  if (!year || !month || !day) return value
  return `${day}-${month}-${year}`
}

function formatUtcDate(value: string): string {
  if (!value) return '-'
  const parsed = new Date(value)
  if (Number.isNaN(parsed.getTime())) return value
  return utcDateFmt.format(parsed)
}

async function toApiError(response: Response, fallback: string): Promise<Error> {
  try {
    const payload = (await response.json()) as { message?: string; detail?: string; title?: string }
    const parts = [payload.message, payload.detail, payload.title].filter(Boolean)
    if (parts.length > 0) return new Error(parts.join(' - '))
  } catch {
    // fallback below
  }
  return new Error(fallback)
}

async function getJson<T>(path: string): Promise<T> {
  const response = await fetch(`${API_BASE}${path}`)
  if (!response.ok) {
    throw await toApiError(response, `Error ${response.status} al consultar ${path}`)
  }
  return response.json() as Promise<T>
}

function buildQuery(fecha: string, estado: string) {
  const params = new URLSearchParams()
  const normalizedDate = toDdMmYyyy(fecha)
  if (normalizedDate) params.set('fecha', normalizedDate)
  if (estado.trim()) params.set('estado', estado.trim())
  const query = params.toString()
  return query ? `?${query}` : ''
}

function buildDbQuery(date: string, estado: string) {
  const params = new URLSearchParams()
  if (date) params.set('date', encodeURIComponent(date))
  if (estado.trim()) params.set('estado', estado.trim())
  const q = params.toString()
  return q ? `?${q}` : ''
}

function downloadBlob(blob: Blob, fileName: string) {
  const url = window.URL.createObjectURL(blob)
  const anchor = document.createElement('a')
  anchor.href = url
  anchor.download = fileName
  anchor.click()
  window.URL.revokeObjectURL(url)
}

function App() {
  const [selectedDate, setSelectedDate] = useState(() => getLocalDateInputValue())
  const [estado, setEstado] = useState('publicada')
  const [search, setSearch] = useState('')
  const [csvFile, setCsvFile] = useState<File | null>(null)
  const [tenders, setTenders] = useState<Tender[]>([])
  const [page, setPage] = useState(0)
  const [isPreviewLoading, setIsPreviewLoading] = useState(false)
  const [isExporting, setIsExporting] = useState(false)
  const [isImporting, setIsImporting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [lastRefresh, setLastRefresh] = useState<Date | null>(null)
  const [importSummary, setImportSummary] = useState<CsvImportSummary | null>(null)
  const [showImportWarning, setShowImportWarning] = useState(false)
  const [ingestionStatus, setIngestionStatus] = useState<IngestionStatus | null>(null)
  const [ingestionErrors, setIngestionErrors] = useState<IngestionErrorItem[]>([])
  const [csvExportDiagnostics, setCsvExportDiagnostics] = useState<CsvExportDiagnostics | null>(null)
  const [exportProgressLabel, setExportProgressLabel] = useState<string | null>(null)
  const [dataQuality, setDataQuality] = useState<DataQuality | null>(null)
  const [activeTab, setActiveTab] = useState<'table' | 'metrics'>('table')
  const [topOrgs, setTopOrgs] = useState<OrgMetric[]>([])
  const [countByStatus, setCountByStatus] = useState<StatusMetric[]>([])
  const [avgMetrics, setAvgMetrics] = useState<AverageMetric | null>(null)
  const [sortKey, setSortKey] = useState<string | null>(null)
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('asc')

  const refreshPreview = useCallback(async () => {
    setIsPreviewLoading(true)
    setError(null)
    setPage(0)
    setShowImportWarning(false)

    try {
      const query = buildDbQuery(selectedDate, estado)
      const data = await getJson<Tender[]>(`/tenders${query}`)
      setTenders(data)
      setLastRefresh(new Date())
    } catch (loadError) {
      const message = loadError instanceof Error ? loadError.message : 'Error inesperado al cargar el preview.'
      setError(message)
    } finally {
      setIsPreviewLoading(false)
    }
  }, [selectedDate, estado])

  const refreshDataQuality = useCallback(async () => {
    try {
      const query = buildDbQuery(selectedDate, estado)
      const data = await getJson<DataQuality>(`/tenders/data-quality${query}`)
      setDataQuality(data)
    } catch {
      setDataQuality(null)
    }
  }, [selectedDate, estado])

  const refreshMetrics = useCallback(async () => {
    try {
      const query = buildDbQuery(selectedDate, estado)
      const [orgs, statuses, avg] = await Promise.all([
        getJson<OrgMetric[]>(`/metrics/top-organizations?top=10${query ? `&${query.slice(1)}` : ''}`),
        getJson<StatusMetric[]>(`/metrics/count-by-status${query}`),
        getJson<AverageMetric>(`/metrics/average-amount${query}`),
      ])
      setTopOrgs(orgs)
      setCountByStatus(statuses)
      setAvgMetrics(avg)
    } catch {
      // silencio
    }
  }, [selectedDate, estado])

  const refreshIngestionStatus = useCallback(async () => {
    try {
      const data = await getJson<IngestionStatus>('/api/ingestionstatus')
      setIngestionStatus(data)
    } catch {
      setIngestionStatus(null)
    }
  }, [])

  const refreshIngestionErrors = useCallback(async () => {
    try {
      const data = await getJson<IngestionErrorsResponse>('/api/ingestionstatus/errors?limit=5')
      setIngestionErrors(data.errors ?? [])
    } catch {
      setIngestionErrors([])
    }
  }, [])

  useEffect(() => { void refreshPreview() }, [refreshPreview])
  useEffect(() => { void refreshDataQuality() }, [refreshDataQuality])
  useEffect(() => { void refreshIngestionStatus() }, [refreshIngestionStatus])
  useEffect(() => { void refreshIngestionErrors() }, [refreshIngestionErrors])

  useEffect(() => {
    if (activeTab === 'metrics') {
      void refreshMetrics()
    }
  }, [activeTab, refreshMetrics])

  useEffect(() => {
    if (!notice) return
    const timer = window.setTimeout(() => setNotice(null), 4000)
    return () => window.clearTimeout(timer)
  }, [notice])

  const filteredTenders = useMemo(() => {
    const normalized = search.toLowerCase().trim()
    if (!normalized) return tenders
    return tenders.filter((t) => {
      const source = `${t.title} ${t.organization} ${t.status}`.toLowerCase()
      return source.includes(normalized)
    })
  }, [search, tenders])

  const sortedTenders = useMemo(() => {
    if (!sortKey) return filteredTenders
    return [...filteredTenders].sort((a, b) => {
      const aVal = a[sortKey as keyof Tender]
      const bVal = b[sortKey as keyof Tender]
      const cmp = typeof aVal === 'number' && typeof bVal === 'number'
        ? aVal - bVal
        : String(aVal).localeCompare(String(bVal), 'es')
      return sortDir === 'asc' ? cmp : -cmp
    })
  }, [filteredTenders, sortKey, sortDir])

  const pagedTenders = useMemo(() => {
    const start = page * PAGE_SIZE
    return sortedTenders.slice(start, start + PAGE_SIZE)
  }, [sortedTenders, page])

  const totalPages = Math.max(1, Math.ceil(sortedTenders.length / PAGE_SIZE))

  const failureCount = useMemo(() => {
    if (!ingestionStatus) return 0
    return Object.values(ingestionStatus.failureReasons ?? {}).reduce((sum, v) => sum + v, 0)
  }, [ingestionStatus])

  const successPercentage = ingestionStatus ? percent.format(ingestionStatus.successRate * 100) : '0'
  const lastIngestLabel = ingestionStatus?.lastIngestedAt
    ? dateFmt.format(new Date(ingestionStatus.lastIngestedAt))
    : 'Sin datos'

  const handleExportCsv = async () => {
    setError(null)
    setNotice(null)
    setIsExporting(true)
    setExportProgressLabel('Consultando Mercado Público...')

    try {
      const response = await fetch(`${API_BASE}/ingest/export-csv${buildQuery(selectedDate, estado)}`, {
        method: 'POST',
      })

      if (!response.ok) {
        throw await toApiError(response, `Error ${response.status} al iniciar export.`)
      }

      const { jobId } = (await response.json()) as { jobId: string }

      const poll = async () => {
        const status = await getJson<{
          jobId: string
          status: string
          phase: string
          fetched: number
          enriched: number
          candidates: number
          error?: string
        }>(`/ingest/export-csv/${jobId}`)

        if (status.status === 'failed') {
          throw new Error(status.error ?? 'Export falló.')
        }

        if (status.phase === 'fetching') {
          setExportProgressLabel(`Consultando Mercado Público...`)
        } else if (status.phase === 'enriching') {
          setExportProgressLabel(`Enriqueciendo: ${status.enriched} / ${status.candidates}`)
        } else if (status.phase === 'done') {
          setExportProgressLabel('Generando archivo...')
          return jobId
        }

        await new Promise((r) => setTimeout(r, 1000))
        return poll()
      }

      const doneJobId = await poll()

      window.location.href = `${API_BASE}/ingest/export-csv/${doneJobId}/download`

      setNotice('CSV generado correctamente.')
      await refreshPreview()
      await refreshDataQuality()
    } catch (exportError) {
      const message = exportError instanceof Error ? exportError.message : 'No se pudo generar el CSV.'
      setError(message)
    } finally {
      setIsExporting(false)
      setExportProgressLabel(null)
    }
  }

  const handleImportCsv = async () => {
    if (!csvFile) {
      setError('Selecciona un archivo CSV antes de importar.')
      return
    }

    setError(null)
    setNotice(null)
    setIsImporting(true)

    try {
      const formData = new FormData()
      formData.append('file', csvFile)

      const response = await fetch(`${API_BASE}/ingest/import-csv`, {
        method: 'POST',
        body: formData,
      })

      if (!response.ok) {
        throw await toApiError(response, `Error ${response.status} al importar el CSV.`)
      }

      const result = (await response.json()) as CsvImportSummary
      setImportSummary(result)
      setNotice(result.message)
      setShowImportWarning(result.unknownOrganizations > 0)
      setCsvFile(null)
      await refreshPreview()
      await refreshDataQuality()
      if (activeTab === 'metrics') await refreshMetrics()
    } catch (importError) {
      const message = importError instanceof Error ? importError.message : 'No se pudo importar el CSV.'
      setError(message)
    } finally {
      setIsImporting(false)
    }
  }

  const statusLabel =
    isExporting || isImporting || isPreviewLoading
      ? 'Procesando'
      : lastRefresh
        ? 'Listo'
        : 'Sin sincronizar'

  const unknownFg = dataQuality?.unknownOrganizations ?? 0
  const zeroAmountFg = dataQuality?.zeroAmount ?? 0

  return (
    <main className="app-shell">
      <div className="ambient ambient-one" />
      <div className="ambient ambient-two" />

      <header className="topbar">
        <div>
          <p className="eyebrow">LogInsight</p>
          <p className="subtitle">
            Consulta API Mercado Público o consulta el histórico desde la base de datos.
          </p>
        </div>

        <div className="status-group" aria-live="polite">
          <div className="status-badge">
            <span className={`status-dot ${isExporting || isImporting || isPreviewLoading ? 'busy' : 'ready'}`} />
            {statusLabel}
          </div>
          <p className="status-refresh">
            {lastRefresh
              ? `Ultima actualización: ${dateFmt.format(lastRefresh)} ${lastRefresh.toLocaleTimeString('es-CL')}`
              : 'Ultima actualización: pendiente'}
          </p>
        </div>
      </header>

      <section className="hero-grid">
        <article className="control-panel panel-fade">
          <div className="panel-head">
            <div>
              <h2>Consultar API</h2>
            </div>
            <button type="button" className="ghost-button" onClick={() => { void refreshPreview(); void refreshDataQuality() }} disabled={isPreviewLoading}>
              {isPreviewLoading ? 'Consultando DB...' : 'Consultar DB'}
            </button>
          </div>

          <div className="control-grid">
            <label>
              Fecha
              <input type="date" value={selectedDate} onChange={(e) => setSelectedDate(e.target.value)} />
            </label>
            <label htmlFor="status-select">
              Estado
              <select id="status-select" value={estado} onChange={(e) => setEstado(e.target.value)}>
                {STATUS_OPTIONS.map((o) => (
                  <option key={o.value || 'todos'} value={o.value}>{o.label}</option>
                ))}
              </select>
            </label>
          </div>

          <div className="action-row">
            <button type="button" className="primary-button export-button" onClick={() => void handleExportCsv()} disabled={isExporting}>
              {isExporting ? (exportProgressLabel ?? 'Generando CSV...') : 'Generar CSV'}
            </button>

            <div className="import-combo">
              <label className="file-picker">
                <span>{csvFile ? csvFile.name : 'Elegir CSV para importar'}</span>
                <input type="file" accept=".csv,text/csv" onChange={(e) => setCsvFile(e.target.files?.[0] ?? null)} />
              </label>
              <button type="button" className="primary-button import-button" onClick={() => void handleImportCsv()} disabled={isImporting}>
                {isImporting ? 'Importando...' : 'Importar CSV'}
              </button>
            </div>
          </div>
        </article>

        <aside className="summary-panel panel-fade">
          <div className="summary-grid">
            <div className="summary-card summary-highlight">
              <p>Total en DB</p>
              <strong>{dataQuality?.total ?? 0}</strong>
              <span>Licitaciones guardadas para esta fecha</span>
            </div>

            <div className={`summary-card ${unknownFg > 0 ? 'summary-warning' : ''}`}>
              <p>Org. conocida</p>
              <strong>{dataQuality ? `${percent.format(dataQuality.knownOrganizationPercentage)}%` : '-'}</strong>
              <span>
                {dataQuality
                  ? `${dataQuality.knownOrganizations} de ${dataQuality.total} con organizacion`
                  : 'Sin datos de calidad'}
              </span>
            </div>

            <div className={`summary-card ${zeroAmountFg > 0 ? 'summary-warning' : ''}`}>
              <p>Monto &gt; 0</p>
              <strong>{dataQuality ? `${percent.format(dataQuality.hasAmountPercentage)}%` : '-'}</strong>
              <span>
                {dataQuality
                  ? `${dataQuality.hasAmount} de ${dataQuality.total} con monto registrado`
                  : 'Sin datos de calidad'}
              </span>
            </div>
          </div>
        </aside>
      </section>

      {error ? <p className="feedback error">{error}</p> : null}
      {notice ? <p className="feedback success">{notice}</p> : null}

      <section className="table-panel panel-fade">
        <div className="tab-bar">
          <button
            type="button"
            className={`tab-button ${activeTab === 'table' ? 'active' : ''}`}
            onClick={() => setActiveTab('table')}
          >
            Vista rápida
          </button>
          <button
            type="button"
            className={`tab-button ${activeTab === 'metrics' ? 'active' : ''}`}
            onClick={() => setActiveTab('metrics')}
          >
            Métricas
          </button>
        </div>

        {activeTab === 'table' ? (
          <>
            <div className="panel-head table-head">
              <div>
                <h2>
                  Licitaciones del día
                  {sortedTenders.length > 0 ? (
                    <span className="table-count"> ({sortedTenders.length})</span>
                  ) : null}
                </h2>
              </div>

              <label className="search-control">
                <span>Filtrar</span>
                <input
                  type="search"
                  value={search}
                  placeholder="Título, organización o estado"
                  onChange={(e) => { setSearch(e.target.value); setPage(0) }}
                />
              </label>
            </div>

            {importSummary ? (
              <div className="import-meta">
                <span>Importadas: <strong>{importSummary.inserted}</strong></span>
                {importSummary.updatedExisting > 0 ? <span>Actualizadas: {importSummary.updatedExisting}</span> : null}
                <span>Ya existían en la base de datos: {importSummary.skippedDuplicates}</span>
                {importSummary.invalidRows > 0 ? <span>Inválidas: {importSummary.invalidRows}</span> : null}
                {showImportWarning ? (
                  <span className="import-meta-warning">Sin organización: {importSummary.unknownOrganizations} ({percent.format(importSummary.unknownOrganizationPercentage)}%)</span>
                ) : null}
              </div>
            ) : null}

            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    {(['title', 'organization', 'status', 'amount', 'publishedDate'] as const).map((key) => (
                      <th
                        key={key}
                        className={`sortable ${sortKey === key ? 'sorted' : ''}`}
                        onClick={() => {
                          if (sortKey === key) {
                            setSortDir((d) => (d === 'asc' ? 'desc' : 'asc'))
                          } else {
                            setSortKey(key)
                            setSortDir('asc')
                          }
                          setPage(0)
                        }}
                      >
                        {key === 'title' ? 'Título' : key === 'organization' ? 'Organización' : key === 'status' ? 'Estado' : key === 'amount' ? 'Monto' : 'Fecha'}
                        {sortKey === key ? (sortDir === 'asc' ? ' ▲' : ' ▼') : ''}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {pagedTenders.map((tender) => (
                    <tr key={tender.id} className={tender.organization === 'ORGANIZACION_DESCONOCIDA' ? 'row-unknown-org' : ''}>
                      <td>{tender.title}</td>
                      <td>
                        <span className="organization-cell">{tender.organization}</span>
                      </td>
                      <td>{tender.status}</td>
                      <td>{currency.format(tender.amount)}</td>
                      <td>{formatUtcDate(tender.publishedDate)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {sortedTenders.length === 0 ? <p className="empty-state">No hay filas para mostrar en ese día.</p> : null}

            {totalPages > 1 ? (
              <div className="pagination">
                <button type="button" disabled={page === 0} onClick={() => setPage(page - 1)}>
                  Anterior
                </button>
                <span>
                  Pág {page + 1} de {totalPages} ({sortedTenders.length} registros)
                </span>
                <button type="button" disabled={page >= totalPages - 1} onClick={() => setPage(page + 1)}>
                  Siguiente
                </button>
              </div>
            ) : null}
          </>
        ) : (
          <div className="metrics-grid">
            <div className="metrics-card">
              <p className="metrics-card-label">Top 10 organismos por monto</p>
              {topOrgs.length === 0 ? (
                <p className="empty-state">Cargando métricas...</p>
              ) : (
                <table className="metrics-table">
                  <thead>
                    <tr>
                      <th>#</th>
                      <th>Organismo</th>
                      <th>Monto total</th>
                      <th>Lic.</th>
                    </tr>
                  </thead>
                  <tbody>
                    {topOrgs.map((org, i) => (
                      <tr key={org.organization}>
                        <td className="rank">{i + 1}</td>
                        <td>{org.organization}</td>
                        <td>{currency.format(org.totalAmount)}</td>
                        <td>{org.tenderCount}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            <div className="metrics-card">
              <p className="metrics-card-label">Distribución por estado</p>
              {countByStatus.length === 0 ? (
                <p className="empty-state">Cargando métricas...</p>
              ) : (
                <table className="metrics-table">
                  <thead>
                    <tr>
                      <th>Estado</th>
                      <th>Cantidad</th>
                    </tr>
                  </thead>
                  <tbody>
                    {countByStatus.map((s) => (
                      <tr key={s.status}>
                        <td>{s.status}</td>
                        <td>{s.count}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>

            {avgMetrics ? (
              <div className="metrics-card metrics-card-full">
                <p className="metrics-card-label">Resumen de montos</p>
                <div className="metrics-summary">
                  <div>
                    <span>Monto promedio</span>
                    <strong>{currency.format(avgMetrics.averageAmount)}</strong>
                  </div>
                  <div>
                    <span>Monto mínimo</span>
                    <strong>{currency.format(avgMetrics.minAmount)}</strong>
                  </div>
                  <div>
                    <span>Monto máximo</span>
                    <strong>{currency.format(avgMetrics.maxAmount)}</strong>
                  </div>
                  <div>
                    <span>Total licitaciones</span>
                    <strong>{avgMetrics.totalCount}</strong>
                  </div>
                </div>
              </div>
            ) : null}
          </div>
        )}
      </section>
    </main>
  )
}

export default App
