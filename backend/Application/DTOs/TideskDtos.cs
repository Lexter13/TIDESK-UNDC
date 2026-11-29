using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Tidesk.Application.DTOs;

public record LoginRequestDto(
    [Required, EmailAddress] string Email,
    [Required] string Password
);

public record RegisterSolicitanteRequestDto(
    [Required, MinLength(5), MaxLength(160)] string FullName,
    [Required, EmailAddress] string Email,
    string? DocumentNumber,
    string? PhoneNumber,
    [Required, MaxLength(160)] string DepartmentOrFaculty,
    int? CampusId,
    [Required, MinLength(10)] string Password
);

public record VerifyEmailRequestDto(
    [Required, EmailAddress] string Email,
    [Required] string VerificationCode
);

public record ForgotPasswordRequestDto(
    [Required, EmailAddress] string Email
);

public record ResetPasswordRequestDto(
    [Required, EmailAddress] string Email,
    [Required] string ResetCode,
    [Required, MinLength(10)] string NewPassword
);

public record CreateTicketRequestDto(
    [Required, MinLength(6), MaxLength(220)] string Title,
    [Required, MinLength(10)] string Description,
    [Required] int PriorityId,
    int? LocationId,
    int? CampusId,
    [MaxLength(255)] string? CustomLocation
);

public record ClassifyTicketRequestDto(
    [Required] int ItAreaId,
    [Required] int CategoryId,
    int? SubcategoryId,
    int? ItServiceId,
    [Required] int PriorityId,
    string? Notes
);

public record ChangePriorityRequestDto(
    [Required] int PriorityId,
    [Required, MinLength(5)] string Reason
);

public record AssignJpRequestDto(
    [Required] Guid JpUserId,
    [Required, MinLength(8)] string TaskInstructions,
    string? ReassignmentReason
);

public record RegisterProgressRequestDto(
    [Required] string EntryType,
    [Required, MinLength(4)] string Content,
    bool IsVisibleToRequester = true
);

public record CompleteJpTaskRequestDto(
    [Required, MinLength(10)] string CompletionSummary
);

public record VerifyJpTaskRequestDto(
    [Required] string Decision,
    [Required, MinLength(5)] string VerificationNotes
);

public record RegisterDiagnosticRequestDto(
    [Required, MinLength(5)] string RootCause,
    [Required, MinLength(5)] string TechnicalFindings
);

public record RegisterSolutionRequestDto(
    [Required, MinLength(5), MaxLength(255)] string SolutionSummary,
    [Required, MinLength(10)] string SolutionDetails,
    string? PreventiveRecommendations,
    bool CloseImmediately = false
);

public record CloseTicketRequestDto(
    [Required, MinLength(5)] string ClosingRemarks
);

public record CreateJpUserRequestDto(
    [Required, MinLength(5)] string FullName,
    [Required, EmailAddress] string Email,
    string? DocumentNumber,
    string? PhoneNumber,
    int? CampusId,
    [Required, MinLength(10)] string InitialPassword,
    List<string>? GrantedPermissions
);

public record UpdateJpPermissionsRequestDto(
    [Required] List<string> GrantedPermissionCodes,
    [Required, MinLength(5)] string Reason
);

public record UpdateSlaPolicyRequestDto(
    [Required, Range(5, 43200)] int FirstResponseTargetMinutes,
    [Required, Range(15, 129600)] int ResolutionTargetMinutes,
    [Required, Range(10, 99)] int WarningThresholdPercent
);

public record SaveCatalogItemRequestDto(
    [Required] string CatalogType,
    [Required, MaxLength(50)] string Code,
    [Required, MaxLength(160)] string Name,
    string? Description,
    int? ParentId,
    int? SecondaryId,
    string? BuildingOrFloor
);

public record DeleteCatalogItemRequestDto(
    [Required] string CatalogType,
    [Required] int ItemId,
    [Required] string AdminPassword,
    [Required, MinLength(5)] string Reason
);

public record UpdateProfileRequestDto(
    string? PhoneNumber,
    string? DepartmentOrFaculty,
    string? CurrentPassword,
    string? NewPassword
);
