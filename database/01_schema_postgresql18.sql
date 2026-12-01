-- ============================================================================
-- TIDESK — SISTEMA UNIVERSITARIO DE GESTION DE INCIDENCIAS Y REQUERIMIENTOS
-- Universidad Nacional de Cañete (UNDC)
-- Esquema Relacional Principal para PostgreSQL 18 + ASP.NET Core 10 Identity & EF Core
-- ============================================================================

SET client_encoding = 'UTF8';
SET TIME ZONE 'America/Lima';

-- ----------------------------------------------------------------------------
-- 1. TABLAS DE ASP.NET CORE IDENTITY (Autenticación y Roles Autorizados)
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS asp_net_roles (
    id UUID PRIMARY KEY,
    name VARCHAR(64) NOT NULL UNIQUE CHECK (name IN ('decano', 'admin_general', 'soporte', 'admin_redes', 'jefe_practicas', 'solicitante')),
    normalized_name VARCHAR(64) NOT NULL UNIQUE,
    display_name VARCHAR(120) NOT NULL,
    panel_type VARCHAR(30) NOT NULL CHECK (panel_type IN ('consulta', 'administracion', 'soporte', 'tecnico', 'solicitante')),
    description TEXT NOT NULL,
    concurrency_stamp VARCHAR(128) NULL
);

CREATE TABLE IF NOT EXISTS campuses (
    id SERIAL PRIMARY KEY,
    code VARCHAR(30) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    address VARCHAR(255) NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS asp_net_users (
    id UUID PRIMARY KEY,
    user_name VARCHAR(190) NOT NULL UNIQUE,
    normalized_user_name VARCHAR(190) NOT NULL UNIQUE,
    email VARCHAR(190) NOT NULL UNIQUE,
    normalized_email VARCHAR(190) NOT NULL UNIQUE,
    email_confirmed BOOLEAN NOT NULL DEFAULT FALSE,
    password_hash TEXT NULL,
    security_stamp TEXT NOT NULL,
    concurrency_stamp TEXT NULL,
    phone_number VARCHAR(30) NULL,
    phone_number_confirmed BOOLEAN NOT NULL DEFAULT FALSE,
    two_factor_enabled BOOLEAN NOT NULL DEFAULT FALSE,
    lockout_end TIMESTAMPTZ NULL,
    lockout_enabled BOOLEAN NOT NULL DEFAULT TRUE,
    access_failed_count INT NOT NULL DEFAULT 0,
    -- Campos institucionales TIDESK
    full_name VARCHAR(160) NOT NULL,
    document_number VARCHAR(25) NULL,
    department_or_faculty VARCHAR(160) NOT NULL,
    position_title VARCHAR(120) NULL,
    campus_id INT NULL REFERENCES campuses(id) ON DELETE SET NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    -- Autenticación Federada con Google (OAuth 2.0 / OpenID Connect)
    google_sub VARCHAR(120) NULL UNIQUE,
    auth_provider VARCHAR(50) NOT NULL DEFAULT 'local',
    profile_picture TEXT NULL,
    email_verification_code_hash VARCHAR(128) NULL,
    email_verification_expires_at TIMESTAMPTZ NULL,
    password_reset_code_hash VARCHAR(128) NULL,
    password_reset_expires_at TIMESTAMPTZ NULL,
    last_login_at TIMESTAMPTZ NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_aspnet_users_email ON asp_net_users(normalized_email);
CREATE INDEX IF NOT EXISTS idx_aspnet_users_active ON asp_net_users(is_active);

CREATE TABLE IF NOT EXISTS asp_net_user_roles (
    user_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE CASCADE,
    role_id UUID NOT NULL REFERENCES asp_net_roles(id) ON DELETE RESTRICT,
    PRIMARY KEY (user_id, role_id)
);

CREATE TABLE IF NOT EXISTS asp_net_user_claims (
    id SERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE CASCADE,
    claim_type VARCHAR(150) NOT NULL,
    claim_value TEXT NULL
);

CREATE TABLE IF NOT EXISTS asp_net_role_claims (
    id SERIAL PRIMARY KEY,
    role_id UUID NOT NULL REFERENCES asp_net_roles(id) ON DELETE CASCADE,
    claim_type VARCHAR(150) NOT NULL,
    claim_value TEXT NULL
);

-- ----------------------------------------------------------------------------
-- 2. PERMISOS GRANULARES Y TECHO INMUTABLE DE JEFE DE PRACTICAS (JP)
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS permissions (
    id SERIAL PRIMARY KEY,
    code VARCHAR(80) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    module VARCHAR(60) NOT NULL,
    description TEXT NOT NULL,
    is_forbidden_for_jp BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS user_permissions (
    id SERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE CASCADE,
    permission_id INT NOT NULL REFERENCES permissions(id) ON DELETE CASCADE,
    is_granted BOOLEAN NOT NULL DEFAULT TRUE,
    granted_by UUID NULL REFERENCES asp_net_users(id) ON DELETE SET NULL,
    reason TEXT NULL,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    UNIQUE (user_id, permission_id)
);

-- ----------------------------------------------------------------------------
-- 3. CATALOGOS INSTITUCIONALES (Sedes, Areas TI, Categorias, Subcategorias, Servicios, Ubicaciones)
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS it_areas (
    id SERIAL PRIMARY KEY,
    code VARCHAR(40) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    description TEXT NOT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS categories (
    id SERIAL PRIMARY KEY,
    it_area_id INT NOT NULL REFERENCES it_areas(id) ON DELETE RESTRICT,
    code VARCHAR(50) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    description TEXT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_categories_area ON categories(it_area_id);

CREATE TABLE IF NOT EXISTS subcategories (
    id SERIAL PRIMARY KEY,
    category_id INT NOT NULL REFERENCES categories(id) ON DELETE RESTRICT,
    code VARCHAR(60) NOT NULL UNIQUE,
    name VARCHAR(160) NOT NULL,
    description TEXT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_subcategories_cat ON subcategories(category_id);

CREATE TABLE IF NOT EXISTS it_services (
    id SERIAL PRIMARY KEY,
    it_area_id INT NOT NULL REFERENCES it_areas(id) ON DELETE RESTRICT,
    code VARCHAR(50) NOT NULL UNIQUE,
    name VARCHAR(160) NOT NULL,
    description TEXT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS location_types (
    id SERIAL PRIMARY KEY,
    code VARCHAR(40) NOT NULL UNIQUE CHECK (code IN ('AULA', 'LABORATORIO', 'OFICINA_ADMINISTRATIVA', 'OTRO_AMBIENTE')),
    name VARCHAR(120) NOT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE IF NOT EXISTS locations (
    id SERIAL PRIMARY KEY,
    campus_id INT NOT NULL REFERENCES campuses(id) ON DELETE RESTRICT,
    location_type_id INT NOT NULL REFERENCES location_types(id) ON DELETE RESTRICT,
    code VARCHAR(50) NOT NULL UNIQUE,
    name VARCHAR(160) NOT NULL,
    building_or_floor VARCHAR(100) NULL,
    reference VARCHAR(255) NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_locations_campus ON locations(campus_id);

-- ----------------------------------------------------------------------------
-- 4. PRIORIDADES, ESTADOS Y POLITICAS SLA CONFIGURABLES
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS priorities (
    id SERIAL PRIMARY KEY,
    code VARCHAR(30) NOT NULL UNIQUE CHECK (code IN ('BAJA', 'MEDIA', 'ALTA', 'CRITICA')),
    name VARCHAR(60) NOT NULL,
    level INT NOT NULL UNIQUE,
    color_hex VARCHAR(12) NOT NULL,
    is_active BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE IF NOT EXISTS ticket_statuses (
    id SERIAL PRIMARY KEY,
    code VARCHAR(50) NOT NULL UNIQUE,
    name VARCHAR(100) NOT NULL,
    public_label VARCHAR(100) NOT NULL,
    is_terminal BOOLEAN NOT NULL DEFAULT FALSE,
    pauses_sla BOOLEAN NOT NULL DEFAULT FALSE,
    display_order INT NOT NULL DEFAULT 1,
    is_active BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE IF NOT EXISTS sla_policies (
    id SERIAL PRIMARY KEY,
    priority_id INT NOT NULL UNIQUE REFERENCES priorities(id) ON DELETE RESTRICT,
    name VARCHAR(120) NOT NULL,
    first_response_target_minutes INT NOT NULL CHECK (first_response_target_minutes > 0),
    resolution_target_minutes INT NOT NULL CHECK (resolution_target_minutes > 0),
    warning_threshold_percent INT NOT NULL DEFAULT 80 CHECK (warning_threshold_percent BETWEEN 10 AND 99),
    is_provisional_configurable BOOLEAN NOT NULL DEFAULT TRUE,
    is_active BOOLEAN NOT NULL DEFAULT TRUE,
    updated_by UUID NULL REFERENCES asp_net_users(id) ON DELETE SET NULL,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- ----------------------------------------------------------------------------
-- 5. SECUENCIA CONCURRENTE DE CODIGOS DE TICKET (TID-YYYY-NNNN)
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS ticket_sequences (
    year INT PRIMARY KEY,
    last_number INT NOT NULL DEFAULT 0,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE OR REPLACE FUNCTION fn_generate_next_ticket_code(p_year INT)
RETURNS VARCHAR(25)
LANGUAGE plpgsql
AS $$
DECLARE
    v_next INT;
BEGIN
    INSERT INTO ticket_sequences (year, last_number, updated_at)
    VALUES (p_year, 1, NOW())
    ON CONFLICT (year)
    DO UPDATE SET
        last_number = ticket_sequences.last_number + 1,
        updated_at = NOW()
    RETURNING last_number INTO v_next;

    RETURN 'TID-' || LPAD(p_year::TEXT, 4, '0') || '-' || LPAD(v_next::TEXT, 4, '0');
END;
$$;

-- ----------------------------------------------------------------------------
-- 6. TICKETS, ASIGNACIONES, AVANCES, EVIDENCIAS, SOLUCIONES Y HISTORIAL
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS tickets (
    id SERIAL PRIMARY KEY,
    code VARCHAR(25) NOT NULL UNIQUE,
    requester_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    requester_email VARCHAR(190) NOT NULL,
    title VARCHAR(220) NOT NULL,
    description TEXT NOT NULL,
    request_type VARCHAR(40) NOT NULL DEFAULT 'POR_DEFINIR',
    initial_priority_id INT NOT NULL REFERENCES priorities(id) ON DELETE RESTRICT,
    priority_id INT NOT NULL REFERENCES priorities(id) ON DELETE RESTRICT,
    status_id INT NOT NULL REFERENCES ticket_statuses(id) ON DELETE RESTRICT,
    campus_id INT NULL REFERENCES campuses(id) ON DELETE RESTRICT,
    location_id INT NULL REFERENCES locations(id) ON DELETE RESTRICT,
    custom_location VARCHAR(255) NULL,
    it_area_id INT NULL REFERENCES it_areas(id) ON DELETE RESTRICT,
    category_id INT NULL REFERENCES categories(id) ON DELETE RESTRICT,
    subcategory_id INT NULL REFERENCES subcategories(id) ON DELETE RESTRICT,
    it_service_id INT NULL REFERENCES it_services(id) ON DELETE RESTRICT,
    assigned_jp_id UUID NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    handled_directly_by_admin BOOLEAN NOT NULL DEFAULT FALSE,
    classified_by UUID NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    classified_at TIMESTAMPTZ NULL,
    first_response_at TIMESTAMPTZ NULL,
    resolved_at TIMESTAMPTZ NULL,
    closed_at TIMESTAMPTZ NULL,
    closed_by UUID NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_tickets_requester ON tickets(requester_id);
CREATE INDEX IF NOT EXISTS idx_tickets_status ON tickets(status_id);
CREATE INDEX IF NOT EXISTS idx_tickets_priority ON tickets(priority_id);
CREATE INDEX IF NOT EXISTS idx_tickets_assigned_jp ON tickets(assigned_jp_id);
CREATE INDEX IF NOT EXISTS idx_tickets_category ON tickets(category_id);
CREATE INDEX IF NOT EXISTS idx_tickets_created_at ON tickets(created_at);

CREATE TABLE IF NOT EXISTS ticket_assignments (
    id SERIAL PRIMARY KEY,
    ticket_id INT NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
    jp_user_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    assigned_by UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    task_instructions TEXT NOT NULL,
    assignment_status VARCHAR(40) NOT NULL DEFAULT 'ASIGNADA',
    jp_completion_summary TEXT NULL,
    jp_completed_at TIMESTAMPTZ NULL,
    admin_verification_notes TEXT NULL,
    verified_by UUID NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    verified_at TIMESTAMPTZ NULL,
    is_current BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_assignments_ticket ON ticket_assignments(ticket_id);
CREATE INDEX IF NOT EXISTS idx_assignments_jp ON ticket_assignments(jp_user_id, is_current);

CREATE TABLE IF NOT EXISTS ticket_comments (
    id SERIAL PRIMARY KEY,
    ticket_id INT NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
    user_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    entry_type VARCHAR(40) NOT NULL,
    content TEXT NOT NULL,
    is_visible_to_requester BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_comments_ticket ON ticket_comments(ticket_id);

CREATE TABLE IF NOT EXISTS ticket_diagnostics (
    id SERIAL PRIMARY KEY,
    ticket_id INT NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
    registered_by UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    root_cause TEXT NOT NULL,
    technical_findings TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS ticket_solutions (
    id SERIAL PRIMARY KEY,
    ticket_id INT NOT NULL UNIQUE REFERENCES tickets(id) ON DELETE CASCADE,
    registered_by UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    solution_summary VARCHAR(255) NOT NULL,
    solution_details TEXT NOT NULL,
    preventive_recommendations TEXT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS ticket_evidences (
    id SERIAL PRIMARY KEY,
    uuid UUID NOT NULL UNIQUE,
    ticket_id INT NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
    uploaded_by UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    stage VARCHAR(40) NOT NULL,
    original_filename VARCHAR(255) NOT NULL,
    stored_filename VARCHAR(255) NOT NULL UNIQUE,
    mime_type VARCHAR(100) NOT NULL,
    file_extension VARCHAR(20) NOT NULL,
    file_size_bytes INT NOT NULL,
    sha256_checksum VARCHAR(64) NOT NULL,
    is_visible_to_requester BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_evidences_ticket ON ticket_evidences(ticket_id);

CREATE TABLE IF NOT EXISTS ticket_status_history (
    id SERIAL PRIMARY KEY,
    ticket_id INT NOT NULL REFERENCES tickets(id) ON DELETE CASCADE,
    changed_by UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE RESTRICT,
    from_status_id INT NULL REFERENCES ticket_statuses(id) ON DELETE RESTRICT,
    to_status_id INT NOT NULL REFERENCES ticket_statuses(id) ON DELETE RESTRICT,
    from_priority_id INT NULL REFERENCES priorities(id) ON DELETE RESTRICT,
    to_priority_id INT NULL REFERENCES priorities(id) ON DELETE RESTRICT,
    remarks TEXT NULL,
    is_visible_to_requester BOOLEAN NOT NULL DEFAULT TRUE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_history_ticket ON ticket_status_history(ticket_id);

CREATE TABLE IF NOT EXISTS sla_trackings (
    id SERIAL PRIMARY KEY,
    ticket_id INT NOT NULL UNIQUE REFERENCES tickets(id) ON DELETE CASCADE,
    sla_policy_id INT NOT NULL REFERENCES sla_policies(id) ON DELETE RESTRICT,
    priority_id INT NOT NULL REFERENCES priorities(id) ON DELETE RESTRICT,
    started_at TIMESTAMPTZ NOT NULL,
    first_response_target_minutes INT NOT NULL,
    resolution_target_minutes INT NOT NULL,
    first_response_due_at TIMESTAMPTZ NOT NULL,
    resolution_due_at TIMESTAMPTZ NOT NULL,
    first_response_at TIMESTAMPTZ NULL,
    first_response_met BOOLEAN NULL,
    resolved_at TIMESTAMPTZ NULL,
    resolution_met BOOLEAN NULL,
    is_paused BOOLEAN NOT NULL DEFAULT FALSE,
    paused_at TIMESTAMPTZ NULL,
    total_paused_seconds INT NOT NULL DEFAULT 0,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS notifications (
    id SERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES asp_net_users(id) ON DELETE CASCADE,
    ticket_id INT NULL REFERENCES tickets(id) ON DELETE CASCADE,
    event_type VARCHAR(60) NOT NULL,
    title VARCHAR(220) NOT NULL,
    message TEXT NOT NULL,
    is_read BOOLEAN NOT NULL DEFAULT FALSE,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_notifications_user ON notifications(user_id, is_read);

CREATE TABLE IF NOT EXISTS system_settings (
    id SERIAL PRIMARY KEY,
    setting_key VARCHAR(100) NOT NULL UNIQUE,
    setting_value TEXT NOT NULL,
    label VARCHAR(150) NOT NULL,
    is_pending_decision BOOLEAN NOT NULL DEFAULT FALSE,
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- ----------------------------------------------------------------------------
-- 7. AUDITORIA INTERNA PROTEGIDA CONTRA MODIFICACIONES (Sección 9)
-- ----------------------------------------------------------------------------

CREATE TABLE IF NOT EXISTS audit_logs (
    id BIGSERIAL PRIMARY KEY,
    user_id UUID NULL REFERENCES asp_net_users(id) ON DELETE SET NULL,
    user_name VARCHAR(150) NOT NULL,
    user_role VARCHAR(50) NOT NULL,
    action VARCHAR(100) NOT NULL,
    affected_record VARCHAR(120) NOT NULL,
    old_values JSONB NULL,
    new_values JSONB NULL,
    ip_address VARCHAR(45) NULL,
    entry_hash VARCHAR(64) NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_audit_created_at ON audit_logs(created_at);
CREATE INDEX IF NOT EXISTS idx_audit_affected_record ON audit_logs(affected_record);

CREATE OR REPLACE FUNCTION fn_prevent_audit_mutation()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'PROHIBIDO: La bitácora de auditoría interna de TIDESK está protegida contra modificaciones o eliminaciones.';
END;
$$;

DROP TRIGGER IF EXISTS trg_audit_logs_immutable ON audit_logs;
CREATE TRIGGER trg_audit_logs_immutable
BEFORE UPDATE OR DELETE ON audit_logs
FOR EACH ROW EXECUTE FUNCTION fn_prevent_audit_mutation();
