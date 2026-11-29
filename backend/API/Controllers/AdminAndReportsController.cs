using System;
using System.Collections.Generic;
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
using Tidesk.Domain.StateMachine;
using Tidesk.Infrastructure.Persistence;

namespace Tidesk.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public class AdminAndReportsController : ControllerBase
{
    private readonly TideskDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IPermissionService _permissionService;
    private readonly IAuditService _auditService;

    public AdminAndReportsController(
        TideskDbContext db,
        UserManager<ApplicationUser> userManager,
        IPermissionService permissionService,
        IAuditService auditService)
    {
        _db = db;
        _userManager = userManager;
        _permissionService = permissionService;
        _auditService = auditService;
    }

    [HttpGet("dashboard/stats")]
    [Authorize(Policy = "SupportPanel")]
    public async Task<IActionResult> GetDashboardStats()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleJefePracticas;
        var now = DateTimeOffset.UtcNow;

        // El dashboard de los JP debe mostrar solamente sus tareas asignadas (Sección 8.1)
        if (role == SecurityConstants.RoleJefePracticas)
        {
            var myTasks = await _db.Tickets
                .AsNoTracking()
                .Include(t => t.Priority)
                .Include(t => t.Status)
                .Include(t => t.Location)
                .Where(t => t.AssignedJpId == user.Id)
                .OrderByDescending(t => t.Id)
                .ToListAsync();

            return Ok(new
            {
                role = SecurityConstants.RoleJefePracticas,
                totalAssigned = myTasks.Count,
                inAttention = myTasks.Count(t => t.Status != null && t.Status.Code == TicketStateMachine.StatusEnAtencion),
                pendingVerification = myTasks.Count(t => t.Status != null && t.Status.Code == TicketStateMachine.StatusTrabajoJpTerminado),
                assignedTasks = myTasks
            });
        }

        // Dashboard de Justino (Sección 8.1)
        var allTickets = await _db.Tickets
            .AsNoTracking()
            .Include(t => t.Priority)
            .Include(t => t.Status)
            .Include(t => t.Category)
            .Include(t => t.SlaTracking)
            .ToListAsync();

        var kpis = new
        {
            totalTickets = allTickets.Count,
            pendingTickets = allTickets.Count(t => t.Status?.Code == TicketStateMachine.StatusPendiente),
            inAttentionTickets = allTickets.Count(t => t.Status?.Code == TicketStateMachine.StatusEnAtencion || t.Status?.Code == TicketStateMachine.StatusTrabajoJpTerminado),
            assignedTickets = allTickets.Count(t => t.AssignedJpId != null && t.Status?.Code != TicketStateMachine.StatusCerrado),
            closedTickets = allTickets.Count(t => t.Status?.Code == TicketStateMachine.StatusCerrado || t.Status?.Code == TicketStateMachine.StatusResuelto),
            criticalTickets = allTickets.Count(t => t.Priority?.Code == "CRITICA"),
            dueSoonTickets = allTickets.Count(t =>
                t.SlaTracking != null &&
                t.SlaTracking.ResolvedAt == null &&
                t.SlaTracking.ResolutionDueAt > now &&
                (t.SlaTracking.ResolutionDueAt - now).TotalMinutes <= 60),
            expiredSlaTickets = allTickets.Count(t =>
                t.SlaTracking != null &&
                ((t.SlaTracking.ResolvedAt == null && t.SlaTracking.ResolutionDueAt < now) ||
                 t.SlaTracking.ResolutionMet == false))
        };

        var byPriority = allTickets
            .GroupBy(t => t.Priority?.Name ?? "Sin prioridad")
            .Select(g => new { label = g.Key, count = g.Count() })
            .ToList();

        var byStatus = allTickets
            .GroupBy(t => t.Status?.Name ?? "Sin estado")
            .Select(g => new { label = g.Key, count = g.Count() })
            .ToList();

        var byCategory = allTickets
            .GroupBy(t => t.Category?.Name ?? "Sin clasificar")
            .Select(g => new { label = g.Key, count = g.Count() })
            .ToList();

        return Ok(new
        {
            role = SecurityConstants.RoleAdminGeneral,
            kpis,
            byPriority,
            byStatus,
            byCategory
        });
    }

    [HttpGet("users")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> GetUsers([FromQuery] string? q = null)
    {
        var query = _db.Users
            .AsNoTracking()
            .Include(u => u.Campus)
            .Include(u => u.UserPermissions).ThenInclude(up => up.Permission)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            query = query.Where(u => u.FullName.ToLower().Contains(term) || (u.Email != null && u.Email.ToLower().Contains(term)));
        }

        var users = await query.OrderBy(u => u.FullName).ToListAsync();
        return Ok(users);
    }

    [HttpPost("users/jp")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> CreateJp([FromBody] CreateJpUserRequestDto dto)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        var email = dto.Email.Trim().ToLowerInvariant();
        if (await _userManager.FindByEmailAsync(email) != null)
        {
            return Conflict(new { message = "Ya existe un usuario con ese correo institucional." });
        }

        var jp = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FullName = dto.FullName.Trim(),
            DocumentNumber = dto.DocumentNumber?.Trim(),
            PhoneNumber = dto.PhoneNumber?.Trim(),
            DepartmentOrFaculty = "Soporte Técnico — Jefe de Prácticas",
            PositionTitle = "Jefe de Prácticas (JP)",
            CampusId = dto.CampusId,
            EmailConfirmed = true,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var result = await _userManager.CreateAsync(jp, dto.InitialPassword);
        if (!result.Succeeded)
        {
            return BadRequest(new { message = string.Join(" ", result.Errors.Select(e => e.Description)) });
        }

        await _userManager.AddToRoleAsync(jp, SecurityConstants.RoleJefePracticas);

        var permsToGrant = dto.GrantedPermissions ?? SecurityConstants.DefaultJpPermissions.ToList();
        await _permissionService.UpdateJpPermissionsAsync(jp.Id, permsToGrant, admin.Id, "Registro inicial de Jefe de Prácticas por Justino");

        await _auditService.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            "REGISTRO_NUEVO_JP",
            email,
            null,
            new { jp.FullName, jp.Email, Permissions = permsToGrant });

        return Ok(new { message = "Jefe de Prácticas registrado y habilitado.", id = jp.Id });
    }

    [HttpPut("users/{id:guid}/toggle-active")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> ToggleUserActive(Guid id)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        var target = await _userManager.FindByIdAsync(id.ToString());
        if (target == null) return NotFound();

        if (target.Id == admin.Id)
        {
            return BadRequest(new { message = "No puede desactivar su propia cuenta de Administrador General." });
        }

        var oldState = target.IsActive;
        target.IsActive = !target.IsActive;
        target.UpdatedAt = DateTimeOffset.UtcNow;
        await _userManager.UpdateAsync(target);

        await _auditService.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            target.IsActive ? "HABILITAR_CUENTA" : "DESHABILITAR_CUENTA",
            target.Email ?? target.Id.ToString(),
            new { IsActive = oldState },
            new { IsActive = target.IsActive });

        return Ok(new { message = target.IsActive ? "Cuenta habilitada." : "Cuenta deshabilitada.", isActive = target.IsActive });
    }

    [HttpPut("users/{id:guid}/jp-permissions")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> UpdateJpPermissions(Guid id, [FromBody] UpdateJpPermissionsRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        try
        {
            await _permissionService.UpdateJpPermissionsAsync(id, dto.GrantedPermissionCodes, admin.Id, dto.Reason);
            await _auditService.LogEventAsync(
                admin.Id,
                admin.FullName,
                SecurityConstants.RoleAdminGeneral,
                "CAMBIO_PERMISOS_JP",
                id.ToString(),
                null,
                new { dto.GrantedPermissionCodes, dto.Reason });

            return Ok(new { message = "Permisos individuales del JP actualizados." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("sla")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> GetSlaPolicies()
    {
        var policies = await _db.SlaPolicies.AsNoTracking().Include(p => p.Priority).OrderBy(p => p.Priority!.Level).ToListAsync();
        return Ok(policies);
    }

    [HttpPut("sla/{id:int}")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> UpdateSlaPolicy(int id, [FromBody] UpdateSlaPolicyRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        var policy = await _db.SlaPolicies.Include(p => p.Priority).FirstOrDefaultAsync(p => p.Id == id);
        if (policy == null) return NotFound();

        var oldVals = new { policy.FirstResponseTargetMinutes, policy.ResolutionTargetMinutes, policy.WarningThresholdPercent };
        policy.FirstResponseTargetMinutes = dto.FirstResponseTargetMinutes;
        policy.ResolutionTargetMinutes = dto.ResolutionTargetMinutes;
        policy.WarningThresholdPercent = dto.WarningThresholdPercent;
        policy.UpdatedBy = admin.Id;
        policy.UpdatedAt = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync();

        await _auditService.LogEventAsync(
            admin.Id,
            admin.FullName,
            SecurityConstants.RoleAdminGeneral,
            "ACTUALIZAR_POLITICA_SLA",
            policy.Priority?.Code ?? id.ToString(),
            oldVals,
            dto);

        return Ok(new { message = "Política SLA actualizada." });
    }

    [HttpGet("catalogs")]
    public async Task<IActionResult> GetCatalogs()
    {
        return Ok(new
        {
            campuses = await _db.Campuses.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
            itAreas = await _db.ItAreas.AsNoTracking().OrderBy(a => a.Id).ToListAsync(),
            categories = await _db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(),
            subcategories = await _db.Subcategories.AsNoTracking().OrderBy(s => s.Name).ToListAsync(),
            itServices = await _db.ItServices.AsNoTracking().OrderBy(s => s.Name).ToListAsync(),
            locationTypes = await _db.LocationTypes.AsNoTracking().OrderBy(lt => lt.Id).ToListAsync(),
            locations = await _db.Locations.AsNoTracking().Include(l => l.Campus).Include(l => l.LocationType).OrderBy(l => l.Name).ToListAsync(),
            priorities = await _db.Priorities.AsNoTracking().OrderBy(p => p.Level).ToListAsync(),
            statuses = await _db.TicketStatuses.AsNoTracking().OrderBy(s => s.DisplayOrder).ToListAsync()
        });
    }

    [HttpPost("catalogs/delete-confirmed")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> DeleteCatalogItemConfirmed([FromBody] DeleteCatalogItemRequestDto dto)
    {
        var admin = await _userManager.GetUserAsync(User);
        if (admin == null) return Unauthorized();

        // Verificación obligatoria en servidor de la contraseña de Justino para eliminaciones sensibles (Sección 8.6)
        var passwordValid = await _userManager.CheckPasswordAsync(admin, dto.AdminPassword);
        if (!passwordValid)
        {
            await _auditService.LogEventAsync(
                admin.Id,
                admin.FullName,
                SecurityConstants.RoleAdminGeneral,
                "REAUTENTICACION_SENSIBLE_FALLIDA",
                $"{dto.CatalogType}:{dto.ItemId}");

            return StatusCode(403, new { message = "Contraseña de confirmación de Justino incorrecta." });
        }

        // Si el registro está vinculado a tickets históricos, aplicar desactivación lógica en vez de destruir datos
        if (dto.CatalogType == "categories")
        {
            var cat = await _db.Categories.FirstOrDefaultAsync(c => c.Id == dto.ItemId);
            if (cat == null) return NotFound();

            var linkedCount = await _db.Tickets.CountAsync(t => t.CategoryId == dto.ItemId);
            if (linkedCount > 0)
            {
                cat.IsActive = false;
                cat.UpdatedAt = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync();

                await _auditService.LogEventAsync(
                    admin.Id,
                    admin.FullName,
                    SecurityConstants.RoleAdminGeneral,
                    "DESACTIVACION_LOGICA_CATALOGO",
                    cat.Code,
                    new { IsActive = true },
                    new { IsActive = false, LinkedTickets = linkedCount, dto.Reason });

                return Ok(new
                {
                    mode = "DEACTIVATED",
                    message = $"La categoría '{cat.Name}' está vinculada a {linkedCount} ticket(s) históricos. Se desactivó para preservar la integridad."
                });
            }

            _db.Categories.Remove(cat);
            await _db.SaveChangesAsync();
            return Ok(new { mode = "DELETED", message = $"Categoría '{cat.Name}' eliminada." });
        }

        return BadRequest(new { message = "Tipo de catálogo no válido." });
    }

    [HttpGet("audit")]
    [Authorize(Policy = "JustinoAdminOnly")]
    public async Task<IActionResult> GetAuditTrail([FromQuery] string? record = null)
    {
        var logs = await _auditService.GetRecentLogsAsync(150, record);
        return Ok(logs);
    }
}
