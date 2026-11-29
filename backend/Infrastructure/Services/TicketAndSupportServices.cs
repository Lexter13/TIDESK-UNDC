using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tidesk.Application.DTOs;
using Tidesk.Application.Interfaces;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Domain.StateMachine;
using Tidesk.Infrastructure.Persistence;

namespace Tidesk.Infrastructure.Services;

/// <summary>
/// Servicio de Aplicación/Infraestructura para el Ciclo de Vida de Tickets (Secciones 5, 6 y 7)
/// </summary>
public class TicketService : ITicketService
{
    private readonly TideskDbContext _db;
    private readonly IAuditService _audit;
    private readonly IPermissionService _permissions;

    public TicketService(TideskDbContext db, IAuditService audit, IPermissionService permissions)
    {
        _db = db;
        _audit = audit;
        _permissions = permissions;
    }

    public async Task<Ticket> CreateTicketAsync(ApplicationUser requester, CreateTicketRequestDto dto)
    {
        if (!requester.EmailConfirmed)
        {
            throw new InvalidOperationException("El correo institucional debe estar verificado antes de registrar solicitudes.");
        }

        if (dto.LocationId == null && string.IsNullOrWhiteSpace(dto.CustomLocation))
        {
            throw new InvalidOperationException("Debe seleccionar un ambiente del catálogo o escribir manualmente la ubicación.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();

        var now = DateTimeOffset.UtcNow;
        var limaYear = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(now, "SA Pacific Standard Time").Year;

        var seq = await _db.TicketSequences.FirstOrDefaultAsync(s => s.Year == limaYear);
        if (seq == null)
        {
            seq = new TicketSequence { Year = limaYear, LastNumber = 1, UpdatedAt = now };
            _db.TicketSequences.Add(seq);
        }
        else
        {
            seq.LastNumber += 1;
            seq.UpdatedAt = now;
        }
        await _db.SaveChangesAsync();

        var uniqueCode = $"TID-{limaYear:D4}-{seq.LastNumber:D4}";
        var pendingStatus = await _db.TicketStatuses.FirstAsync(s => s.Code == TicketStateMachine.StatusPendiente);
        var slaPolicy = await _db.SlaPolicies.FirstAsync(p => p.PriorityId == dto.PriorityId);

        var ticket = new Ticket
        {
            Code = uniqueCode,
            RequesterId = requester.Id,
            RequesterEmail = requester.Email ?? string.Empty,
            Title = dto.Title.Trim(),
            Description = dto.Description.Trim(),
            InitialPriorityId = dto.PriorityId,
            PriorityId = dto.PriorityId,
            StatusId = pendingStatus.Id,
            CampusId = dto.CampusId ?? requester.CampusId,
            LocationId = dto.LocationId,
            CustomLocation = dto.CustomLocation?.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.Tickets.Add(ticket);
        await _db.SaveChangesAsync();

        _db.SlaTrackings.Add(new SlaTracking
        {
            TicketId = ticket.Id,
            SlaPolicyId = slaPolicy.Id,
            PriorityId = dto.PriorityId,
            StartedAt = now,
            FirstResponseTargetMinutes = slaPolicy.FirstResponseTargetMinutes,
            ResolutionTargetMinutes = slaPolicy.ResolutionTargetMinutes,
            FirstResponseDueAt = now.AddMinutes(slaPolicy.FirstResponseTargetMinutes),
            ResolutionDueAt = now.AddMinutes(slaPolicy.ResolutionTargetMinutes),
            UpdatedAt = now
        });

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticket.Id,
            ChangedBy = requester.Id,
            ToStatusId = pendingStatus.Id,
            ToPriorityId = dto.PriorityId,
            Remarks = $"Solicitud registrada con código {uniqueCode}.",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        await _audit.LogEventAsync(
            requester.Id,
            requester.FullName,
            SecurityConstants.RoleSolicitante,
            "CREACION_TICKET",
            uniqueCode,
            null,
            new { ticket.Code, ticket.Title, ticket.PriorityId, ticket.LocationId, ticket.CustomLocation });

        return ticket;
    }

    public async Task ClassifyTicketAsync(ApplicationUser admin, int ticketId, ClassifyTicketRequestDto dto)
    {
        var ticket = await _db.Tickets.Include(t => t.Status).FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var oldState = new { ticket.ItAreaId, ticket.CategoryId, ticket.SubcategoryId, ticket.ItServiceId, ticket.PriorityId };
        var now = DateTimeOffset.UtcNow;

        ticket.ItAreaId = dto.ItAreaId;
        ticket.CategoryId = dto.CategoryId;
        ticket.SubcategoryId = dto.SubcategoryId;
        ticket.ItServiceId = dto.ItServiceId;
        ticket.PriorityId = dto.PriorityId;
        ticket.ClassifiedBy = admin.Id;
        ticket.ClassifiedAt = now;
        ticket.FirstResponseAt ??= now;
        ticket.UpdatedAt = now;

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticket.Id,
            ChangedBy = admin.Id,
            FromStatusId = ticket.StatusId,
            ToStatusId = ticket.StatusId,
            ToPriorityId = dto.PriorityId,
            Remarks = dto.Notes ?? "Clasificación técnica realizada por Justino.",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            "CLASIFICACION_TICKET",
            ticket.Code,
            oldState,
            new { dto.ItAreaId, dto.CategoryId, dto.SubcategoryId, dto.ItServiceId, dto.PriorityId });
    }

    public async Task ChangePriorityAsync(ApplicationUser admin, int ticketId, ChangePriorityRequestDto dto)
    {
        var ticket = await _db.Tickets.Include(t => t.SlaTracking).FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var oldPriorityId = ticket.PriorityId;
        var newPolicy = await _db.SlaPolicies.FirstAsync(p => p.PriorityId == dto.PriorityId);
        var now = DateTimeOffset.UtcNow;

        ticket.PriorityId = dto.PriorityId;
        ticket.UpdatedAt = now;

        if (ticket.SlaTracking != null)
        {
            ticket.SlaTracking.SlaPolicyId = newPolicy.Id;
            ticket.SlaTracking.PriorityId = dto.PriorityId;
            ticket.SlaTracking.FirstResponseTargetMinutes = newPolicy.FirstResponseTargetMinutes;
            ticket.SlaTracking.ResolutionTargetMinutes = newPolicy.ResolutionTargetMinutes;
            ticket.SlaTracking.FirstResponseDueAt = ticket.SlaTracking.StartedAt.AddMinutes(newPolicy.FirstResponseTargetMinutes);
            ticket.SlaTracking.ResolutionDueAt = ticket.SlaTracking.StartedAt.AddMinutes(newPolicy.ResolutionTargetMinutes);
            ticket.SlaTracking.UpdatedAt = now;
        }

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticket.Id,
            ChangedBy = admin.Id,
            FromStatusId = ticket.StatusId,
            ToStatusId = ticket.StatusId,
            FromPriorityId = oldPriorityId,
            ToPriorityId = dto.PriorityId,
            Remarks = $"Prioridad actualizada por Justino. Motivo: {dto.Reason}",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            "CAMBIO_PRIORIDAD",
            ticket.Code,
            new { PriorityId = oldPriorityId },
            new { PriorityId = dto.PriorityId, dto.Reason });
    }

    public async Task AssignJpAsync(ApplicationUser admin, int ticketId, AssignJpRequestDto dto)
    {
        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var assignedStatus = await _db.TicketStatuses.FirstAsync(s => s.Code == TicketStateMachine.StatusAsignado);
        var isReassign = ticket.AssignedJpId.HasValue && ticket.AssignedJpId != dto.JpUserId;
        var previousJpId = ticket.AssignedJpId;
        var now = DateTimeOffset.UtcNow;

        var activeAssignments = await _db.TicketAssignments
            .Where(a => a.TicketId == ticketId && a.IsCurrent)
            .ToListAsync();

        foreach (var prev in activeAssignments)
        {
            prev.IsCurrent = false;
            prev.AssignmentStatus = "REASIGNADA";
            prev.UpdatedAt = now;
        }

        _db.TicketAssignments.Add(new TicketAssignment
        {
            TicketId = ticketId,
            JpUserId = dto.JpUserId,
            AssignedBy = admin.Id,
            TaskInstructions = dto.TaskInstructions.Trim(),
            AssignmentStatus = "ASIGNADA",
            IsCurrent = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        var oldStatusId = ticket.StatusId;
        ticket.AssignedJpId = dto.JpUserId;
        ticket.StatusId = assignedStatus.Id;
        ticket.FirstResponseAt ??= now;
        ticket.UpdatedAt = now;

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticketId,
            ChangedBy = admin.Id,
            FromStatusId = oldStatusId,
            ToStatusId = assignedStatus.Id,
            ToPriorityId = ticket.PriorityId,
            Remarks = isReassign
                ? $"Reasignado a JP por Justino. Motivo: {dto.ReassignmentReason}"
                : $"Asignado a Jefe de Prácticas. Instrucciones: {dto.TaskInstructions}",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        _db.Notifications.Add(new Notification
        {
            UserId = dto.JpUserId,
            TicketId = ticketId,
            EventType = "ASIGNACION_JP",
            Title = $"Nueva tarea asignada: {ticket.Code}",
            Message = $"Justino le asignó la solicitud {ticket.Code}: {dto.TaskInstructions}",
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            isReassign ? "REASIGNACION_JP" : "ASIGNACION_JP",
            ticket.Code,
            new { AssignedJpId = previousJpId },
            new { AssignedJpId = dto.JpUserId, dto.TaskInstructions });
    }

    public async Task RegisterProgressAsync(ApplicationUser actor, string actorRole, int ticketId, RegisterProgressRequestDto dto)
    {
        var ticket = await _db.Tickets.Include(t => t.Status).FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        if (string.Equals(actorRole, SecurityConstants.RoleJefePracticas, StringComparison.OrdinalIgnoreCase))
        {
            if (ticket.AssignedJpId != actor.Id)
            {
                throw new UnauthorizedAccessException("Solo puede registrar avances en solicitudes que Justino le haya asignado.");
            }
            if (!await _permissions.HasPermissionAsync(actor.Id, actorRole, SecurityConstants.PermJpRegisterProgress))
            {
                throw new UnauthorizedAccessException("No tiene habilitado el permiso para registrar avances.");
            }
        }

        var now = DateTimeOffset.UtcNow;
        _db.TicketComments.Add(new TicketComment
        {
            TicketId = ticketId,
            UserId = actor.Id,
            EntryType = dto.EntryType,
            Content = dto.Content.Trim(),
            IsVisibleToRequester = dto.IsVisibleToRequester,
            CreatedAt = now
        });

        if (ticket.Status?.Code == TicketStateMachine.StatusAsignado)
        {
            var inProgress = await _db.TicketStatuses.FirstAsync(s => s.Code == TicketStateMachine.StatusEnAtencion);
            ticket.StatusId = inProgress.Id;
        }
        ticket.UpdatedAt = now;

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            actor.Id,
            actor.FullName,
            actorRole,
            "REGISTRO_AVANCE",
            ticket.Code,
            null,
            new { dto.EntryType, dto.Content });
    }

    public async Task CompleteJpTaskAsync(ApplicationUser jpUser, int ticketId, CompleteJpTaskRequestDto dto)
    {
        var ticket = await _db.Tickets.Include(t => t.Status).FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var hasFinishPerm = await _permissions.HasPermissionAsync(jpUser.Id, SecurityConstants.RoleJefePracticas, SecurityConstants.PermJpFinishTask);
        var validation = TicketStateMachine.ValidateTransition(
            ticket.Status?.Code ?? TicketStateMachine.StatusAsignado,
            TicketStateMachine.StatusTrabajoJpTerminado,
            SecurityConstants.RoleJefePracticas,
            jpUser.Id,
            ticket,
            hasFinishPerm);

        if (!validation.IsAllowed)
        {
            throw new UnauthorizedAccessException(validation.Reason);
        }

        var jpDoneStatus = await _db.TicketStatuses.FirstAsync(s => s.Code == TicketStateMachine.StatusTrabajoJpTerminado);
        var currentAssignment = await _db.TicketAssignments.FirstOrDefaultAsync(a => a.TicketId == ticketId && a.IsCurrent);
        var now = DateTimeOffset.UtcNow;

        if (currentAssignment != null)
        {
            currentAssignment.AssignmentStatus = "FINALIZADA_POR_JP";
            currentAssignment.JpCompletionSummary = dto.CompletionSummary.Trim();
            currentAssignment.JpCompletedAt = now;
            currentAssignment.UpdatedAt = now;
        }

        var oldStatusId = ticket.StatusId;
        ticket.StatusId = jpDoneStatus.Id;
        ticket.UpdatedAt = now;

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticketId,
            ChangedBy = jpUser.Id,
            FromStatusId = oldStatusId,
            ToStatusId = jpDoneStatus.Id,
            ToPriorityId = ticket.PriorityId,
            Remarks = $"Trabajo del JP terminado y enviado a revisión de Justino: {dto.CompletionSummary}",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            jpUser.Id,
            jpUser.FullName,
            SecurityConstants.RoleJefePracticas,
            "TAREA_JP_FINALIZADA",
            ticket.Code,
            null,
            new { dto.CompletionSummary });
    }

    public async Task VerifyJpTaskAsync(ApplicationUser admin, int ticketId, VerifyJpTaskRequestDto dto)
    {
        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var currentAssignment = await _db.TicketAssignments.FirstOrDefaultAsync(a => a.TicketId == ticketId && a.IsCurrent);
        var now = DateTimeOffset.UtcNow;
        var approved = string.Equals(dto.Decision, "APROBAR", StringComparison.OrdinalIgnoreCase);

        if (currentAssignment != null)
        {
            currentAssignment.AssignmentStatus = approved ? "VERIFICADA_APROBADA" : "DEVUELTA_CON_OBSERVACIONES";
            currentAssignment.AdminVerificationNotes = dto.VerificationNotes.Trim();
            currentAssignment.VerifiedBy = admin.Id;
            currentAssignment.VerifiedAt = now;
            currentAssignment.UpdatedAt = now;
        }

        var targetCode = approved ? TicketStateMachine.StatusEnAtencion : TicketStateMachine.StatusAsignado;
        var targetStatus = await _db.TicketStatuses.FirstAsync(s => s.Code == targetCode);
        ticket.StatusId = targetStatus.Id;
        ticket.UpdatedAt = now;

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            approved ? "VERIFICACION_JP_APROBADA" : "VERIFICACION_JP_OBSERVADA",
            ticket.Code,
            null,
            new { dto.Decision, dto.VerificationNotes });
    }

    public async Task RegisterDiagnosticAsync(ApplicationUser admin, int ticketId, RegisterDiagnosticRequestDto dto)
    {
        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var now = DateTimeOffset.UtcNow;
        _db.TicketDiagnostics.Add(new TicketDiagnostic
        {
            TicketId = ticketId,
            RegisteredBy = admin.Id,
            RootCause = dto.RootCause.Trim(),
            TechnicalFindings = dto.TechnicalFindings.Trim(),
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            "REGISTRO_DIAGNOSTICO",
            ticket.Code,
            null,
            new { dto.RootCause });
    }

    public async Task RegisterSolutionAndResolveAsync(ApplicationUser admin, int ticketId, RegisterSolutionRequestDto dto)
    {
        var ticket = await _db.Tickets.Include(t => t.SlaTracking).FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        var now = DateTimeOffset.UtcNow;
        var targetCode = dto.CloseImmediately ? TicketStateMachine.StatusCerrado : TicketStateMachine.StatusResuelto;
        var targetStatus = await _db.TicketStatuses.FirstAsync(s => s.Code == targetCode);

        var existingSol = await _db.TicketSolutions.FirstOrDefaultAsync(s => s.TicketId == ticketId);
        if (existingSol == null)
        {
            _db.TicketSolutions.Add(new TicketSolution
            {
                TicketId = ticketId,
                RegisteredBy = admin.Id,
                SolutionSummary = dto.SolutionSummary.Trim(),
                SolutionDetails = dto.SolutionDetails.Trim(),
                PreventiveRecommendations = dto.PreventiveRecommendations?.Trim(),
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        else
        {
            existingSol.SolutionSummary = dto.SolutionSummary.Trim();
            existingSol.SolutionDetails = dto.SolutionDetails.Trim();
            existingSol.PreventiveRecommendations = dto.PreventiveRecommendations?.Trim();
            existingSol.UpdatedAt = now;
        }

        var oldStatusId = ticket.StatusId;
        ticket.StatusId = targetStatus.Id;
        ticket.ResolvedAt ??= now;
        if (dto.CloseImmediately)
        {
            ticket.ClosedAt = now;
            ticket.ClosedBy = admin.Id;
        }
        ticket.UpdatedAt = now;

        if (ticket.SlaTracking != null)
        {
            ticket.SlaTracking.ResolvedAt = now;
            ticket.SlaTracking.ResolutionMet = now <= ticket.SlaTracking.ResolutionDueAt;
            ticket.SlaTracking.UpdatedAt = now;
        }

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticketId,
            ChangedBy = admin.Id,
            FromStatusId = oldStatusId,
            ToStatusId = targetStatus.Id,
            ToPriorityId = ticket.PriorityId,
            Remarks = $"Solución definitiva registrada por Justino: {dto.SolutionSummary}",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            dto.CloseImmediately ? "SOLUCION_Y_CIERRE_TICKET" : "REGISTRO_SOLUCION_DEFINITIVA",
            ticket.Code,
            null,
            new { dto.SolutionSummary, Closed = dto.CloseImmediately });
    }

    public async Task CloseTicketDefinitivelyAsync(ApplicationUser admin, int ticketId, CloseTicketRequestDto dto)
    {
        var ticket = await _db.Tickets.Include(t => t.Solution).Include(t => t.SlaTracking).FirstOrDefaultAsync(t => t.Id == ticketId)
            ?? throw new InvalidOperationException("Ticket no encontrado.");

        if (ticket.Solution == null)
        {
            throw new InvalidOperationException("No se puede cerrar definitivamente un ticket sin haber registrado la solución definitiva.");
        }

        var closedStatus = await _db.TicketStatuses.FirstAsync(s => s.Code == TicketStateMachine.StatusCerrado);
        var now = DateTimeOffset.UtcNow;
        var oldStatusId = ticket.StatusId;

        ticket.StatusId = closedStatus.Id;
        ticket.ClosedAt = now;
        ticket.ClosedBy = admin.Id;
        ticket.UpdatedAt = now;

        if (ticket.SlaTracking != null && ticket.SlaTracking.ResolvedAt == null)
        {
            ticket.SlaTracking.ResolvedAt = now;
            ticket.SlaTracking.ResolutionMet = now <= ticket.SlaTracking.ResolutionDueAt;
        }

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticketId,
            ChangedBy = admin.Id,
            FromStatusId = oldStatusId,
            ToStatusId = closedStatus.Id,
            ToPriorityId = ticket.PriorityId,
            Remarks = $"Cierre definitivo ejecutado por Justino: {dto.ClosingRemarks}",
            IsVisibleToRequester = true,
            CreatedAt = now
        });

        _db.Notifications.Add(new Notification
        {
            UserId = ticket.RequesterId,
            TicketId = ticketId,
            EventType = "TICKET_CERRADO",
            Title = $"Solicitud {ticket.Code} cerrada",
            Message = $"Su solicitud {ticket.Code} ha sido resuelta y cerrada definitivamente.",
            CreatedAt = now
        });

        await _db.SaveChangesAsync();

        await _audit.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            "CIERRE_DEFINITIVO_TICKET",
            ticket.Code,
            null,
            new { ClosedAt = now, dto.ClosingRemarks });
    }
}
