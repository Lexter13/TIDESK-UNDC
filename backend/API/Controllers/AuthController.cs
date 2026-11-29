using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Tidesk.Application.DTOs;
using Tidesk.Application.Interfaces;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Infrastructure.Persistence;

namespace Tidesk.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly TideskDbContext _db;
    private readonly IAuditService _audit;
    private readonly IAntiforgery _antiforgery;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        TideskDbContext db,
        IAuditService audit,
        IAntiforgery antiforgery)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _db = db;
        _audit = audit;
        _antiforgery = antiforgery;
    }

    [HttpGet("csrf-token")]
    [AllowAnonymous]
    public IActionResult GetCsrfToken()
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { requestToken = tokens.RequestToken });
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("AuthBruteForcePolicy")]
    public async Task<IActionResult> RegisterSolicitante([FromBody] RegisterSolicitanteRequestDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var email = dto.Email.Trim().ToLowerInvariant();
        var allowedDomainsSetting = await _db.SystemSettings
            .Where(s => s.SettingKey == "allowed_institutional_domains")
            .Select(s => s.SettingValue)
            .FirstOrDefaultAsync() ?? "undc.edu.pe";

        var allowedDomains = allowedDomainsSetting.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var emailDomain = email.Split('@').LastOrDefault() ?? string.Empty;

        if (!allowedDomains.Contains(emailDomain, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = $"El correo debe pertenecer al dominio institucional autorizado (@{string.Join(", @", allowedDomains)})." });
        }

        var existing = await _userManager.FindByEmailAsync(email);
        if (existing != null)
        {
            return Conflict(new { message = "Ya existe una cuenta registrada con ese correo institucional." });
        }

        var verificationCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToUpperInvariant();
        var codeHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(verificationCode))).ToLowerInvariant();

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FullName = dto.FullName.Trim(),
            DocumentNumber = dto.DocumentNumber?.Trim(),
            PhoneNumber = dto.PhoneNumber?.Trim(),
            DepartmentOrFaculty = dto.DepartmentOrFaculty.Trim(),
            CampusId = dto.CampusId,
            EmailConfirmed = false,
            IsActive = true,
            EmailVerificationCodeHash = codeHash,
            EmailVerificationExpiresAt = DateTimeOffset.UtcNow.AddHours(24),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var result = await _userManager.CreateAsync(user, dto.Password);
        if (!result.Succeeded)
        {
            return BadRequest(new { message = string.Join(" ", result.Errors.Select(e => e.Description)) });
        }

        await _userManager.AddToRoleAsync(user, SecurityConstants.RoleSolicitante);

        await _audit.LogEventAsync(
            user.Id,
            user.FullName,
            SecurityConstants.RoleSolicitante,
            "REGISTRO_SOLICITANTE",
            email,
            null,
            new { user.FullName, user.Email, user.DepartmentOrFaculty },
            HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new
        {
            message = "Registro exitoso. Se ha enviado un código de verificación a su correo institucional.",
            email = user.Email
        });
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [EnableRateLimiting("AuthBruteForcePolicy")]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequestDto dto)
    {
        var user = await _userManager.FindByEmailAsync(dto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return BadRequest(new { message = "Cuenta no encontrada." });
        }

        if (user.EmailConfirmed)
        {
            return Ok(new { message = "El correo institucional ya se encuentra verificado." });
        }

        var codeHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dto.VerificationCode.Trim().ToUpperInvariant()))).ToLowerInvariant();
        if (user.EmailVerificationCodeHash != codeHash || user.EmailVerificationExpiresAt < DateTimeOffset.UtcNow)
        {
            return BadRequest(new { message = "El código de verificación es inválido o ha expirado." });
        }

        user.EmailConfirmed = true;
        user.EmailVerificationCodeHash = null;
        user.EmailVerificationExpiresAt = null;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await _userManager.UpdateAsync(user);

        await _audit.LogEventAsync(
            user.Id,
            user.FullName,
            SecurityConstants.RoleSolicitante,
            "VERIFICACION_CORREO_EXITOSA",
            user.Email ?? string.Empty);

        return Ok(new { message = "Correo institucional verificado correctamente. Ya puede iniciar sesión." });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("AuthBruteForcePolicy")]
    public async Task<IActionResult> Login([FromBody] LoginRequestDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(new { message = "Ingrese su correo institucional y contraseña." });
        }

        var user = await _userManager.FindByEmailAsync(dto.Email.Trim().ToLowerInvariant());
        if (user == null)
        {
            return Unauthorized(new { message = "Credenciales inválidas. Verifique su correo institucional y contraseña." });
        }

        if (!user.IsActive)
        {
            return StatusCode(403, new { message = "Su cuenta institucional se encuentra deshabilitada." });
        }

        if (!user.EmailConfirmed)
        {
            return StatusCode(403, new { message = "Debe verificar su correo electrónico institucional antes de iniciar sesión." });
        }

        var signInResult = await _signInManager.PasswordSignInAsync(
            user,
            dto.Password,
            isPersistent: false,
            lockoutOnFailure: true);

        if (signInResult.IsLockedOut)
        {
            await _audit.LogEventAsync(
                user.Id,
                user.FullName,
                "bloqueado",
                "CUENTA_BLOQUEADA_FUERZA_BRUTA",
                user.Email ?? string.Empty);

            return StatusCode(429, new { message = "Cuenta bloqueada temporalmente por múltiples intentos fallidos." });
        }

        if (!signInResult.Succeeded)
        {
            return Unauthorized(new { message = "Credenciales inválidas. Verifique su correo institucional y contraseña." });
        }

        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        user.LastLoginAt = DateTimeOffset.UtcNow;
        await _userManager.UpdateAsync(user);

        var grantedPermissions = await _db.UserPermissions
            .Include(up => up.Permission)
            .Where(up => up.UserId == user.Id && up.IsGranted && up.Permission != null && !up.Permission.IsForbiddenForJp)
            .Select(up => up.Permission!.Code)
            .ToListAsync();

        await _audit.LogEventAsync(
            user.Id,
            user.FullName,
            role,
            "INICIO_SESION",
            user.Email ?? string.Empty,
            null,
            null,
            HttpContext.Connection.RemoteIpAddress?.ToString());

        return Ok(new
        {
            id = user.Id,
            fullName = user.FullName,
            email = user.Email,
            role = role,
            panel = role == SecurityConstants.RoleSolicitante ? "solicitante" : "soporte",
            department = user.DepartmentOrFaculty,
            permissions = role == SecurityConstants.RoleAdminGeneral
                ? new[] { "*" }
                : grantedPermissions.ToArray()
        });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user != null)
        {
            var roles = await _userManager.GetRolesAsync(user);
            await _audit.LogEventAsync(user.Id, user.FullName, roles.FirstOrDefault() ?? "", "CIERRE_SESION", user.Email ?? "");
        }
        await _signInManager.SignOutAsync();
        return Ok(new { message = "Sesión cerrada correctamente." });
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> CurrentSession()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null || !user.IsActive)
        {
            return Unauthorized();
        }
        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.FirstOrDefault() ?? SecurityConstants.RoleSolicitante;

        var grantedPermissions = await _db.UserPermissions
            .Include(up => up.Permission)
            .Where(up => up.UserId == user.Id && up.IsGranted && up.Permission != null && !up.Permission.IsForbiddenForJp)
            .Select(up => up.Permission!.Code)
            .ToListAsync();

        return Ok(new
        {
            id = user.Id,
            fullName = user.FullName,
            email = user.Email,
            role = role,
            panel = role == SecurityConstants.RoleSolicitante ? "solicitante" : "soporte",
            department = user.DepartmentOrFaculty,
            phoneNumber = user.PhoneNumber,
            permissions = role == SecurityConstants.RoleAdminGeneral
                ? new[] { "*" }
                : grantedPermissions.ToArray()
        });
    }
}
