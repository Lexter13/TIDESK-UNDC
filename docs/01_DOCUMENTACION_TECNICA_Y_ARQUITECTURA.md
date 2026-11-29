# Documentación Técnica y Arquitectura del Sistema TIDESK
## Universidad Nacional de Cañete (UNDC)

---

## 1. Arquitectura de Monolito Modular

TIDESK se ha diseñado bajo el patrón de **Monolito Modular**, separando estrictamente las responsabilidades en cuatro proyectos dentro de `backend/` y una aplicación SPA en `frontend/`, conectados a una única base de datos relacional **PostgreSQL 18**:

1. **`Tidesk.Domain` (`backend/Domain/`)**:
   - Contiene las entidades de negocio puras (`ApplicationUser`, `ApplicationRole`, `Ticket`, `TicketAssignment`, `SlaPolicy`, `SlaTracking`, `AuditLog`, etc.).
   - Define las constantes inmutables de seguridad (`SecurityConstants.cs`) y la máquina de estados (`TicketStateMachine.cs`).
2. **`Tidesk.Application` (`backend/Application/`)**:
   - Contiene los contratos de entrada/salida (`DTOs`) con anotaciones de validación (`[Required]`, `[EmailAddress]`, `[MinLength]`, `[Range]`) y las interfaces de los servicios de aplicación (`ITicketService`, `IPermissionService`, `IAuditService`, `IEvidenceService`).
3. **`Tidesk.Infrastructure` (`backend/Infrastructure/`)**:
   - Implementa `TideskDbContext` heredando de `IdentityDbContext<ApplicationUser, ApplicationRole, Guid>` para **PostgreSQL 18** (`Npgsql.EntityFrameworkCore.PostgreSQL`).
   - Implementa las migraciones de Entity Framework Core, la generación transaccional de códigos `TID-2026-XXXX`, el almacenamiento privado de fotografías con validación de *Magic Bytes*, y el servicio de auditoría encadenada con SHA-256.
4. **`Tidesk.Api` (`backend/API/`)**:
   - Expone los controladores REST protegidos con políticas de autorización de ASP.NET Core (`SolicitanteOnly`, `SupportPanel`, `JustinoAdminOnly`), protección contra fuerza bruta (`RateLimiter`), protección CSRF (`IAntiforgery`), y sesiones basadas en cookies `HttpOnly` (`SameSiteMode.Strict`).
5. **`frontend` (`frontend/`)**:
   - Aplicación **Angular 22 + TypeScript** que consume la API REST enviando credenciales por cookie `HttpOnly` (`withCredentials: true`), sin guardar jamás tokens ni secretos en `localStorage`.

---

## 2. Matriz de Roles y Permisos (Mínimo Privilegio)

Existen únicamente **dos paneles** y **tres roles institucionales**:

| Operación / Capacidad | Solicitante (`solicitante`) | Jefe de Prácticas (`jefe_practicas`) | Administrador General — Justino (`admin_general`) |
| :--- | :---: | :---: | :---: |
| Registrar solicitud (sin categorías ni servicios TI) | Sí | No | Sí |
| Consultar solicitudes propias | Sí | No | Sí |
| Consultar solicitudes de terceros (Anti-IDOR) | **Bloqueado (403)** | **Bloqueado (403)** | Sí (Supervisión total) |
| Consultar tareas asignadas por Justino | No | Sí (`jp.view_assigned`) | Sí |
| Clasificar ticket (Categoría, Subcategoría, Servicio) | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| Modificar prioridad definitiva (con recálculo SLA) | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| Asignar o reasignar tickets a un JP | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| Autoasignarse tickets | **Bloqueado (403)** | **Bloqueado (403)** | Sí (Atención directa) |
| Registrar avances, observaciones y fotografías | Solo en su ticket | Solo en ticket asignado | Sí |
| Indicar término de trabajo asignado | No | Sí (`jp.finish_task`) | N/A |
| Registrar solución definitiva institucional | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| **Cerrar definitivamente el ticket** | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| Administrar usuarios y permisos individuales de JP | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| Configurar políticas SLA y catálogos generales | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |
| Consultar bitácora de auditoría interna | **Bloqueado (403)** | **Bloqueado (403)** | **Exclusivo Justino** |

---

## 3. Modelo de Datos PostgreSQL 18 e Integridad

El esquema [`database/01_schema_postgresql18.sql`](file:///c:/xampp/htdocs/TIDESK%20UNDC/database/01_schema_postgresql18.sql) implementa:
- **Unicidad concurrente de códigos de ticket**: La función transaccional `fn_generate_next_ticket_code(p_year INT)` utiliza `INSERT INTO ticket_sequences ... ON CONFLICT (year) DO UPDATE SET last_number = ticket_sequences.last_number + 1 RETURNING last_number`, garantizando bloqueo atómico de fila en PostgreSQL 18.
- **Integridad referencial (`ON DELETE RESTRICT`)**: Ninguna categoría, sede, ubicación o usuario vinculado a tickets históricos puede eliminarse físicamente en cascada.
- **Inmutabilidad de Auditoría Interna**: El trigger `trg_audit_logs_immutable` ejecuta `fn_prevent_audit_mutation()`, impidiendo cualquier sentencia `UPDATE` o `DELETE` sobre la tabla `audit_logs`.
