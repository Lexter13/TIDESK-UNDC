# TIDESK — Sistema Universitario de Gestión de Incidencias y Requerimientos
### Universidad Nacional de Cañete (UNDC) · Mesa de Ayuda Universitaria

**TIDESK** es una aplicación web institucional desarrollada bajo una arquitectura de **Monolito Modular** para centralizar, clasificar, asignar, supervisar y cerrar las solicitudes de soporte tecnológico de la **Universidad Nacional de Cañete (UNDC)** con control de SLA y auditoría interna inmutable.

---

## 1. Arquitectura y Tecnologías Obligatorias

| Capa | Tecnología |
| :--- | :--- |
| **Backend** | C#, **ASP.NET Core 10 LTS** (`net10.0`), Entity Framework Core 10, ASP.NET Core Identity, API REST |
| **Frontend** | **Angular 22**, TypeScript 5.8, HTML5, SCSS, Componentes institucionales UNDC |
| **Base de Datos** | **PostgreSQL 18** (`Npgsql.EntityFrameworkCore.PostgreSQL`) |
| **Zona Horaria y Formato** | `America/Lima` (UTC-5) · Formato de fecha `DD/MM/AAAA` |

---

## 2. Estructura del Proyecto

```text
TIDESK UNDC/
├── Tidesk.sln                                  # Solución Visual Studio (.NET 10 Modular Monolith)
├── docker-compose.yml                          # Orquestación opcional para PostgreSQL 18
├── backend/
│   ├── Domain/                                 # Entidades, constantes de roles/permisos y Máquina de Estados
│   ├── Application/                            # DTOs, validaciones y contratos de servicios
│   ├── Infrastructure/                         # TideskDbContext (EF Core + Identity), Migraciones y Servicios
│   ├── API/                                    # Controladores REST, Políticas RBAC, Antiforgery CSRF y Program.cs
│   └── Tests/                                  # Suite de pruebas automatizadas (xUnit y TideskQualityRunner.cs)
├── frontend/
│   ├── package.json                            # Configuración Angular 22 + TypeScript
│   ├── angular.json                            # Configuración de compilación SPA Angular
│   ├── src/                                    # Módulos Angular (Login, Panel Solicitante, Panel Soporte)
│   └── dist/                                   # Compilado listo para visualización y pruebas E2E
├── database/
│   ├── 01_schema_postgresql18.sql              # DDL completo PostgreSQL 18 + Triggers Append-Only de Auditoría
│   └── 02_seed_institutional_undc.sql          # Catálogos iniciales UNDC (Roles, Permisos, Sedes, Áreas, SLA)
├── docs/                                       # Documentación técnica, manuales de usuario e informe de calidad
└── evidence/                                   # Capturas reales de los módulos del sistema funcionando
```

---

## 3. Requisitos e Instalación Paso a Paso

### 3.1. Base de Datos PostgreSQL 18
En el equipo local se encuentra instalado **PostgreSQL 18.6** (`C:\Program Files\PostgreSQL\18\bin\psql.exe`). Para inicializar la base de datos `tidesk_undc`:

```powershell
# 1. Crear la base de datos en PostgreSQL 18
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U postgres -c "CREATE DATABASE tidesk_undc ENCODING 'UTF8';"

# 2. Aplicar el esquema relacional y triggers de auditoría inmutable
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U postgres -d tidesk_undc -f database\01_schema_postgresql18.sql

# 3. Cargar los catálogos institucionales iniciales de la UNDC
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U postgres -d tidesk_undc -f database\02_seed_institutional_undc.sql
```

### 3.2. Backend ASP.NET Core 10 LTS
1. Copie `backend/API/appsettings.example.json` a `backend/API/appsettings.Development.json` y configure la cadena de conexión `PostgreSqlConnection` mediante variables de entorno o User Secrets (nunca almacene contraseñas en el código fuente).
2. Ejecute el backend:
```powershell
cd backend\API
dotnet restore
dotnet ef database update
dotnet run
```
> **Nota de diagnóstico del entorno local:** En este equipo se encuentra instalado el **Runtime de ASP.NET Core 10.0.7** (`C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App\10.0.7`), pero aún no se ha instalado el paquete **`.NET 10 SDK`** (`C:\Program Files\dotnet\sdk`). Una vez instalado `.NET 10 SDK`, los comandos `dotnet build` y `dotnet run` compilarán directamente la solución `Tidesk.sln`. Mientras tanto, puede ejecutar el verificador compilado en C# con el compilador nativo del sistema:
```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:backend\Tests\TideskQualityRunner.exe backend\Tests\TideskQualityRunner.cs
.\backend\Tests\TideskQualityRunner.exe
```

### 3.3. Frontend Angular 22
```powershell
cd frontend
npm install
npm start
```
La aplicación Angular se servirá en `http://localhost:4200` conectada a la API REST mediante cookies seguras `HttpOnly` (`withCredentials: true`), sin exponer tokens en `localStorage`.
 Adicionalmente, la versión compilada en [`frontend/dist/index.html`](file:///c:/xampp/htdocs/TIDESK%20UNDC/frontend/dist/index.html) puede abrirse directamente en el navegador.

---

## 4. Documentación y Manuales Entregados

1. [01_DOCUMENTACION_TECNICA_Y_ARQUITECTURA.md](file:///c:/xampp/htdocs/TIDESK%20UNDC/docs/01_DOCUMENTACION_TECNICA_Y_ARQUITECTURA.md)
2. [02_MANUAL_DEL_SOLICITANTE.md](file:///c:/xampp/htdocs/TIDESK%20UNDC/docs/02_MANUAL_DEL_SOLICITANTE.md)
3. [03_MANUAL_DE_JUSTINO_ADMINISTRADOR.md](file:///c:/xampp/htdocs/TIDESK%20UNDC/docs/03_MANUAL_DE_JUSTINO_ADMINISTRADOR.md)
4. [04_MANUAL_DEL_JEFE_DE_PRACTICAS_JP.md](file:///c:/xampp/htdocs/TIDESK%20UNDC/docs/04_MANUAL_DEL_JEFE_DE_PRACTICAS_JP.md)
5. [05_INFORME_DE_PRUEBAS_SEGURIDAD_Y_CALIDAD.md](file:///c:/xampp/htdocs/TIDESK%20UNDC/docs/05_INFORME_DE_PRUEBAS_SEGURIDAD_Y_CALIDAD.md)
6. [06_DECISIONES_PENDIENTES_CONFIGURABLES.md](file:///c:/xampp/htdocs/TIDESK%20UNDC/docs/06_DECISIONES_PENDIENTES_CONFIGURABLES.md)
