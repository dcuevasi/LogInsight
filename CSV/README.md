# CSVs de ejemplo

Esta carpeta contiene archivos CSV generados con LogInsight para probar la funcionalidad de importacion sin necesidad de esperar una exportacion completa.

## Como importar

1. Inicia el backend (`cd backend && dotnet run`)
2. Inicia el frontend (`cd frontend && npm run dev`)
3. En el dashboard:
   - Selecciona la fecha que corresponda al CSV
   - Haz clic en **"Elegir CSV para importar"** y selecciona el archivo
   - Haz clic en **"Importar CSV"**
4. Los datos aparecen en la tabla. Usa **"Consultar DB"** para refrescar.

## Estructura del CSV

Cada archivo contiene las columnas:

| Columna | Descripcion |
|---|---|
| `external_id` | Codigo unico de la licitacion en Mercado Publico |
| `title` | Titulo de la licitacion |
| `organization` | Organismo comprador |
| `amount` | Monto estimado o adjudicado |
| `status` | Estado (Publicada, Adjudicada, etc.) |
| `published_date` | Fecha de publicacion en formato ISO 8601 |

Los valores `ORGANIZACION_DESCONOCIDA` y `0` indican datos que la API original no proporciono.

## Notas

- La importacion valida automáticamente columnas, tipos de datos y duplicados.
- Si un `external_id` ya existe en la base de datos local, se actualiza con la mejor informacion disponible.
- Los CSVs fueron generados desde la API de Mercado Publico con fines de desarrollo y prueba.
