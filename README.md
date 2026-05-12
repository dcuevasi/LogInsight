# LogInsight

Pipeline ETL full-stack para ingesta, enriquecimiento y almacenamiento de licitaciones publicas desde la API de Mercado Publico Chile. Permite exportar los datos a CSV para auditoria, reimportarlos validados, y consultarlos desde una base de datos local sin depender de la API externa.

## Arquitectura

```
Mercado Publico API ──> .NET 9 Pipeline ──> PostgreSQL
                              │
                              ├── Extraction (rate limiter + retry)
                              ├── Enrichment (detail endpoint per code)
                              ├── Validation & deduplication
                              └── CSV export / import

React 19 + TypeScript ──> ASP.NET Core API ──> PostgreSQL
   (dashboard)              (Swagger)
```

## Stack

| Capa | Tecnologia |
|---|---|
| Backend | .NET 9, ASP.NET Core, Entity Framework Core |
| Base de datos | PostgreSQL |
| Frontend | React 19, TypeScript, Vite |
| API Docs | Swagger / OpenAPI |
| Testing | xUnit, FluentAssertions, in-memory EF Core |
| DevOps | Docker, Docker Compose |

## Setup

### Docker (demostracion de containerizacion)

```bash
# Copiar template de variables de entorno
cp .env.example .env
# Editar .env con tu API key de Mercado Publico
# MERCADOPUBLICO_API_KEY=TU_API_KEY

docker compose up
```

La aplicacion estara disponible en `http://localhost` (frontend) y `http://localhost:5056/swagger` (API).

**Nota sobre rendimiento**: la API de Mercado Publico impone ~2 segundos adicionales de latencia por request de detalle cuando se accede desde un contenedor (overhead de red de Docker Desktop en Windows). Para uso diario se recomienda desarrollo local (`dotnet run` + `npm run dev`), que procesa las mismas licitaciones en la mitad del tiempo. Los archivos `Dockerfile` y `docker-compose.yml` demuestran el diseño de containerizacion del proyecto: builds multi-stage, orquestacion de servicios, auto-migraciones y gestion de secretos via `.env`.

### Desarrollo local

**Requisitos**

- .NET 9 SDK
- Node.js 18+
- PostgreSQL 14+

### Backend

```bash
cd backend

# Configurar API key de Mercado Publico (obligatorio)
dotnet user-secrets set "MercadoPublicoApi:ApiKey" "TU_API_KEY"

# Crear base de datos
dotnet ef database update

# Ejecutar
dotnet run
```

Swagger disponible en `http://localhost:5056/swagger`.

### Frontend

```bash
cd frontend
npm install
npm run dev
```

El frontend corre en `http://localhost:5173` y se comunica con el backend via proxy CORS.

### Health check

```
GET http://localhost:5056/health
```

## Flujo de trabajo

1. Seleccionar fecha y estado en el dashboard.
2. **Exportar CSV**: el backend consulta la API de Mercado Publico, enriquece los datos faltantes (organizacion, monto) mediante consultas al endpoint de detalle, y genera un archivo CSV. El progreso se muestra en tiempo real en el boton.
3. **Revisar el CSV**: auditar los datos offline. Las filas con organizacion desconocida se marcan como `ORGANIZACION_DESCONOCIDA`.
4. **Importar CSV**: los registros validados se insertan en PostgreSQL. Si un registro ya existia (mismo `external_id`) y el nuevo CSV trae mejor informacion, se actualiza automaticamente.
5. **Consultar**: la tabla muestra las licitaciones almacenadas con filtros por fecha, estado y busqueda por texto. Las metricas de calidad de datos indican el porcentaje de organizaciones conocidas y montos registrados.

## Endpoints principales

| Metodo | Ruta | Descripcion |
|---|---|---|
| `POST` | `/ingest/export-csv` | Inicia export async. Retorna `jobId` para polling |
| `GET` | `/ingest/export-csv/{jobId}` | Estado del job (fase, progreso) |
| `GET` | `/ingest/export-csv/{jobId}/download` | Descarga el CSV generado |
| `POST` | `/ingest/import-csv` | Importa CSV validado a la base de datos |
| `GET` | `/tenders?date=...&estado=...` | Licencias almacenadas con filtros |
| `GET` | `/tenders/data-quality?date=...&estado=...` | Metricas de cobertura de datos |
| `GET` | `/metrics/top-organizations?date=...&estado=...` | Top 10 organismos por monto |
| `GET` | `/metrics/count-by-status?date=...&estado=...` | Distribucion por estado |
| `GET` | `/metrics/average-amount?date=...&estado=...` | Resumen de montos |
| `GET` | `/health` | Health check |

## Problemas resueltos

### 1. Rate limiting de la API externa (HTTP 429)

**Problema**: el endpoint de detalle de Mercado Publico (`?codigo=...`) impone un limite de aproximadamente 20 peticiones por ventana de tiempo. Excederlo resulta en errores 429 que degradan el pipeline.

**Solucion**: se implemento un rate limiter adaptativo estatico compartido entre todas las instancias del cliente HTTP:

- Un `SemaphoreSlim(1,1)` actua como gate de acceso, permitiendo solo una peticion de detalle a la vez.
- Delay minimo entre peticiones: 3 segundos (~20 req/min, debajo del umbral de rate limit).
- Al recibir un 429, el delay se duplica exponencialmente (3s -> 6s -> 12s -> ... -> 30s maximo).
- Con cada exito, el delay se reduce gradualmente (-1s por request exitoso) hasta volver al minimo.
- Al iniciar cada export, se resetea al delay minimo para no heredar penalizaciones de corridas anteriores.
- El endpoint de detalle tiene hasta 6 reintentos con backoff exponencial para codigos 429, y 4 reintentos para otros errores transitorios.

**Resultado**: cero 429s en operacion normal, throughput sostenido de ~20 enriquecimientos por minuto sin degradacion.

### 2. Datos incompletos en el endpoint de listado

**Problema**: el endpoint de listado de la API (`?fecha=...&estado=...`) solo devuelve cuatro campos: `CodigoExterno`, `Nombre`, `CodigoEstado`, `FechaCierre`. Organizacion y monto estan ausentes. Para obtenerlos, es necesario consultar el endpoint de detalle por cada codigo individual. Con 400+ licitaciones por dia, esto requiere cientos de llamadas adicionales.

**Solucion**: se implemento un pipeline de enrichment progresivo de dos fases:

- **Cache persistente**: al iniciar un export, se consulta la base de datos local para recuperar organizacion y monto de licitaciones previamente importadas. Esto evita re-consultar datos que ya se conocen.
- **Enrichment remoto**: las licitaciones que aun carecen de organizacion o monto se procesan en orden de prioridad (primero las que faltan ambos campos, luego las que solo les falta organizacion, luego las que solo les falta monto). Se ejecutan con concurrencia controlada (3 en paralelo) y un presupuesto de tiempo configurable (15 minutos por defecto).

**Resultado**: en la primera corrida se alcanza ~90% de cobertura de organizacion. Corridas sucesivas completan el restante mediante el cache persistente, convergiendo a ~100% sin consultas adicionales a la API.

### 3. Normalizacion inconsistente de estados

**Problema**: la API de Mercado Publico devuelve el estado de una licitacion en dos formatos distintos segun el endpoint. El listado devuelve solo el codigo numerico (`CodigoEstado: 8`), que se mapeaba a `ADJUDICADA` (mayusculas). El detalle devuelve el texto (`Estado: "Adjudicada"`), que se guardaba tal cual. Esto generaba duplicados semanticos en la base de datos (`ADJUDICADA` vs `Adjudicada`), corrompiendo las metricas de distribucion por estado.

**Solucion**: se centralizo la normalizacion en tres puntos de entrada:

- `MercadoPublicoClient.GetStatus`: el texto del endpoint de detalle se normaliza a formato titulo (primera letra mayuscula, resto minusculas). Los codigos numericos se mapean al mismo formato.
- `TenderCsvService.NormalizeStatus`: al importar desde CSV, el estado se fuerza al mismo formato.
- `TenderIngestionService.NormalizeStatus`: al guardar directamente desde la API, idem.

**Resultado**: consistencia total. Todos los estados se almacenan como `Publicada`, `Adjudicada`, `Cerrada`, `Desierta`, `Revocada`. Las metricas de distribucion por estado reflejan datos correctos.

## Estrategia de convergencia

El sistema esta diseñado para converger al 100% de cobertura en multiples corridas en lugar de una sola corrida larga. Esta decision fue deliberada.

### Por que no una sola corrida

Un solo request bloqueante presenta varios problemas:

- **Timeouts de red**: proxies y browsers cortan conexiones HTTP largas (~15+ minutos).
- **Sin resiliencia**: si la API falla a los 14 minutos, se pierde todo el progreso.
- **Mala experiencia**: el usuario no ve progreso incremental ni puede usar los datos parciales.

### Por que corridas progresivas

| Ventaja | Explicacion |
|---|---|
| **Resiliencia** | Cada corrida guarda su progreso en la base de datos. Si una falla, las anteriores ya estan persistidas |
| **Progreso visible** | El usuario ve las metricas mejorar corrida a corrida: 37% -> 100% |
| **Export asyncrono** | El browser no se bloquea. El job corre en background y el usuario puede seguir usando el dashboard |
| **Cache persistente** | `ApplyPersistentCacheAsync` lee de la base de datos local antes de consultar la API. Cada corrida hereda el conocimiento de la anterior sin costo adicional |

### Rendimiento por estado

Valores observados en pruebas con ~300-400 licitaciones por corrida:

| Estado | Corridas | Tiempo | Organizacion | Monto |
|---|---|---|---|---|
| Adjudicada | 1-2 | ~16 min | 100% | 100% |
| Publicada | 2 | ~30 min | 100% | 50-60% |
| Cerrada | 1-2 | ~15-30 min | 90%+ | 70%+ |

Notas:

- Los montos en Publicada son inherentemente bajos porque la licitacion aun no tiene adjudicacion. No es una limitacion del pipeline.
- Adjudicada alcanza ~96% en la primera corrida (15 min). La segunda corrida (~1 min) completa el 4% restante desde el cache persistente.
- 0 rate limits (HTTP 429) en operacion normal gracias al rate limiter adaptativo de 3 segundos entre peticiones de detalle, algo que sucedia antes con menos segundos.

### Parametros ajustables

| Parametro | Valor | Proposito |
|---|---|---|
| `DetailMinDelayMs` | 3000 | Delay minimo entre peticiones de detalle |
| `DetailTimeoutSeconds` | 35 | Timeout por peticion de detalle |
| `MaxEnrichmentWallClockSeconds` | 900 | Tiempo maximo total por corrida |
| `EnrichmentConcurrency` | 3 | Peticiones de detalle en paralelo |

Estos valores priorizan **cero rate limits** sobre velocidad. Si se necesita mayor throughput, reducir `DetailMinDelayMs` a 2000ms acorta las corridas pero introduce riesgo de 429s. La configuracion actual fue validada con corridas reales y mantiene el balance optimo entre velocidad y confiabilidad.

## Estructura del proyecto

```
LogInsight/
  CSV/                # CSVs de ejemplo para probar importacion
  backend/
    Controllers/      # Endpoints REST
    Data/             # DbContext
    Models/           # Entidades, DTOs
    Repositories/     # Acceso a datos
    Services/         # Logica de negocio
    LogInsight.Tests/ # Tests unitarios e integracion
    Dockerfile        # Multi-stage .NET 9 build
  frontend/
    src/              # React App
    public/           # Assets estaticos
    Dockerfile        # Build + nginx
    nginx.conf        # Proxy inverso hacia el backend
  docker-compose.yml  # Orquestacion de servicios
  .env.example        # Template de variables de entorno
```

## Licencia

MIT
