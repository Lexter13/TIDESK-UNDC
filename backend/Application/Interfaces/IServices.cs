using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Tidesk.Application.DTOs;
using Tidesk.Domain.Entities;

namespace Tidesk.Application.Interfaces;

public interface IAuditService
{
    Task LogEventAsync(
        Guid? userId,
        string userName,
        string userRole,
        string action,
        string affectedRecord,
        object? oldValues = null,
        object? newValues = null,
        string? ipAddress = null);

    Task<IReadOnlyList<AuditLog>> GetRecentLogsAsync(int limit = 100, string? filterRecord = null);
}

public interface IPermissionService
{
    Task<bool> HasPermissionAsync(Guid userId, string roleName, string permissionCode);
    Task<bool> CanAccessTicketAsync(Guid userId, string roleName, Ticket ticket);
    Task UpdateJpPermissionsAsync(Guid jpUserId, IReadOnlyList<string> permissionCodes, Guid adminUserId, string reason);
}

public interface ITicketService
{
    Task<Ticket> CreateTicketAsync(ApplicationUser requester, CreateTicketRequestDto dto);
    Task ClassifyTicketAsync(ApplicationUser admin, int ticketId, ClassifyTicketRequestDto dto);
    Task ChangePriorityAsync(ApplicationUser admin, int ticketId, ChangePriorityRequestDto dto);
    Task AssignJpAsync(ApplicationUser admin, int ticketId, AssignJpRequestDto dto);
    Task RegisterProgressAsync(ApplicationUser actor, string actorRole, int ticketId, RegisterProgressRequestDto dto);
    Task CompleteJpTaskAsync(ApplicationUser jpUser, int ticketId, CompleteJpTaskRequestDto dto);
    Task VerifyJpTaskAsync(ApplicationUser admin, int ticketId, VerifyJpTaskRequestDto dto);
    Task RegisterDiagnosticAsync(ApplicationUser admin, int ticketId, RegisterDiagnosticRequestDto dto);
    Task RegisterSolutionAndResolveAsync(ApplicationUser admin, int ticketId, RegisterSolutionRequestDto dto);
    Task CloseTicketDefinitivelyAsync(ApplicationUser admin, int ticketId, CloseTicketRequestDto dto);
}

public interface IEvidenceService
{
    Task<TicketEvidence> StoreVerifiedEvidenceAsync(
        int ticketId,
        Guid uploadedBy,
        string stage,
        string originalFileName,
        string contentType,
        Stream fileStream,
        bool isVisibleToRequester);
}
