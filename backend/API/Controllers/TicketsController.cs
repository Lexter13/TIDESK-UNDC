using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tidesk.Application.DTOs;
using Tidesk.Application.Interfaces;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Infrastructure.Persistence;

namespace Tidesk.Api.Controllers;

[ApiController]
[Route("api/tickets")]
[Authorize]
public class TicketsController : ControllerBase
{
    private readonly TideskDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ITicketService _ticketService;
    private readonly IPermissionService _permissionService;
    private readonly IAuditService _auditService;

    public TicketsController(
        TideskDbContext db,
        UserManager<ApplicationUser> userManager,
        ITicketService ticketService,
        IPermissionService permissionService,
        IAuditService auditService)
    {
        _db = db;
        _userManager = userManager;
        _ticketService = ticketService;
        _permissionService = permissionService;
        _auditService = auditService;
    }

    [HttpGet]
    public async Task<IActionResult> GetTickets(
        [FromQuery] string? q = null,
        [FromQuery] string? status = null,
        [FromQuery] string? priority = null,
        [FromQuery] int? categoryId = null)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        var query = _db.Tickets
            .AsNoTracking()
            .Include(t => t.Requester)
            .Include(t => t.Priority)
            .Include(t => t.Status)
            .Include(t => t.Category)
            .Include(t => t.Campus)
            .Include(t => t.Location)
            .Include(t => t.AssignedJp)
            .Include(t => t.SlaTracking)
            .AsQueryable();

        // Aplicación obligatoria de ámbito por rol en el servidor (Protección Anti-IDOR)
        if (role == SecurityConstants.RoleSolicitante)
        {
            query = query.Where(t => t.RequesterId == user.Id);
        }
        else if (role == SecurityConstants.RoleJefePracticas)
        {
            query = query.Where(t => t.AssignedJpId == user.Id);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            query = query.Where(t => t.Code.ToLower().Contains(term) || t.Title.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(t => t.Status != null && t.Status.Code == status);
        }

        if (!string.IsNullOrWhiteSpace(priority))
        {
            query = query.Where(t => t.Priority != null && t.Priority.Code == priority);
        }

        if (categoryId.HasValue)
        {
            query = query.Where(t => t.CategoryId == categoryId.Value);
        }

        var items = await query.OrderByDescending(t => t.Id).Take(100).ToListAsync();
        return Ok(items);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetTicketDetail(int id)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        var ticket = await _db.Tickets
            .AsNoTracking()
            .Include(t => t.Requester)
            .Include(t => t.Priority)
            .Include(t => t.Status)
            .Include(t => t.ItArea)
            .Include(t => t.Category)
            .Include(t => t.Subcategory)
            .Include(t => t.ItService)
            .Include(t => t.Campus)
            .Include(t => t.Location)
            .Include(t => t.AssignedJp)
            .Include(t => t.SlaTracking)
            .Include(t => t.Solution)
            .Include(t => t.Assignments).ThenInclude(a => a.JpUser)
            .Include(t => t.Comments).ThenInclude(c => c.User)
            .Include(t => t.Diagnostics)
            .Include(t => t.Evidences)
            .Include(t => t.StatusHistory).ThenInclude(h => h.Actor)
            .FirstOrDefaultAsync(t => t.Id == id);

        if (ticket == null)
        {
            return NotFound(new { message = "La solicitud buscada no existe." });
        }

        var canAccess = await _permissionService.CanAccessTicketAsync(user.Id, role, ticket);
        if (!canAccess)
        {
            await _auditService.LogEventAsync(
                user.Id,
                user.FullName,
                role,
                "ACCESO_DENEGADO_IDOR",
                ticket.Code,
                null,
                new { AttemptedTicketId = id });

            return StatusCode(403, new { message = "No tiene autorización para consultar esta solicitud." });
        }

        return Ok(ticket);
    }

    [HttpPost]
    public async Task<IActionResult> CreateTicket([FromBody] CreateTicketRequestDto dto)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        try
        {
            var created = await _ticketService.CreateTicketAsync(user, dto);
            return CreatedAtAction(nameof(GetTicketDetail), new { id = created.Id }, created);
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/classify")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> ClassifyTicket(int id, [FromBody] ClassifyTicketRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        await _ticketService.ClassifyTicketAsync(admin, id, dto);
        return Ok(new { message = "Solicitud clasificada correctamente por Justino." });
    }

    [HttpPost("{id:int}/priority")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> ChangePriority(int id, [FromBody] ChangePriorityRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        await _ticketService.ChangePriorityAsync(admin, id, dto);
        return Ok(new { message = "Prioridad actualizada y SLA recalculado." });
    }

    [HttpPost("{id:int}/assign-jp")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> AssignJp(int id, [FromBody] AssignJpRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        await _ticketService.AssignJpAsync(admin, id, dto);
        return Ok(new { message = "Jefe de Prácticas asignado exitosamente." });
    }

    [HttpPost("{id:int}/progress")]
    public async Task<IActionResult> RegisterProgress(int id, [FromBody] RegisterProgressRequestDto dto)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        try
        {
            await _ticketService.RegisterProgressAsync(user, role, id, dto);
            return Ok(new { message = "Avance u observación registrado." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/complete-jp")]
    [Authorize(Policy = "SupportPanel")]
    public async Task<IActionResult> CompleteJpTask(int id, [FromBody] CompleteJpTaskRequestDto dto)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        try
        {
            await _ticketService.CompleteJpTaskAsync(user, id, dto);
            return Ok(new { message = "Trabajo terminado y enviado a revisión de Justino." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/verify-jp")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> VerifyJpTask(int id, [FromBody] VerifyJpTaskRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        await _ticketService.VerifyJpTaskAsync(admin, id, dto);
        return Ok(new { message = "Verificación de tarea registrada." });
    }

    [HttpPost("{id:int}/diagnostic")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> RegisterDiagnostic(int id, [FromBody] RegisterDiagnosticRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        await _ticketService.RegisterDiagnosticAsync(admin, id, dto);
        return Ok(new { message = "Diagnóstico registrado." });
    }

    [HttpPost("{id:int}/solution")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> RegisterSolution(int id, [FromBody] RegisterSolutionRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        await _ticketService.RegisterSolutionAndResolveAsync(admin, id, dto);
        return Ok(new { message = "Solución definitiva registrada por Justino." });
    }

    [HttpPost("{id:int}/close")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> CloseTicket(int id, [FromBody] CloseTicketRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        try
        {
            await _ticketService.CloseTicketDefinitivelyAsync(admin, id, dto);
            return Ok(new { message = "Ticket cerrado definitivamente por Justino." });
        }
        catch (Exception ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
