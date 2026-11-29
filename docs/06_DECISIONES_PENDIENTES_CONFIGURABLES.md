# Registro de Decisiones Pendientes Configurables — TIDESK
## Universidad Nacional de Cañete (UNDC)

Conforme a las reglas de negocio del proyecto, los siguientes parámetros no han sido inventados como reglas definitivas, sino implementados como **configurables por Justino** en la tabla `system_settings` y en el módulo **SLA / Configuración**:

| N° | Decisión Institucional Pendiente | Solución Provisional Implementada en TIDESK | Dónde se Configura |
| :---: | :--- | :--- | :--- |
| **1** | Tiempos oficiales de primera respuesta y resolución SLA por prioridad (`Baja`, `Media`, `Alta`, `Crítica`) | Marcados con `is_provisional_configurable = TRUE` en `sla_policies`; editables en cualquier momento por Justino | Módulo **8.5. SLA** (`PUT /api/sla/{id}`) |
| **2** | Dominios de correo institucional autorizados para registro | Configurado inicialmente en `undc.edu.pe` dentro de `system_settings` (`allowed_institutional_domains`) | Tabla `system_settings` / Configuración |
| **3** | Procedimiento de clasificación del tipo de solicitud (Incidencia vs. Requerimiento) | No se agrega campo adicional al formulario del solicitante; el campo `request_type` queda con valor `POR_DEFINIR` para clasificación interna de Justino | Clasificación de Solicitudes por Justino |
| **4** | Reglas de reapertura y confirmación de satisfacción | Los tickets cerrados mantienen estado terminal `CERRADO`; `reopen_policy_status` queda registrado como pendiente de aprobación institucional | Tabla `system_settings` |
| **5** | Tamaño máximo y formatos definitivos de fotografías adjuntas | Límite configurable de `5 MB` y lista blanca `jpg,jpeg,png,webp` con validación de cabecera binaria | `EvidenceService.cs` y `system_settings` |
