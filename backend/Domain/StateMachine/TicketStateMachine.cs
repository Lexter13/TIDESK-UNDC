using System;
using System.Collections.Generic;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;

namespace Tidesk.Domain.StateMachine;

/// <summary>
/// Máquina de Estados del Dominio para Tickets de TIDESK (Secciones 6 y 7)
/// Garantiza que JUSTINO sea el único que clasifica, asigna/reasigna, resuelve y cierra definitivamente.
/// </summary>
public static class TicketStateMachine
{
    public const string StatusPendiente = "PENDIENTE";
    public const string StatusAsignado = "ASIGNADO";
    public const string StatusEnAtencion = "EN_ATENCION";
    public const string StatusTrabajoJpTerminado = "TRABAJO_JP_TERMINADO";
    public const string StatusResuelto = "RESUELTO";
    public const string StatusCerrado = "CERRADO";

    private static readonly Dictionary<string, HashSet<string>> ValidTransitions = new(StringComparer.OrdinalIgnoreCase)
    {
        [StatusPendiente] = new(StringComparer.OrdinalIgnoreCase)
        {
            StatusAsignado,
            StatusEnAtencion,
            StatusResuelto
        },
        [StatusAsignado] = new(StringComparer.OrdinalIgnoreCase)
        {
            StatusEnAtencion,
            StatusTrabajoJpTerminado,
            StatusResuelto
        },
        [StatusEnAtencion] = new(StringComparer.OrdinalIgnoreCase)
        {
            StatusAsignado,
            StatusTrabajoJpTerminado,
            StatusResuelto
        },
        [StatusTrabajoJpTerminado] = new(StringComparer.OrdinalIgnoreCase)
        {
            StatusAsignado,
            StatusEnAtencion,
            StatusResuelto,
            StatusCerrado
        },
        [StatusResuelto] = new(StringComparer.OrdinalIgnoreCase)
        {
            StatusCerrado,
            StatusEnAtencion
        },
        [StatusCerrado] = new(StringComparer.OrdinalIgnoreCase)()
    };

    public static (bool IsAllowed, string Reason) ValidateTransition(
        string fromStatusCode,
        string toStatusCode,
        string actorRole,
        Guid actorUserId,
        Ticket ticket,
        bool jpHasFinishPermission = true)
    {
        if (string.Equals(fromStatusCode, toStatusCode, StringComparison.OrdinalIgnoreCase))
        {
            return (true, "Mismo estado.");
        }

        if (!ValidTransitions.TryGetValue(fromStatusCode, out var allowedTargets) || !allowedTargets.Contains(toStatusCode))
        {
            return (false, $"La transición de '{fromStatusCode}' hacia '{toStatusCode}' no es válida.");
        }

        // Regla fundamental (Sección 7): Justino es el único responsable del cierre definitivo y solución final
        if ((string.Equals(toStatusCode, StatusCerrado, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(toStatusCode, StatusResuelto, StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(actorRole, SecurityConstants.RoleAdminGeneral, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "JUSTINO (Administrador General) es el único usuario autorizado para resolver y cerrar definitivamente los tickets.");
        }

        if (string.Equals(actorRole, SecurityConstants.RoleJefePracticas, StringComparison.OrdinalIgnoreCase))
        {
            if (ticket.AssignedJpId != actorUserId)
            {
                return (false, "Un Jefe de Prácticas solo puede intervenir en solicitudes que Justino le haya asignado.");
            }
            if (!string.Equals(toStatusCode, StatusEnAtencion, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(toStatusCode, StatusTrabajoJpTerminado, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "El Jefe de Prácticas no está autorizado para ejecutar esta transición de estado.");
            }
            if (string.Equals(toStatusCode, StatusTrabajoJpTerminado, StringComparison.OrdinalIgnoreCase) && !jpHasFinishPermission)
            {
                return (false, "El Jefe de Prácticas no tiene habilitado el permiso individual para indicar fin de tarea.");
            }
        }

        if (string.Equals(actorRole, SecurityConstants.RoleSolicitante, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "El solicitante no puede cambiar directamente el estado del ticket.");
        }

        return (true, "Transición autorizada.");
    }
}
