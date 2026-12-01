-- ============================================================================
-- TIDESK — UNIVERSIDAD NACIONAL DE CAÑETE (UNDC)
-- Datos Iniciales Indispensables para PostgreSQL 18
-- ============================================================================

SET client_encoding = 'UTF8';
SET TIME ZONE 'America/Lima';

-- 1. ROLES INSTITUCIONALES (Los 6 roles diferenciados de TIDESK UNDC)
INSERT INTO asp_net_roles (id, name, normalized_name, display_name, panel_type, description)
VALUES
    ('00000000-0000-0000-0000-000000000001', 'solicitante', 'SOLICITANTE', 'Solicitante Universitario', 'solicitante', 'Integrante autorizado de la universidad que registra y consulta sus propias solicitudes.'),
    ('00000000-0000-0000-0000-000000000002', 'admin_general', 'ADMIN_GENERAL', 'Director de Escuela – Administrador General', 'administracion', 'Máxima autoridad administrativa del sistema; gestiona personal, roles, continuidad operativa, reportes y auditoría.'),
    ('00000000-0000-0000-0000-000000000003', 'jefe_practicas', 'JEFE_PRACTICAS', 'Jefe de Prácticas (JP)', 'tecnico', 'Personal técnico de apoyo que atiende y cierra directamente las incidencias que Soporte le asigna.'),
    ('00000000-0000-0000-0000-000000000004', 'decano', 'DECANO', 'Decano', 'consulta', 'Supervisor institucional con acceso estrictamente de solo lectura sobre dashboard, incidencias, reportes y auditoría.'),
    ('00000000-0000-0000-0000-000000000005', 'soporte', 'SOPORTE', 'Responsable de Soporte Tecnológico', 'soporte', 'Encargado operativo principal; clasifica, prioriza, atiende directamente, asigna a JP y deriva a Administrador de Redes.'),
    ('00000000-0000-0000-0000-000000000006', 'admin_redes', 'ADMIN_REDES', 'Administrador de Redes', 'tecnico', 'Especialista que atiende, registra avances y resuelve incidencias de redes y conectividad derivadas por Soporte.')
ON CONFLICT (name) DO UPDATE SET
    display_name = EXCLUDED.display_name,
    panel_type = EXCLUDED.panel_type,
    description = EXCLUDED.description;

-- 2. PERMISOS DEL SISTEMA (Control de acceso basado en roles — RBAC)
INSERT INTO permissions (code, name, module, description, is_forbidden_for_jp)
VALUES
    ('jp.view_assigned', 'Consultar solicitudes asignadas', 'Atención Técnica', 'Permite visualizar únicamente los tickets asignados al técnico.', FALSE),
    ('jp.register_progress', 'Registrar avances y observaciones', 'Atención Técnica', 'Permite registrar avances técnicos y observaciones operativas.', FALSE),
    ('jp.upload_evidence', 'Adjuntar fotografías y evidencias', 'Atención Técnica', 'Permite adjuntar evidencia fotográfica o documental.', FALSE),
    ('jp.report_problem', 'Informar problemas encontrados', 'Atención Técnica', 'Permite reportar bloqueos o problemas detectados en campo.', FALSE),
    ('jp.finish_task', 'Resolver y cerrar tareas asignadas', 'Atención Técnica', 'Permite registrar la solución técnica y cerrar la incidencia asignada.', FALSE),
    -- Permisos operativos del Responsable de Soporte Tecnológico
    ('tickets.classify', 'Clasificar solicitudes', 'Soporte Operativo', 'Asignar categoría y subcategoría a las incidencias.', TRUE),
    ('tickets.change_priority', 'Establecer prioridad definitiva', 'Soporte Operativo', 'Determinar y modificar la prioridad de la incidencia.', TRUE),
    ('tickets.assign', 'Asignar y reasignar incidencias', 'Soporte Operativo', 'Tomar incidencias, asignar a JP o derivar al Administrador de Redes.', TRUE),
    ('reports.export', 'Exportar reportes a Excel', 'Reportes', 'Exportar reportes institucionales y operativos filtrados.', TRUE),
    -- Permisos administrativos exclusivos del Director de Escuela (Administrador General)
    ('users.manage', 'Gestionar personal y roles', 'Administración General', 'Administrar personal técnico, roles autorizados y continuidad operativa.', TRUE),
    ('audit.view', 'Consultar bitácora de auditoría', 'Supervisión y Auditoría', 'Visualizar historial de ingresos, acciones y cambios de rol.', TRUE),
    ('audit.export', 'Exportar bitácora de auditoría', 'Administración General', 'Exportar registros históricos de auditoría institucional.', TRUE)
ON CONFLICT (code) DO NOTHING;

-- 3. PRIORIDADES (Paleta cromática institucional UNDC)
INSERT INTO priorities (code, name, level, color_hex, is_active)
VALUES
    ('BAJA', 'Baja', 1, '#1769E0', TRUE),
    ('MEDIA', 'Media', 2, '#FFD21E', TRUE),
    ('ALTA', 'Alta', 3, '#FF9F00', TRUE),
    ('CRITICA', 'Crítica', 4, '#EF233C', TRUE)
ON CONFLICT (code) DO NOTHING;

-- 4. ESTADOS DE LOS TICKETS
INSERT INTO ticket_statuses (code, name, public_label, is_terminal, pauses_sla, display_order, is_active)
VALUES
    ('PENDIENTE', 'Pendiente de clasificación', 'Pendiente', FALSE, FALSE, 1, TRUE),
    ('EN_ATENCION', 'En atención', 'En atención', FALSE, FALSE, 2, TRUE),
    ('ASIGNADO', 'Derivado a JP', 'Derivado a JP', FALSE, FALSE, 3, TRUE),
    ('DERIVADO_REDES', 'Derivado a Administrador de Redes', 'Derivado a Redes', FALSE, FALSE, 4, TRUE),
    ('CERRADO', 'Resuelto', 'Resuelto', TRUE, FALSE, 5, TRUE),
    ('INVALIDADO', 'Invalidado por usuario', 'Invalidado', TRUE, FALSE, 6, TRUE)
ON CONFLICT (code) DO UPDATE SET
    name = EXCLUDED.name,
    public_label = EXCLUDED.public_label,
    is_terminal = EXCLUDED.is_terminal;

-- 5. POLITICAS SLA CONFIGURABLES (Provisionales hasta definición oficial)
INSERT INTO sla_policies (priority_id, name, first_response_target_minutes, resolution_target_minutes, warning_threshold_percent, is_provisional_configurable, is_active)
SELECT id, 'Política SLA Prioridad Baja (Configurable)', 240, 2880, 80, TRUE, TRUE FROM priorities WHERE code = 'BAJA'
ON CONFLICT (priority_id) DO NOTHING;

INSERT INTO sla_policies (priority_id, name, first_response_target_minutes, resolution_target_minutes, warning_threshold_percent, is_provisional_configurable, is_active)
SELECT id, 'Política SLA Prioridad Media (Configurable)', 120, 1440, 80, TRUE, TRUE FROM priorities WHERE code = 'MEDIA'
ON CONFLICT (priority_id) DO NOTHING;

INSERT INTO sla_policies (priority_id, name, first_response_target_minutes, resolution_target_minutes, warning_threshold_percent, is_provisional_configurable, is_active)
SELECT id, 'Política SLA Prioridad Alta (Configurable)', 60, 480, 75, TRUE, TRUE FROM priorities WHERE code = 'ALTA'
ON CONFLICT (priority_id) DO NOTHING;

INSERT INTO sla_policies (priority_id, name, first_response_target_minutes, resolution_target_minutes, warning_threshold_percent, is_provisional_configurable, is_active)
SELECT id, 'Política SLA Prioridad Crítica (Configurable)', 30, 240, 70, TRUE, TRUE FROM priorities WHERE code = 'CRITICA'
ON CONFLICT (priority_id) DO NOTHING;

-- 6. SEDES UNIVERSITARIAS UNDC
INSERT INTO campuses (code, name, address, is_active)
VALUES
    ('SEDE-SL', 'Local Académico San Luis', 'Panamericana Sur Km 141, San Luis - Cañete', TRUE),
    ('SEDE-SA', 'Local Académico San Agustín / Casa de la Cultura', 'San Vicente de Cañete', TRUE),
    ('SEDE-CENTRAL', 'Sede Central Administrativa UNDC', 'San Vicente de Cañete', TRUE)
ON CONFLICT (code) DO NOTHING;

-- 7. TIPOS DE AMBIENTES Y UBICACIONES
INSERT INTO location_types (code, name, is_active)
VALUES
    ('AULA', 'Aulas', TRUE),
    ('LABORATORIO', 'Laboratorios', TRUE),
    ('OFICINA_ADMINISTRATIVA', 'Oficinas administrativas', TRUE),
    ('OTRO_AMBIENTE', 'Otros ambientes universitarios', TRUE)
ON CONFLICT (code) DO NOTHING;

INSERT INTO locations (campus_id, location_type_id, code, name, building_or_floor, reference, is_active)
VALUES
    ((SELECT id FROM campuses WHERE code = 'SEDE-SL'), (SELECT id FROM location_types WHERE code = 'AULA'), 'SL-AULA-101', 'Aula 101 - Pabellón Académico A', 'Piso 1', 'Pabellón A', TRUE),
    ((SELECT id FROM campuses WHERE code = 'SEDE-SL'), (SELECT id FROM location_types WHERE code = 'AULA'), 'SL-AULA-202', 'Aula 202 - Pabellón Académico A', 'Piso 2', 'Pabellón A', TRUE),
    ((SELECT id FROM campuses WHERE code = 'SEDE-SL'), (SELECT id FROM location_types WHERE code = 'LABORATORIO'), 'SL-LAB-01', 'Laboratorio de Cómputo 01 — Ingeniería de Sistemas', 'Piso 1', 'Pabellón B', TRUE),
    ((SELECT id FROM campuses WHERE code = 'SEDE-SL'), (SELECT id FROM location_types WHERE code = 'LABORATORIO'), 'SL-LAB-02', 'Laboratorio de Redes y Conectividad 02', 'Piso 2', 'Pabellón B', TRUE),
    ((SELECT id FROM campuses WHERE code = 'SEDE-SA'), (SELECT id FROM location_types WHERE code = 'LABORATORIO'), 'SA-LAB-01', 'Laboratorio de Cómputo General — San Agustín', 'Piso 2', 'Edificio Principal', TRUE),
    ((SELECT id FROM campuses WHERE code = 'SEDE-CENTRAL'), (SELECT id FROM location_types WHERE code = 'OFICINA_ADMINISTRATIVA'), 'ADM-OTI', 'Oficina de Tecnologías de la Información (OTI)', 'Piso 2', 'Sede Central', TRUE),
    ((SELECT id FROM campuses WHERE code = 'SEDE-CENTRAL'), (SELECT id FROM location_types WHERE code = 'OTRO_AMBIENTE'), 'ADM-AUD', 'Auditorio Institucional UNDC', 'Piso 1', 'Sede Central', TRUE)
ON CONFLICT (code) DO NOTHING;

-- 8. AREAS DE TI, CATEGORIAS, SUBCATEGORIAS Y SERVICIOS DE TI
INSERT INTO it_areas (code, name, description, is_active)
VALUES
    ('AREA-INFRA', 'Soporte Técnico e Infraestructura', 'Habilitación de aulas y laboratorios, preparación de PCs, fallas de equipos y conectividad.', TRUE),
    ('AREA-AULA-VIRTUAL', 'Administración del Aula Virtual', 'Vinculación de docentes, asignación de rol docente, incorporación de alumnos y accesos.', TRUE),
    ('AREA-SISTEMAS-ACAD', 'Sistemas Académicos y Procedimientos', 'Apoyo operativo relacionado con plataformas académicas institucionales.', TRUE),
    ('AREA-ADMIN-LOG', 'Gestión Administrativa y Logística de TI', 'Reportes técnicos y seguimiento de requerimientos de materiales.', TRUE)
ON CONFLICT (code) DO NOTHING;

INSERT INTO categories (it_area_id, code, name, description, is_active)
VALUES
    ((SELECT id FROM it_areas WHERE code = 'AREA-INFRA'), 'CAT-LAB-AULA', 'Habilitación de Aulas y Laboratorios', 'Preparación de equipos, software y proyectores.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-INFRA'), 'CAT-HARDWARE', 'Fallas de Equipos Informáticos', 'Atención de averías en PCs, proyectores e impresoras.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-INFRA'), 'CAT-CONECTIVIDAD', 'Conectividad, Redes e Internet', 'Problemas de acceso a Internet y red cableada/Wi-Fi.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-AULA-VIRTUAL'), 'CAT-AV-GESTION', 'Gestión de Cursos y Usuarios en Aula Virtual', 'Registro de docentes, alumnos y accesos.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-SISTEMAS-ACAD'), 'CAT-APOYO-ACAD', 'Apoyo en Sistemas Académicos', 'Orientación y procedimientos académicos autorizados.', TRUE)
ON CONFLICT (code) DO NOTHING;

INSERT INTO subcategories (category_id, code, name, description, is_active)
VALUES
    ((SELECT id FROM categories WHERE code = 'CAT-LAB-AULA'), 'SUB-PREP-SW', 'Instalación y preparación de software académico', 'Configuración de programas en laboratorio.', TRUE),
    ((SELECT id FROM categories WHERE code = 'CAT-LAB-AULA'), 'SUB-HAB-PROY', 'Habilitación de proyector multimedia y audio', 'Acondicionamiento de aula.', TRUE),
    ((SELECT id FROM categories WHERE code = 'CAT-HARDWARE'), 'SUB-FALLA-PC', 'Falla de encendido o componentes de estación de trabajo', 'Diagnóstico de hardware.', TRUE),
    ((SELECT id FROM categories WHERE code = 'CAT-CONECTIVIDAD'), 'SUB-SIN-RED', 'Sin acceso a Internet en ambiente universitario', 'Revisión de punto de red o AP.', TRUE),
    ((SELECT id FROM categories WHERE code = 'CAT-AV-GESTION'), 'SUB-VINC-DOC', 'Vinculación de docente e incorporación de alumnos', 'Soporte Aula Virtual.', TRUE),
    ((SELECT id FROM categories WHERE code = 'CAT-APOYO-ACAD'), 'SUB-PROC-ACAD', 'Apoyo operativo en cargas y registros autorizados', 'Procedimiento institucional.', TRUE)
ON CONFLICT (code) DO NOTHING;

INSERT INTO it_services (it_area_id, code, name, description, is_active)
VALUES
    ((SELECT id FROM it_areas WHERE code = 'AREA-INFRA'), 'SRV-SOPORTE-CAMPO', 'Servicio de Soporte Técnico Presencial en Aulas y Laboratorios', 'Atención técnica en ambientes académicos.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-INFRA'), 'SRV-REDES', 'Servicio de Conectividad e Internet Institucional', 'Gestión de red universitaria.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-AULA-VIRTUAL'), 'SRV-AULA-VIRTUAL', 'Servicio de Administración de Aula Virtual UNDC', 'Soporte a plataforma virtual.', TRUE),
    ((SELECT id FROM it_areas WHERE code = 'AREA-SISTEMAS-ACAD'), 'SRV-APOYO-SISTEMAS', 'Servicio de Orientación en Sistemas Académicos', 'Asistencia operativa autorizada.', TRUE)
ON CONFLICT (code) DO NOTHING;

-- 9. DECISIONES PENDIENTES CONFIGURABLES (Sección 17)
INSERT INTO system_settings (setting_key, setting_value, label, is_pending_decision)
VALUES
    ('allowed_institutional_domains', 'undc.edu.pe', 'Dominios de correo institucional autorizados', TRUE),
    ('evidence_max_size_mb', '5', 'Tamaño máximo de fotografías adjuntas (MB)', TRUE),
    ('evidence_allowed_formats', 'jpg,jpeg,png,webp', 'Formatos de fotografía autorizados', TRUE),
    ('sla_times_status', 'PROVISIONAL_CONFIGURABLE_POR_JUSTINO', 'Estado de definición de tiempos SLA', TRUE),
    ('reopen_policy_status', 'PENDIENTE_DE_APROBACION_INSTITUCIONAL', 'Regla de reapertura de tickets cerrados', TRUE)
ON CONFLICT (setting_key) DO NOTHING;
