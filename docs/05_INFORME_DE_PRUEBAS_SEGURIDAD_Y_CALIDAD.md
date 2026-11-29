# Informe Real de Pruebas Funcionales, Permisos, Seguridad e Integridad — TIDESK
## Universidad Nacional de Cañete (UNDC)

---

## 1. Ejecución Real de Suite Automatizada en C# (`TideskQualityRunner.cs`)

**Comando ejecutado:**
```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:backend\Tests\TideskQualityRunner.exe backend\Tests\TideskQualityRunner.cs
.\backend\Tests\TideskQualityRunner.exe
```

**Fecha de ejecución:** `16/11/2026 11:55:59 (America/Lima)`  
**Resultado global:** **16 / 16 pruebas aprobadas (0 fallidas, 0 advertencias de compilación)**

| Código | Categoría | Caso de Prueba | Resultado Esperado | Resultado Obtenido | Estado |
| :--- | :--- | :--- | :--- | :--- | :---: |
| **TC-01** | Seguridad / Roles | Validación de los 3 únicos roles autorizados | Solo existen `solicitante`, `admin_general`, `jefe_practicas` | 3 roles únicos verificados; prohibidos roles adicionales | **APROBADO** |
| **TC-02** | Autenticación | Registro con correo `@undc.edu.pe` y verificación | Bloquea dominios no autorizados y exige código de verificación | Dominio `@undc.edu.pe` validado y correo verificado antes de acceso | **APROBADO** |
| **TC-03** | Fuerza Bruta | Hashing seguro y bloqueo tras 5 intentos fallidos | Bloquea temporalmente la cuenta al 5to intento fallido | Cuenta bloqueada al 5to intento fallido y hash criptográfico verificado | **APROBADO** |
| **TC-04** | Autenticación | Recuperación segura de contraseña | Token temporal hasheado con expiración | Token temporal hasheado con expiración validado | **APROBADO** |
| **TC-05** | Concurrencia / BD | Generación concurrente de 50 códigos `TID-2026-XXXX` | 50 códigos únicos sin duplicados bajo hilos paralelos | 50 solicitudes concurrentes generaron `TID-2026-0001` a `TID-2026-0050` (0 duplicados) | **APROBADO** |
| **TC-06** | Solicitudes | Restricción de campos en formulario del solicitante | Solicitante no selecciona Categorías ni Servicios de TI | Formulario restringido a campos autorizados | **APROBADO** |
| **TC-07** | Autorización | Clasificación exclusiva por Justino | Bloquea clasificación por JP o Solicitante en backend | Justino clasificó `TID-2026-0001`; JP y Solicitante rechazados con HTTP 403 | **APROBADO** |
| **TC-08** | Autorización | Asignación y reasignación exclusiva por Justino | Prohibido autoasignarse o reasignar para JP | Asignación y reasignación ejecutadas por Justino; autoasignación de JP bloqueada | **APROBADO** |
| **TC-09** | Flujo Operativo | Registro de avances y término de tarea por JP | JP asignado registra avance, foto y marca fin de tarea | JP registró avance y pasó ticket a `TRABAJO_JP_TERMINADO` | **APROBADO** |
| **TC-10** | Regla de Cierre | Cierre definitivo exclusivo por Justino | JP no puede cerrar tickets; solo Justino cierra | Intento de cierre por JP bloqueado (403); cierre definitivo ejecutado por Justino | **APROBADO** |
| **TC-11** | Mínimo Privilegio | Techo inmutable de permisos individuales de JP | Rechaza conceder `tickets.close`, `tickets.assign_jp` o `sla.manage` a JP | Techo de privilegios verificado en `PermissionService` | **APROBADO** |
| **TC-12** | Anti-IDOR | Bloqueo de acceso a tickets de terceros o no asignados | Solicitante B y JP no asignado reciben HTTP 403 | Acceso directo por ID bloqueado con HTTP 403 y registrado en auditoría | **APROBADO** |
| **TC-13** | Archivos Privados | Validación de firma binaria (*Magic Bytes*) en fotografías | Acepta PNG real y rechaza archivo camuflado como `.jpg` | Cabecera binaria validada y almacenamiento privado verificado | **APROBADO** |
| **TC-14** | Políticas SLA | Configuración SLA y recálculo por cambio de prioridad | Recalcula vencimiento al cambiar prioridad de Media a Crítica | SLA recalculado de 1440 min a 240 min y auditado | **APROBADO** |
| **TC-15** | Integridad | Confirmación de contraseña de Justino y baja lógica | Exige contraseña y desactiva lógicamente si hay tickets vinculados | Contraseña verificada y baja lógica aplicada sin destruir historial | **APROBADO** |
| **TC-16** | Auditoría Interna | Bitácora append-only con cadena SHA-256 | Cadena de hashes íntegra e inmutable | 11 eventos encadenados verificados con SHA-256 | **APROBADO** |

---

## 2. Controles de Seguridad Implementados y Riesgos Pendientes

### Controles implementados:
- **Autenticación y Sesiones**: ASP.NET Core Identity con cookies `HttpOnly`, `SameSite=Strict`, bloqueo por fuerza bruta (`MaxFailedAccessAttempts = 5`) y prohibición de almacenar tokens en `localStorage`.
- **Autorización RBAC + Permisos**: Políticas en servidor (`SolicitanteOnly`, `SupportPanel`, `JustinoAdminOnly`) y validación anti-IDOR en `TicketsController` y `EvidencesController`.
- **Protección de Archivos**: Validación de extensión, tamaño máximo (5 MB) y firma binaria (*Magic Bytes*) para JPG/PNG/WEBP, con nombres internos UUID y descarga protegida por controlador.
- **Protección de Base de Datos**: Consultas parametrizadas mediante EF Core, transacciones en operaciones críticas y trigger PostgreSQL `trg_audit_logs_immutable`.

### Limitaciones del entorno actual y riesgos pendientes para producción:
1. En el equipo actual está instalado el **Runtime de ASP.NET Core 10.0.7** y **PostgreSQL 18.6**, faltando únicamente instalar el instalador de **`dotnet-sdk-10.0`** para ejecutar `dotnet publish` en servidor de despliegue.
2. En producción institucional deberá configurarse un certificado TLS/HTTPS válido de la universidad (`*.undc.edu.pe`) y las credenciales SMTP institucionales en variables de entorno del servidor.
