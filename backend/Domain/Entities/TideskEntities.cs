using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Identity;

namespace Tidesk.Domain.Entities;

/// <summary>
/// Usuario institucional de TIDESK integrado con ASP.NET Core Identity
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
    public string? DocumentNumber { get; set; }
    public string DepartmentOrFaculty { get; set; } = string.Empty;
    public string? PositionTitle { get; set; }
    public int? CampusId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? EmailVerificationCodeHash { get; set; }
    public DateTimeOffset? EmailVerificationExpiresAt { get; set; }
    public string? PasswordResetCodeHash { get; set; }
    public DateTimeOffset? PasswordResetExpiresAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Campus? Campus { get; set; }
    public ICollection<UserPermission> UserPermissions { get; set; } = new List<UserPermission>();
}

/// <summary>
/// Rol institucional de TIDESK (Únicamente: solicitante, admin_general, jefe_practicas)
/// </summary>
public class ApplicationRole : IdentityRole<Guid>
{
    public string DisplayName { get; set; } = string.Empty;
    public string PanelType { get; set; } = "solicitante";
    public string Description { get; set; } = string.Empty;
}

public class Permission
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Module { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsForbiddenForJp { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class UserPermission
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public int PermissionId { get; set; }
    public bool IsGranted { get; set; } = true;
    public Guid? GrantedBy { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser? User { get; set; }
    public Permission? Permission { get; set; }
}

public class Campus
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class ItArea
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Category
{
    public int Id { get; set; }
    public int ItAreaId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ItArea? ItArea { get; set; }
}

public class Subcategory
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Category? Category { get; set; }
}

public class ItService
{
    public int Id { get; set; }
    public int ItAreaId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ItArea? ItArea { get; set; }
}

public class LocationType
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}

public class Location
{
    public int Id { get; set; }
    public int CampusId { get; set; }
    public int LocationTypeId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? BuildingOrFloor { get; set; }
    public string? Reference { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Campus? Campus { get; set; }
    public LocationType? LocationType { get; set; }
}

public class Priority
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Level { get; set; }
    public string ColorHex { get; set; } = "#1769E0";
    public bool IsActive { get; set; } = true;
}

public class TicketStatus
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string PublicLabel { get; set; } = string.Empty;
    public bool IsTerminal { get; set; }
    public bool PausesSla { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SlaPolicy
{
    public int Id { get; set; }
    public int PriorityId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int FirstResponseTargetMinutes { get; set; }
    public int ResolutionTargetMinutes { get; set; }
    public int WarningThresholdPercent { get; set; } = 80;
    public bool IsProvisionalConfigurable { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Priority? Priority { get; set; }
}

public class TicketSequence
{
    public int Year { get; set; }
    public int LastNumber { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Ticket
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public Guid RequesterId { get; set; }
    public string RequesterEmail { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string RequestType { get; set; } = "POR_DEFINIR";
    public int InitialPriorityId { get; set; }
    public int PriorityId { get; set; }
    public int StatusId { get; set; }
    public int? CampusId { get; set; }
    public int? LocationId { get; set; }
    public string? CustomLocation { get; set; }
    public int? ItAreaId { get; set; }
    public int? CategoryId { get; set; }
    public int? SubcategoryId { get; set; }
    public int? ItServiceId { get; set; }
    public Guid? AssignedJpId { get; set; }
    public bool HandledDirectlyByAdmin { get; set; }
    public Guid? ClassifiedBy { get; set; }
    public DateTimeOffset? ClassifiedAt { get; set; }
    public DateTimeOffset? FirstResponseAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser? Requester { get; set; }
    public Priority? Priority { get; set; }
    public Priority? InitialPriority { get; set; }
    public TicketStatus? Status { get; set; }
    public Campus? Campus { get; set; }
    public Location? Location { get; set; }
    public ItArea? ItArea { get; set; }
    public Category? Category { get; set; }
    public Subcategory? Subcategory { get; set; }
    public ItService? ItService { get; set; }
    public ApplicationUser? AssignedJp { get; set; }
    public SlaTracking? SlaTracking { get; set; }
    public TicketSolution? Solution { get; set; }

    public ICollection<TicketAssignment> Assignments { get; set; } = new List<TicketAssignment>();
    public ICollection<TicketComment> Comments { get; set; } = new List<TicketComment>();
    public ICollection<TicketDiagnostic> Diagnostics { get; set; } = new List<TicketDiagnostic>();
    public ICollection<TicketEvidence> Evidences { get; set; } = new List<TicketEvidence>();
    public ICollection<TicketStatusHistory> StatusHistory { get; set; } = new List<TicketStatusHistory>();
}

public class TicketAssignment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Guid JpUserId { get; set; }
    public Guid AssignedBy { get; set; }
    public string TaskInstructions { get; set; } = string.Empty;
    public string AssignmentStatus { get; set; } = "ASIGNADA";
    public string? JpCompletionSummary { get; set; }
    public DateTimeOffset? JpCompletedAt { get; set; }
    public string? AdminVerificationNotes { get; set; }
    public Guid? VerifiedBy { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public bool IsCurrent { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Ticket? Ticket { get; set; }
    public ApplicationUser? JpUser { get; set; }
}

public class TicketComment
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Guid UserId { get; set; }
    public string EntryType { get; set; } = "AVANCE_SOPORTE";
    public string Content { get; set; } = string.Empty;
    public bool IsVisibleToRequester { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser? User { get; set; }
}

public class TicketDiagnostic
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Guid RegisteredBy { get; set; }
    public string RootCause { get; set; } = string.Empty;
    public string TechnicalFindings { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class TicketSolution
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Guid RegisteredBy { get; set; }
    public string SolutionSummary { get; set; } = string.Empty;
    public string SolutionDetails { get; set; } = string.Empty;
    public string? PreventiveRecommendations { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class TicketEvidence
{
    public int Id { get; set; }
    public Guid Uuid { get; set; } = Guid.NewGuid();
    public int TicketId { get; set; }
    public Guid UploadedBy { get; set; }
    public string Stage { get; set; } = "REGISTRO_SOLICITUD";
    public string OriginalFilename { get; set; } = string.Empty;
    public string StoredFilename { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public string FileExtension { get; set; } = string.Empty;
    public int FileSizeBytes { get; set; }
    public string Sha256Checksum { get; set; } = string.Empty;
    public bool IsVisibleToRequester { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class TicketStatusHistory
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public Guid ChangedBy { get; set; }
    public int? FromStatusId { get; set; }
    public int ToStatusId { get; set; }
    public int? FromPriorityId { get; set; }
    public int? ToPriorityId { get; set; }
    public string? Remarks { get; set; }
    public bool IsVisibleToRequester { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ApplicationUser? Actor { get; set; }
}

public class SlaTracking
{
    public int Id { get; set; }
    public int TicketId { get; set; }
    public int SlaPolicyId { get; set; }
    public int PriorityId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public int FirstResponseTargetMinutes { get; set; }
    public int ResolutionTargetMinutes { get; set; }
    public DateTimeOffset FirstResponseDueAt { get; set; }
    public DateTimeOffset ResolutionDueAt { get; set; }
    public DateTimeOffset? FirstResponseAt { get; set; }
    public bool? FirstResponseMet { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public bool? ResolutionMet { get; set; }
    public bool IsPaused { get; set; }
    public DateTimeOffset? PausedAt { get; set; }
    public int TotalPausedSeconds { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Notification
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public int? TicketId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class SystemSetting
{
    public int Id { get; set; }
    public string SettingKey { get; set; } = string.Empty;
    public string SettingValue { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool IsPendingDecision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Registro de Auditoría Interna Append-Only (Sección 9)
/// </summary>
public class AuditLog
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string AffectedRecord { get; set; } = string.Empty;
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? IpAddress { get; set; }
    public string EntryHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
