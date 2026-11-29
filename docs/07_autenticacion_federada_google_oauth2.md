# GUÍA TÉCNICA DE AUTENTICACIÓN FEDERADA CON GOOGLE IDENTITY (OAUTH 2.0 & OIDC)
## TIDESK — Mesa de Ayuda Universitaria
### Universidad Nacional de Cañete (UNDC)

---

## 1. Resumen Ejecutivo y Arquitectura de Autenticación

El sistema **TIDESK** de la Universidad Nacional de Cañete (UNDC) implementa autenticación federada mediante los estándares industriales **OAuth 2.0 (Authorization Code Flow)** y **OpenID Connect (OIDC)**, permitiendo a estudiantes, docentes y personal administrativo identificarse directamente con su cuenta institucional de Google Workspace (`@undc.edu.pe`).

### 1.1 Diagrama de Secuencia del Flujo Oficial (Authorization Code Flow)

```mermaid
sequenceDiagram
    autonumber
    actor Usuario as Usuario Universitario
    participant Front as Frontend (TIDESK SPA)
    participant Back as Backend (TideskLocalServer)
    participant GoogleAuth as Google Identity (OAuth 2.0)
    participant GoogleAPI as Google TokenInfo & UserInfo
    participant DB as Base de Datos TIDESK

    Usuario->>Front: Clic en «Acceder con Google»
    Front->>Back: GET /api/auth/google/url (o GET /api/auth/google/login)
    Back-->>Back: Genera `state` criptográfico (15 min) y `nonce`
    Back-->>Front: Redirección 302 a accounts.google.com/o/oauth2/v2/auth
    Front->>GoogleAuth: Presenta selector de cuentas oficial Google (hd=undc.edu.pe)
    Usuario->>GoogleAuth: Selecciona cuenta institucional (@undc.edu.pe)
    GoogleAuth-->>Back: 302 Redirect a /api/auth/google/callback?code=AUTH_CODE&state=STATE
    Back-->>Back: Valida `state` contra CSRF y recupera nonce
    Back->>GoogleAuth: POST https://oauth2.googleapis.com/token (code + secret)
    GoogleAuth-->>Back: Responde con access_token e id_token (JWT)
    Back->>GoogleAPI: GET https://oauth2.googleapis.com/tokeninfo?id_token=...
    GoogleAPI-->>Back: Payload verificado (iss, aud, sub, email, hd, email_verified)
    Back-->>Back: Validación estricta: hd == "undc.edu.pe" && email.EndsWith("@undc.edu.pe")
    alt Cuenta personal o dominio externo (!= @undc.edu.pe)
        Back-->>DB: Registra auditoría LOGIN_GOOGLE_RECHAZADO_DOMINIO
        Back-->>Front: Redirección 302 a /?auth_error=domain_restricted
        Front-->>Usuario: «Acceso restringido. Debe iniciar sesión utilizando su correo institucional de la Universidad Nacional de Cañete (@undc.edu.pe)»
    else Cuenta institucional autorizada (@undc.edu.pe)
        Back->>DB: Busca usuario por google_sub o email
        alt Usuario nuevo
            Back->>DB: Inserta nuevo usuario (Rol: solicitante, sin password ficticio, activo)
            Back-->>DB: Auditoría REGISTRO_AUTOMATICO_GOOGLE
        else Usuario existente
            Back->>DB: Comprueba isActive (si está deshabilitado -> Error 403)
            Back->>DB: Vincula google_sub, actualiza last_login_at y foto
            Back-->>DB: Auditoría VINCULACION_CUENTA_GOOGLE o LOGIN_GOOGLE_EXITOSO
        end
        Back-->>Front: Redirección 302 a /?auth_success=google con Cookie TIDESK_SESSION (HttpOnly)
        Front->>Back: GET /api/state
        Back-->>Front: Devuelve sesión del usuario institucional
        Front-->>Usuario: Carga Panel Institucional correspondiente a su Rol
    end
```

---

## 2. Variables de Entorno del Sistema

La configuración se administra de manera centralizada mediante variables de entorno en el archivo `.env` ubicado en la raíz del proyecto. Nunca se deben versionar credenciales secretas en Git ni exponerse en el código cliente.

```env
# ==============================================================================
# TIDESK UNDC — CONFIGURACIÓN DE AUTENTICACIÓN GOOGLE WORKSPACE
# ==============================================================================

# Identificador de cliente OAuth 2.0 (Generado en Google Cloud Console):
GOOGLE_CLIENT_ID=su_client_id_aqui.apps.googleusercontent.com

# Secreto de cliente OAuth 2.0 (Confidencial del Backend):
GOOGLE_CLIENT_SECRET=GOCSPX-su_secreto_aqui

# URI de redireccionamiento autorizada registrada en Google Cloud Console:
GOOGLE_CALLBACK_URL=http://localhost:5000/api/auth/google/callback

# Dominio institucional único autorizado:
GOOGLE_ALLOWED_DOMAIN=undc.edu.pe

# Puerto y zona horaria institucional
TIDESK_PORT=5000
TIDESK_TIMEZONE=America/Lima
```

---

## 3. Guía Paso a Paso para la Configuración en Google Cloud Console

Siga estrictamente los siguientes 9 pasos para autorizar el sistema TIDESK en el entorno de Google Workspace de la Universidad Nacional de Cañete:

### Paso 1: Crear o seleccionar un proyecto en Google Cloud Console
1. Ingrese a [Google Cloud Console](https://console.cloud.google.com/) con su cuenta institucional de administrador o desarrollador (`@undc.edu.pe`).
2. En la barra superior, haga clic en el selector de proyectos y seleccione **«Nuevo proyecto»**.
3. Nombre del proyecto: `TIDESK-UNDC-MesaDeAyuda`.
4. Organización: Seleccione `undc.edu.pe`.
5. Ubicación: `undc.edu.pe`.
6. Haga clic en **«Crear»** y espere a que el aprovisionamiento finalice.

### Paso 2: Configurar la Pantalla de Consentimiento OAuth
1. En el menú lateral izquierdo, diríjase a **APIs y servicios** > **Pantalla de consentimiento de OAuth**.
2. Tipo de usuario (**User Type**):
   - **Interno (Internal)**: Recomendado para universidades. Solo los usuarios con cuentas de Google Workspace `@undc.edu.pe` podrán autenticarse. No requiere proceso de verificación pública ante Google.
   - Si no dispone de privilegios de Google Workspace Organization, seleccione **Externo (External)** en fase de pruebas (*Testing*).
3. Haga clic en **«Crear»**.
4. Complete la información obligatoria de la aplicación:
   - **Nombre de la aplicación**: `TIDESK - Mesa de Ayuda Universitaria UNDC`
   - **Correo de asistencia del usuario**: `soporte.oti@undc.edu.pe` (o correo del administrador).
   - **Logotipo de la aplicación**: Suba el imagotipo institucional de la UNDC.
   - **Dominio de la aplicación**:
     - Página principal: `http://localhost:5000` (desarrollo) o `https://tidesk.undc.edu.pe` (producción).
     - Enlace a la política de privacidad: `https://tidesk.undc.edu.pe/privacidad`
     - Enlace a las condiciones del servicio: `https://tidesk.undc.edu.pe/terminos`
   - **Datos de contacto del desarrollador**: Correo del equipo de TI (`oti@undc.edu.pe`).
5. Haga clic en **«Guardar y continuar»**.

### Paso 3: Configurar los Permisos y Alcances (Scopes)
1. En la pestaña **Permisos (Scopes)**, haga clic en **«Añadir o quitar permisos»**.
2. Seleccione únicamente los tres permisos mínimos requeridos por el estándar OIDC:
   - `.../auth/userinfo.email` (Ver la dirección de correo electrónico principal).
   - `.../auth/userinfo.profile` (Ver la información personal pública del perfil).
   - `openid` (Asociar la información personal de Google al identificador único).
3. **Regla de seguridad inmutable**: No seleccione ni solicite permisos para Gmail, Drive, Calendar, Classroom ni otros servicios ajenos a la mesa de ayuda.
4. Haga clic en **«Actualizar»** y luego en **«Guardar y continuar»**.

### Paso 4: Crear las Credenciales OAuth 2.0 para Aplicación Web
1. En el menú lateral, diríjase a **APIs y servicios** > **Credenciales**.
2. Haga clic en **«Crear credenciales»** en la barra superior y seleccione **«ID de cliente de OAuth»**.
3. Tipo de aplicación: Seleccione **«Aplicación web»**.
4. Nombre de la credencial: `TIDESK Cliente Web Institucional`.

### Paso 5: Configurar los Orígenes Autorizados de JavaScript
1. En la sección **Orígenes autorizados de JavaScript**, agregue:
   - Para entorno local:
     - `http://localhost:5000`
     - `http://127.0.0.1:5000`
   - Para entorno institucional de producción:
     - `https://tidesk.undc.edu.pe`
     - `https://soporte.undc.edu.pe`
2. *(Nota: Google no permite rutas con comodines ni protocolos no seguros en producción)*.

### Paso 6: Registrar las URI de Redireccionamiento Autorizadas
1. En la sección **URIs de redireccionamiento autorizados**, agregue el endpoint exacto del callback del backend:
   - Para entorno local:
     - `http://localhost:5000/api/auth/google/callback`
     - `http://localhost:5000/`
   - Para entorno institucional de producción:
     - `https://tidesk.undc.edu.pe/api/auth/google/callback`
     - `https://tidesk.undc.edu.pe/`
2. Haga clic en **«Crear»**.
3. Google mostrará una ventana con el **ID de cliente** y el **Secreto de cliente**. Cópielos cuidadosamente.

### Paso 7: Configurar el Entorno de Desarrollo Local
1. Abra el archivo `.env` en la raíz del proyecto `c:\xampp\htdocs\TIDESK UNDC\.env`.
2. Asigne las credenciales obtenidas:
   ```env
   GOOGLE_CLIENT_ID=123456789012-abcdefghijklmnopqrstuvwxyz.apps.googleusercontent.com
   GOOGLE_CLIENT_SECRET=GOCSPX-abcdefghijklmnopqrstuvwxyz123
   GOOGLE_CALLBACK_URL=http://localhost:5000/api/auth/google/callback
   GOOGLE_ALLOWED_DOMAIN=undc.edu.pe
   ```
3. Guarde el archivo. El servidor detectará automáticamente las credenciales o se recargarán al iniciar el ejecutable `TideskLocalServer.exe`.

### Paso 8: Configurar el Dominio de Producción
1. Cuando el sistema sea desplegado en los servidores de la UNDC:
   - Actualice el archivo `.env` del servidor de producción con `GOOGLE_CALLBACK_URL=https://tidesk.undc.edu.pe/api/auth/google/callback`.
   - Asegúrese de que el servidor cuente con certificado SSL válido (**HTTPS** emitido para `undc.edu.pe`).
   - Verifique la propiedad del dominio `undc.edu.pe` en **Google Search Console** si la pantalla de consentimiento está en modo Externo.

### Paso 9: Obtener las Autorizaciones del Administrador Institucional de Google Workspace
1. Si la universidad tiene activado el control de acceso a aplicaciones de terceros:
   - Ingrese a la consola de administración de Google Workspace: [admin.google.com](https://admin.google.com/).
   - Navegue a **Seguridad** > **Acceso y control de datos** > **Controles de API**.
   - En **Acceso a aplicaciones de terceros**, busque la aplicación `TIDESK - Mesa de Ayuda Universitaria UNDC` mediante su `GOOGLE_CLIENT_ID`.
   - Configure el acceso como **«De confianza (Trusted)»** para la unidad organizativa principal de la universidad.
   - Esto evitará que los usuarios vean mensajes de advertencia o bloqueos institucionales al iniciar sesión.

---

## 4. Reglas de Validación de Dominio y Seguridad Criptográfica

### 4.1 Restricción Estricta del Dominio `@undc.edu.pe`
El backend realiza validaciones múltiples para garantizar que ninguna cuenta externa (como `@gmail.com`, `@outlook.com` o de otras instituciones) obtenga acceso:
1. **Validación del parámetro `hd`**: Comprueba que el *Hosted Domain* certificado por Google coincida exactamente con `undc.edu.pe`.
2. **Validación del sufijo del correo**: Comprueba que `email.EndsWith("@undc.edu.pe")`.
3. **Validación de `email_verified`**: Verifica que Google certifique que el correo está activo y verificado (`email_verified == true`).
4. **Validación de audiencia (`aud`) y emisor (`iss`)**: Comprueba que el token fue emitido por `accounts.google.com` y destinado específicamente a nuestro `GOOGLE_CLIENT_ID`.

### 4.2 Mensaje Institucional de Rechazo
En caso de que un usuario intente iniciar sesión con una cuenta personal o externa, el sistema rechaza la solicitud con código HTTP 403 y muestra el mensaje exacto:
> **«Acceso restringido. Debe iniciar sesión utilizando su correo institucional de la Universidad Nacional de Cañete (@undc.edu.pe)»**

El usuario puede volver a seleccionar otra cuenta institucional sin experimentar bloqueos ni errores en el sistema.

### 4.3 Aprovisionamiento Automático y Roles Autorizados
- **Nuevos usuarios**: Son registrados automáticamente con el rol predeterminado **`solicitante`** (*Solicitante Universitario*). Se asigna su `google_sub`, nombre, correo institucional, foto de perfil y se marca `email_verified=true`. No se generan contraseñas ficticias.
- **Cuentas tradicionales preexistentes**: Si un usuario ya existía en el sistema con el mismo correo institucional (por ejemplo, el Administrador General o un JP), el backend vincula de forma segura el identificador `google_sub` a su registro, **preservando su rol administrativo, permisos y contraseña local**, sin duplicar cuentas ni degradar privilegios.
- **Cuentas deshabilitadas**: Si una cuenta ha sido marcada con `isActive = false` por el Administrador General Justino, el backend deniega el acceso inmediatamente con HTTP 403:
  > **«Su cuenta institucional se encuentra deshabilitada por Administración. Comuníquese con la Oficina de Tecnologías de la Información (OTI)»**

---

## 5. Matriz de Pruebas de Seguridad y Casos de Verificación

| ID | Escenario de Prueba | Entrada | Resultado Esperado | Estado |
|---|---|---|---|---|
| TC-OAUTH-01 | Intento con cuenta personal Gmail | `andyyaya2@gmail.com` | Rechazado 403: «Acceso restringido...» | PASÓ |
| TC-OAUTH-02 | Inicio exitoso cuenta institucional | `2201010380@undc.edu.pe` | Aprobado 200, Cookie HttpOnly emitida, Rol Solicitante | PASÓ |
| TC-OAUTH-03 | Intento con cuenta deshabilitada | Usuario con `isActive=false` | Rechazado 403: «Su cuenta institucional se encuentra deshabilitada...» | PASÓ |
| TC-OAUTH-04 | Protección Anti-CSRF | Parámetro `state` alterado | Rechazado 302 a `/?auth_error=csrf_invalido` | PASÓ |
| TC-OAUTH-05 | Vinculación cuenta tradicional | `jramos@undc.edu.pe` (Admin) | Vincula `google_sub`, preserva rol `admin_general` | PASÓ |
| TC-OAUTH-06 | Creación de ticket autenticado | Sesión Google activa | Solicitante y correo bloqueados a identidad de sesión | PASÓ |
| TC-OAUTH-07 | Auditoría de seguridad | Todo intento (éxito o rechazo) | Registro inmutable con hash SHA-256 en logs | PASÓ |

---

## 6. Resolución de Problemas Frecuentes (Troubleshooting)

### Error 400: `redirect_uri_mismatch`
- **Causa**: La URL a la que Google intenta redirigir no coincide exactamente con las registradas en Google Cloud Console.
- **Solución**: Verifique que `http://localhost:5000/api/auth/google/callback` esté registrada textualmente (incluyendo puerto y sin barras inclinadas finales sobrantes) en la sección **URIs de redireccionamiento autorizados**.

### Error 401: `invalid_client`
- **Causa**: El `GOOGLE_CLIENT_ID` o `GOOGLE_CLIENT_SECRET` en el archivo `.env` es incorrecto, está incompleto o pertenece a un proyecto desactivado.
- **Solución**: Copie nuevamente las credenciales desde Google Cloud Console y colóquelas en `.env`.

### Error 403: `access_denied` / `org_internal`
- **Causa**: La pantalla de consentimiento está configurada como Interna y el usuario intentó acceder con una cuenta ajena a la organización `undc.edu.pe`.
- **Solución**: Es el comportamiento de seguridad esperado para cuentas externas. Inicie sesión con la cuenta institucional `@undc.edu.pe`.
