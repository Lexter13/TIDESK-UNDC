-- ============================================================================
-- TIDESK UNDC — MIGRACIÓN SEGURA A ESTRUCTURA JERÁRQUICA DE 6 ROLES (RBAC)
-- Preserva usuarios existentes, incidencias, historial y auditoría sin pérdidas
-- ============================================================================

SET client_encoding = 'UTF8';
SET TIME ZONE 'America/Lima';

BEGIN;

-- 1. Ampliar restricciones de roles permitidos y tipos de panel
ALTER TABLE asp_net_roles DROP CONSTRAINT IF EXISTS asp_net_roles_name_check;
ALTER TABLE asp_net_roles
    ADD CONSTRAINT asp_net_roles_name_check
    CHECK (name IN ('decano', 'admin_general', 'soporte', 'admin_redes', 'jefe_practicas', 'solicitante'));

ALTER TABLE asp_net_roles DROP CONSTRAINT IF EXISTS asp_net_roles_panel_type_check;
ALTER TABLE asp_net_roles
    ADD CONSTRAINT asp_net_roles_panel_type_check
    CHECK (panel_type IN ('consulta', 'administracion', 'soporte', 'tecnico', 'solicitante'));

-- 2. Registrar los 6 roles institucionales de forma idempotente
INSERT INTO asp_net_roles (id, name, normalized_name, display_name, panel_type, description)
VALUES
    ('00000000-0000-0000-0000-000000000004', 'decano', 'DECANO', 'Decano', 'consulta', 'Supervisor institucional con acceso estrictamente de solo lectura.'),
    ('00000000-0000-0000-0000-000000000002', 'admin_general', 'ADMIN_GENERAL', 'Director de Escuela – Administrador General', 'administracion', 'Máxima autoridad administrativa del sistema; gestiona personal, roles, continuidad operativa, reportes y auditoría.'),
    ('00000000-0000-0000-0000-000000000005', 'soporte', 'SOPORTE', 'Responsable de Soporte Tecnológico', 'soporte', 'Responsable operativo de clasificación, priorización, asignación y atención de incidencias.'),
    ('00000000-0000-0000-0000-000000000006', 'admin_redes', 'ADMIN_REDES', 'Administrador de Redes', 'tecnico', 'Responsable de incidencias de redes y conectividad derivadas por Soporte.'),
    ('00000000-0000-0000-0000-000000000003', 'jefe_practicas', 'JEFE_PRACTICAS', 'Jefe de Prácticas (JP)', 'tecnico', 'Personal técnico de apoyo que atiende y cierra incidencias asignadas por Soporte.'),
    ('00000000-0000-0000-0000-000000000001', 'solicitante', 'SOLICITANTE', 'Solicitante Universitario', 'solicitante', 'Miembro de la comunidad universitaria que registra y consulta sus propias solicitudes.')
ON CONFLICT (name) DO UPDATE SET
    display_name = EXCLUDED.display_name,
    panel_type = EXCLUDED.panel_type,
    description = EXCLUDED.description;

-- 3. Asegurar nuevos estados de incidencias sin alterar registros existentes
INSERT INTO ticket_statuses (code, name, public_label, is_terminal, pauses_sla, display_order, is_active)
VALUES
    ('DERIVADO_REDES', 'Derivado a Administrador de Redes', 'Derivado a Redes', FALSE, FALSE, 4, TRUE),
    ('INVALIDADO', 'Invalidado por usuario', 'Invalidado', TRUE, FALSE, 6, TRUE)
ON CONFLICT (code) DO NOTHING;

UPDATE ticket_statuses SET name = 'Derivado a JP', public_label = 'Derivado a JP' WHERE code = 'ASIGNADO';

-- 4. Campos de trazabilidad de rol asignado en tickets (no destructivo)
ALTER TABLE tickets ADD COLUMN IF NOT EXISTS assigned_role VARCHAR(40) NULL;

-- 5. Garantizar inmutabilidad de la bitácora de auditoría
CREATE OR REPLACE FUNCTION fn_prevent_audit_mutation()
RETURNS TRIGGER
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'PROHIBIDO: La bitácora de auditoría interna de TIDESK es inmutable y no puede ser modificada ni eliminada.';
END;
$$;

DROP TRIGGER IF EXISTS trg_audit_logs_immutable ON audit_logs;
CREATE TRIGGER trg_audit_logs_immutable
BEFORE UPDATE OR DELETE ON audit_logs
FOR EACH ROW EXECUTE FUNCTION fn_prevent_audit_mutation();

COMMIT;
