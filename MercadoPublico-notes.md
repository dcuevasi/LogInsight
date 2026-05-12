# MercadoPublico API Notes (Ordenado)

## 1) Resumen operativo

Este documento consolida reglas y ejemplos de uso de la API pública de Mercado Público para:
- Licitaciones
- Órdenes de compra
- Búsqueda de códigos de proveedor y organismo

Formato de fecha oficial para filtros diarios:
- ddmmaaaa
- Ejemplo: 12062026

Autenticación:
- Parámetro obligatorio: ticket

---

## 2) Licitaciones

### 2.1 Endpoint base

| Recurso | URL base |
|---|---|
| Licitaciones JSON | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json |
| Licitaciones JSONP | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.jsonp |
| Licitaciones XML | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.xml |

### 2.2 Parámetros de consulta (licitaciones)

| Parámetro | Tipo | Ejemplo | Observación |
|---|---|---|---|
| ticket | string | 7DA01120-... | Obligatorio |
| fecha | string ddmmaaaa | 02022014 | Filtro por día |
| estado | string | publicada, cerrada, adjudicada, etc. | Puede variar según endpoint/documentación |
| codigo | string | 1509-5-L114 | Trae licitación puntual (detalle) |
| CodigoProveedor | int/string | 17793 | Requiere fecha en ejemplo oficial |
| CodigoOrganismo | int/string | 6945 | Requiere fecha en ejemplo oficial |

### 2.3 Consultas típicas (licitaciones)

| Caso | URL ejemplo |
|---|---|
| Todos los estados del día actual | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json?ticket=TU_TICKET |
| Todos los estados por fecha | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json?fecha=02022014&ticket=TU_TICKET |
| Por estado y fecha | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json?fecha=02022014&estado=adjudicada&ticket=TU_TICKET |
| Por código de licitación | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json?codigo=1509-5-L114&ticket=TU_TICKET |
| Por código de proveedor | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json?fecha=02022014&CodigoProveedor=17793&ticket=TU_TICKET |
| Por código de organismo | https://api.mercadopublico.cl/servicios/v1/publico/licitaciones.json?fecha=02022014&CodigoOrganismo=6945&ticket=TU_TICKET |

### 2.4 Estados de licitación (código)

| Código | Estado |
|---|---|
| 5 | Publicada |
| 6 | Cerrada |
| 7 | Desierta |
| 8 | Adjudicada |
| 18 | Revocada |
| 19 | Suspendida |

### 2.5 Campos top-level de respuesta (licitaciones)

| Campo | Significado |
|---|---|
| Cantidad | Cantidad de licitaciones consultadas |
| FechaCreacion | Fecha de consulta |
| Version | Versión del API |
| Listado | Colección de licitaciones |

### 2.6 Tipologías de licitación

| Código | Descripción |
|---|---|
| L1 | Licitación Pública Menor a 100 UTM |
| LE | Licitación Pública Entre 100 y 1000 UTM |
| LP | Licitación Pública Mayor 1000 UTM |
| LS | Licitación Pública Servicios personales especializados |
| A1 | Licitación Privada por Licitación Pública anterior sin oferentes |
| B1 | Licitación Privada por otras causales, excluidas de la ley de Compras |
| J1 | Licitación Privada por Servicios de Naturaleza Confidencial |
| F1 | Licitación Privada por Convenios con Personas Jurídicas Extranjeras fuera del territorio nacional |
| E1 | Licitación Privada por Remanente de Contrato anterior |
| CO | Licitación Privada entre 100 y 1000 UTM |
| B2 | Licitación Privada Mayor a 1000 UTM |
| A2 | Trato Directo por producto de licitación privada anterior sin oferentes o desierta |
| D1 | Trato Directo por Proveedor Único |
| E2 | Licitación Privada Menor a 100 UTM |
| C2 | Trato Directo (Cotización) |
| C1 | Compra Directa (Orden de compra) |
| F2 | Trato Directo (Cotización) |
| F3 | Compra Directa (Orden de compra) |
| G2 | Directo (Cotización) |
| G1 | Compra Directa (Orden de compra) |
| R1 | Orden de Compra menor a 3 UTM |
| CA | Orden de Compra sin Resolución |
| SE | Orden de Compra proveniente de adquisición sin emisión automática de OC |

### 2.7 Unidades monetarias

| Código | Moneda |
|---|---|
| CLP | Peso Chileno |
| CLF | Unidad de Fomento |
| USD | Dólar Americano |
| UTM | Unidad Tributaria Mensual |
| EUR | Euro |

### 2.8 Monto estimado

| Valor | Significado |
|---|---|
| 1 | Presupuesto Disponible |
| 2 | Precio Referencial |

### 2.9 Modalidad de pago

| Valor | Significado |
|---|---|
| 1 | Pago a 30 días |
| 2 | Pago a 30, 60 y 90 días |
| 3 | Pago al día |
| 4 | Pago anual |
| 5 | Pago a 60 días |
| 6 | Pagos mensuales |
| 7 | Pago contra entrega conforme |
| 8 | Pago bimensual |
| 9 | Pago por estado de avance |
| 10 | Pago trimestral |

### 2.10 Unidad de tiempo de evaluación y contrato

| Valor | Unidad |
|---|---|
| 1 | Horas |
| 2 | Días |
| 3 | Semanas |
| 4 | Meses |
| 5 | Años |

### 2.11 Tipo de acto administrativo

| Valor | Tipo |
|---|---|
| 1 | Autorización |
| 2 | Resolución |
| 3 | Otros |
| 4 | Decreto |
| 5 | Acuerdo |

### 2.12 Campos binarios (ejemplos de interpretación)

| Campo | 1 | 0 |
|---|---|---|
| Informada | Sí | No |
| TomaRazon | Sí | No |
| EstadoPublicidadOfertas | Sí | No |
| Contrato | Sí | No |
| VisibilidadMonto | Sí | No |
| SubContratacion | Sí | No |
| ExtensionPlazo | Extiende | No extiende |
| EsBaseTipo | Sí | No |
| EsRenovable | Sí | No |

Nota:
- En la fuente original algunos campos aparecen con representaciones mixtas (por ejemplo NO/0) y deben validarse por endpoint/versión.

---

## 3) Órdenes de compra

### 3.1 Endpoint base

| Recurso | URL base |
|---|---|
| OC JSON | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json |
| OC JSONP | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.jsonp |
| OC XML | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.xml |

### 3.2 Estados de OC (código)

| Código | Estado |
|---|---|
| 4 | Enviada a proveedor |
| 5 | En proceso |
| 6 | Aceptada |
| 9 | Cancelada |
| 12 | Recepción conforme |
| 13 | Pendiente de recepcionar |
| 14 | Recepcionada parcialmente |
| 15 | Recepción conforme incompleta |

### 3.3 Estados de OC (texto para parámetro estado)

| Estado texto | Valor |
|---|---|
| Enviada a proveedor | enviadaproveedor |
| Aceptada | aceptada |
| Cancelada | cancelada |
| Recepción conforme | recepcionconforme |
| Pendiente recepción | pendienterecepcion |
| Recepcionada parcialmente | recepcionaceptadacialmente |
| Recepción conforme incompleta | recepecionconformeincompleta |
| Todos | todos |

Nota:
- La documentación fuente contiene posibles typos en algunos valores de estado (por ejemplo recepcionaceptadacialmente / recepecionconformeincompleta).

### 3.4 Consultas típicas (OC)

| Caso | URL ejemplo |
|---|---|
| Por código | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json?codigo=2097-241-SE14&ticket=TU_TICKET |
| Todos los estados día actual | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json?estado=todos&ticket=TU_TICKET |
| Todos los estados por fecha | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json?fecha=02022014&ticket=TU_TICKET |
| Por estado y fecha | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json?fecha=02022014&estado=aceptada&ticket=TU_TICKET |
| Por organismo | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json?fecha=02022014&CodigoOrganismo=6945&ticket=TU_TICKET |
| Por proveedor | https://api.mercadopublico.cl/servicios/v1/publico/ordenesdecompra.json?fecha=02022014&CodigoProveedor=17793&ticket=TU_TICKET |

### 3.5 Campos top-level de respuesta (OC)

| Campo | Significado |
|---|---|
| Cantidad | Cantidad de OCs encontradas |
| FechaCreacion | Fecha de consulta |
| Version | Versión / código de referencia según docs |
| Listado | Colección de órdenes de compra |

### 3.6 Tipo de orden de compra

| Código | Abreviación | Descripción |
|---|---|---|
| 1 | OC | Automática |
| 2 | D1 | Trato directo por proveedor único |
| 3 | C1 | Trato directo por emergencia/urgencia/imprevisto |
| 4 | F3 | Trato directo por confidencialidad |
| 5 | G1 | Trato directo por naturaleza de negociación |
| 6 | R1 | Orden de compra menor a 3 UTM |
| 7 | CA | Orden de compra sin resolución |
| 8 | SE | Sin emisión automática |
| 9 | CM | Convenio Marco |
| 10 | FG | Trato Directo (Art. 8 letras f y g, Ley 19.886) |
| 11 | TL | Convenio Marco Tienda de Libros (obsoleto) |
| 12 | MC | Microcompra |
| 13 | AG | Compra Ágil |
| 14 | CC | Compra Coordinada |

### 3.7 Unidad monetaria OC

| Código | Descripción |
|---|---|
| CLP | Peso Chileno |
| CLF | Unidad de Fomento |
| USD | Dólar Americano |
| EUR | Euro |
| UTM | Unidad Tributaria Mensual |

### 3.8 Tipo de despacho OC

| Valor | Descripción |
|---|---|
| 7 | Despachar a dirección de envío |
| 9 | Despachar según programa adjuntado |
| 12 | Otra forma de despacho |
| 14 | Retiro en bodega |
| 20 | Courier o encomienda aérea |
| 21 | Courier o encomienda terrestre |
| 22 | A convenir |

### 3.9 Tipo de pago OC

| Valor | Descripción |
|---|---|
| 1 | 15 días contra recepción de factura |
| 2 | 30 días contra recepción de factura |
| 39 | Otra forma de pago |
| 46 | 50 días contra recepción de factura |
| 47 | 60 días contra recepción de factura |
| 48 | A 45 días |
| 49 | A más de 30 días |

---

## 4) Búsqueda de códigos de proveedor y organismo

### 4.1 Buscar proveedor por RUT

| Caso | URL ejemplo |
|---|---|
| Buscar proveedor | https://api.mercadopublico.cl/servicios/v1/Publico/Empresas/BuscarProveedor?rutempresaproveedor=70.017.820-k&ticket=TU_TICKET |

Respuesta relevante:
- CódigoEmpresa
- NombreEmpresa

### 4.2 Listar/Buscar organismos públicos

| Caso | URL ejemplo |
|---|---|
| Buscar comprador (organismos) | https://api.mercadopublico.cl/servicios/v1/Publico/Empresas/BuscarComprador?ticket=TU_TICKET |

Respuesta relevante:
- CódigoEmpresa
- NombreEmpresa

---

## 5) Reglas prácticas para este proyecto LogInsight

1. Para ingesta masiva diaria, usar fecha explícita y estado publicada.
2. Formato de fecha siempre ddmmaaaa para Mercado Público.
3. Para detalle completo de una licitación, usar consulta por código.
4. Mantener mapeo de estados por código como fuente de verdad.
5. Tratar texto de estados de OC con cautela por posibles typos en documentación.

---

## 6) Pendientes de validación (para revisar contigo)

1. Estado activas en licitaciones:
   - La documentación menciona activas, pero en pruebas puede devolver error dependiendo de fecha/endpoint.
2. Valores texto de estados de OC:
   - Hay valores que parecen typo en la fuente, conviene validar con llamadas reales.
3. Campos de organization y amount en listado diario de licitaciones:
   - En varios casos vienen incompletos en el listado y pueden requerir consulta por código para enriquecer.

---

## 7) Validaciones reales ejecutadas (LogInsight)

### 7.1 Licitaciones - estado

| Consulta | Resultado |
|---|---|
| estado=activas | OK (alto volumen, 4110 en prueba) |
| estado=activa | ERROR 500 |
| estado=publicada | OK |
| estado=todos | OK |

Conclusion operativa:
- Usar activas o publicada (no activa).

### 7.2 Licitaciones - volumen por fecha

| Consulta | Resultado observado |
|---|---|
| Sin fecha (solo ticket) | Volumen bajo (1-2 en pruebas nocturnas) |
| fecha=01042026&estado=publicada | Alto volumen (327 en pruebas) |
| fecha=01042026&estado=activas | Muy alto volumen (4110 en pruebas) |

Conclusion operativa:
- Para ingesta controlada/reproducible, usar fecha explicita.

### 7.3 Ordenes de compra - estados texto

| Estado | Resultado |
|---|---|
| aceptada | OK |
| enviadaproveedor | ERROR 500 |
| recepcionconforme | ERROR 500 |
| pendienterecepcion | ERROR 500 |
| recepcionaceptadacialmente (doc) | ERROR 500 |
| recepecionconformeincompleta (doc) | ERROR 500 |
| recepcionadaparcialmente (alternativo) | ERROR 500 |
| recepcionconformeincompleta (alternativo) | ERROR 500 |

Conclusion operativa:
- No confiar en todos los estados texto de OC sin validacion por llamada real.
- Mantener manejo de error y fallback para filtros de OC.

### 7.4 Calidad de campos: listado vs detalle por codigo (licitaciones)

Resultado validado:
- Listado diario trae campos basicos (ej: CodigoExterno, Nombre, CodigoEstado, FechaCierre).
- Consulta por codigo trae detalle completo (Comprador.NombreOrganismo, MontoEstimado, Fechas, Items, etc.).

Conclusion operativa:
- Para poblar organization y amount de forma confiable, enriquecer por codigo cuando el listado venga incompleto.

### 7.5 Recomendacion para backend LogInsight

1. Mantener ingesta primaria por fecha+estado.
2. Agregar enrichment opcional por codigo para completar organization y amount.
3. Si enrichment falla, conservar registro basico y marcar defaults (estrategia actual).
