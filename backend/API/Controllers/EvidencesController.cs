using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tidesk.Application.Interfaces;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Infrastructure.Persistence;

namespace Tidesk.Api.Controllers;

[ApiController]
[Route("api/evidences")]
[Authorize]
public class EvidencesController : ControllerBase
{
    private readonly TideskDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IEvidenceService _evidenceService;
    private readonly IPermissionService _permissionService;
    private readonly IAuditService _auditService;

    public EvidencesController(
        TideskDbContext db,
        UserManager<ApplicationUser> userManager,
        IEvidenceService evidenceService,
        IPermissionService permissionService,
        IAuditService auditService)
    {
        _db = db;
        _userManager = userManager;
        _evidenceService = evidenceService;
        _permissionService = permissionService;
        _auditService = auditService;
    }

    [HttpPost("ticket/{ticketId:int}")]
    public async Task<IActionResult> UploadEvidence(
        int ticketId,
        IFormFile file,
        [FromForm] string stage = "AVANCE_JP",
        [FromForm] bool isVisibleToRequester = true)
    {
        if (file == null || file.Length == 0)
        {
            return BadRequest(new { message = "Debe seleccionar una fotografía válida." });
        }

        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        var ticket = await _db.Tickets.FirstOrDefaultAsync(t => t.Id == ticketId);
        if (ticket == null) return NotFound();

        if (!await _permissionService.CanAccessTicketAsync(user.Id, role, ticket))
        {
            return StatusCode(403, new { message = "No tiene autorización para adjuntar fotografías en este ticket." });
        }

        if (role == SecurityConstants.RoleJefePracticas &&
            !await _permissionService.HasPermissionAsync(user.Id, role, SecurityConstants.PermJpUploadEvidence))
        {
            return StatusCode(403, new { message = "No tiene habilitado el permiso para adjuntar evidencias." });
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var stored = await _evidenceService.StoreVerifiedEvidenceAsync(
                ticketId,
                user.Id,
                stage,
                file.FileName,
                file.ContentType,
                stream,
                isVisibleToRequester);

            await _auditService.LogEventAsync(
                user.Id,
                user.FullName,
                role,
                "ADJUNTO_FOTOGRAFIA",
                ticket.Code,
                null,
                new { stored.Uuid, stored.MimeType, stored.FileSizeBytes, stored.Sha256Checksum });

            return Ok(stored);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("{uuid:guid}/download")]
    public async Task<IActionResult> DownloadPrivateEvidence(Guid uuid)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        var evidence = await _db.TicketEvidences.AsNoTracking().FirstOrDefaultAsync(e => e.Uuid == uuid);
        if (evidence == null) return NotFound();

        var ticket = await _db.Tickets.AsNoTracking().FirstOrDefaultAsync(t => t.Id == evidence.TicketId);
        if (ticket == null) return NotFound();

        // Verificación de autorización en servidor antes de entregar archivo privado (Sección 11)
        if (!await _permissionService.CanAccessTicketAsync(user.Id, role, ticket))
        {
            await _auditService.LogEventAsync(
                user.Id,
                user.FullName,
                role,
                "ACCESO_DENEGADO_ARCHIVO_IDOR",
                ticket.Code,
                null,
                new { EvidenceUuid = uuid });

            return StatusCode(403, new { message = "Acceso denegado a archivo privado de otro ticket." });
        }

        if (role == SecurityConstants.RoleSolicitante && !evidence.IsVisibleToRequester && evidence.UploadedBy != user.Id)
        {
            return StatusCode(403, new { message = "Evidencia interna de soporte." });
        }

        var fullPath = Path.Combine(AppContext.BaseDirectory, "PrivateStorage", "Evidences", evidence.StoredFilename);
        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound();
        }

        var bytes = await System.IO.File.ReadAllBytesAsync(fullPath);
        return File(bytes, evidence.MimeType, evidence.OriginalFilename);
    }
}
