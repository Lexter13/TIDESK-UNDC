using System;
using System.Collections.Generic;

namespace Tidesk.Domain.Constants;

/// <summary>
/// Constantes de Roles, Permisos y Techo Inmutable de Seguridad (Secciones 4, 7 y 11)
/// </summary>
public static class SecurityConstants
{
    // Los 6 roles institucionales diferenciados de TIDESK UNDC
    public const string RoleDecano = "decano";
    public const string RoleAdminGeneral = "admin_general";
    public const string RoleSoporte = "soporte";
    public const string RoleAdminRedes = "admin_redes";
    public const string RoleJefePracticas = "jefe_practicas";
    public const string RoleSolicitante = "solicitante";

    public static readonly IReadOnlySet<string> AuthorizedRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        RoleDecano,
        RoleAdminGeneral,
        RoleSoporte,
        RoleAdminRedes,
        RoleJefePracticas,
        RoleSolicitante
    };

    // Permisos operativos configurables individualmente para un Jefe de Prácticas (JP)
    public const string PermJpViewAssigned = "jp.view_assigned";
    public const string PermJpRegisterProgress = "jp.register_progress";
    public const string PermJpUploadEvidence = "jp.upload_evidence";
    public const string PermJpReportProblem = "jp.report_problem";
    public const string PermJpFinishTask = "jp.finish_task";

    // Facultades EXCLUSIVAS de Justino — PROHIBIDAS de manera absoluta para cualquier JP
    public const string PermTicketsClassify = "tickets.classify";
    public const string PermTicketsChangePriority = "tickets.change_priority";
    public const string PermTicketsAssignJp = "tickets.assign_jp";
    public const string PermTicketsRegisterSolution = "tickets.register_solution";
    public const string PermTicketsClose = "tickets.close";
    public const string PermUsersManage = "users.manage";
    public const string PermSlaManage = "sla.manage";
    public const string PermSettingsManage = "settings.manage";

    public static readonly IReadOnlySet<string> ForbiddenPermissionsForJp = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        PermTicketsClassify,
        PermTicketsChangePriority,
        PermTicketsAssignJp,
        PermTicketsRegisterSolution,
        PermTicketsClose,
        PermUsersManage,
        PermSlaManage,
        PermSettingsManage
    };

    public static readonly IReadOnlyList<string> DefaultJpPermissions = new[]
    {
        PermJpViewAssigned,
        PermJpRegisterProgress,
        PermJpUploadEvidence,
        PermJpReportProblem,
        PermJpFinishTask
    };
}
