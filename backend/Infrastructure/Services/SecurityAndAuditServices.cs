using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tidesk.Application.Interfaces;
using Tidesk.Domain.Constants;
using Tidesk.Domain.Entities;
using Tidesk.Infrastructure.Persistence;

namespace Tidesk.Infrastructure.Services;

/// <summary>
/// Servicio de Auditoría Interna Inmutable (Sección 9 y 11)
/// </summary>
public class AuditService : IAuditService
{
    private readonly TideskDbContext _db;

    public AuditService(TideskDbContext db)
    {
        _db = db;
    }

    public async Task LogEventAsync(
        Guid? userId,
        string userName,
        string userRole,
        string action,
        string affectedRecord,
        object? oldValues = null,
        object? newValues = null,
        string? ipAddress = null)
    {
        var oldJson = oldValues != null ? JsonSerializer.Serialize(oldValues) : null;
        var newJson = newValues != null ? JsonSerializer.Serialize(newValues) : null;
        var now = DateTimeOffset.UtcNow;

        var lastHash = await _db.AuditLogs
            .OrderByDescending(a => a.Id)
            .Select(a => a.EntryHash)
            .FirstOrDefaultAsync() ?? new string('0', 64);

        var canonical = $"{lastHash}|{userId}|{userRole}|{action}|{affectedRecord}|{oldJson}|{newJson}|{now:O}";
        var entryHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();

        var entry = new AuditLog
        {
            UserId = userId,
            UserName = userName,
            UserRole = userRole,
            Action = action,
            AffectedRecord = affectedRecord,
            OldValues = oldJson,
            NewValues = newJson,
            IpAddress = ipAddress,
            EntryHash = entryHash,
            CreatedAt = now
        };

        _db.AuditLogs.Add(entry);
        await _db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<AuditLog>> GetRecentLogsAsync(int limit = 100, string? filterRecord = null)
    {
        var query = _db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(filterRecord))
        {
            query = query.Where(a => a.AffectedRecord.Contains(filterRecord) || a.Action.Contains(filterRecord));
        }
        return await query.OrderByDescending(a => a.Id).Take(limit).ToListAsync();
    }
}

/// <summary>
/// Servicio de Permisos de Mínimo Privilegio y Protección Anti-IDOR (Sección 4.2 y 11)
/// </summary>
public class PermissionService : IPermissionService
{
    private readonly TideskDbContext _db;

    public PermissionService(TideskDbContext db)
    {
        _db = db;
    }

    public async Task<bool> HasPermissionAsync(Guid userId, string roleName, string permissionCode)
    {
        if (string.Equals(roleName, SecurityConstants.RoleAdminGeneral, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(roleName, SecurityConstants.RoleSolicitante, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(roleName, SecurityConstants.RoleJefePracticas, StringComparison.OrdinalIgnoreCase))
        {
            // Regla absoluta: ningún JP puede obtener ni ejecutar permisos exclusivos de Justino
            if (SecurityConstants.ForbiddenPermissionsForJp.Contains(permissionCode))
            {
                return false;
            }

            return await _db.UserPermissions
                .Include(up => up.Permission)
                .AnyAsync(up =>
                    up.UserId == userId &&
                    up.IsGranted &&
                    up.Permission != null &&
                    !up.Permission.IsForbiddenForJp &&
                    up.Permission.Code == permissionCode);
        }

        return false;
    }

    public Task<bool> CanAccessTicketAsync(Guid userId, string roleName, Ticket ticket)
    {
        if (string.Equals(roleName, SecurityConstants.RoleAdminGeneral, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(true);
        }

        if (string.Equals(roleName, SecurityConstants.RoleSolicitante, StringComparison.OrdinalIgnoreCase))
        {
            // Protección Anti-IDOR: el solicitante solo puede ver sus propios tickets
            return Task.FromResult(ticket.RequesterId == userId);
        }

        if (string.Equals(roleName, SecurityConstants.RoleJefePracticas, StringComparison.OrdinalIgnoreCase))
        {
            // Un JP solo puede consultar las solicitudes que Justino le asigne
            return Task.FromResult(ticket.AssignedJpId == userId);
        }

        return Task.FromResult(false);
    }

    public async Task UpdateJpPermissionsAsync(Guid jpUserId, IReadOnlyList<string> permissionCodes, Guid adminUserId, string reason)
    {
        foreach (var code in permissionCodes)
        {
            if (SecurityConstants.ForbiddenPermissionsForJp.Contains(code))
            {
                throw new InvalidOperationException($"El permiso '{code}' es exclusivo de Justino y está prohibido para Jefes de Prácticas.");
            }
        }

        var allowedPermissions = await _db.Permissions
            .Where(p => !p.IsForbiddenForJp)
            .ToListAsync();

        var existing = await _db.UserPermissions
            .Where(up => up.UserId == jpUserId)
            .ToListAsync();

        _db.UserPermissions.RemoveRange(existing);

        foreach (var perm in allowedPermissions)
        {
            _db.UserPermissions.Add(new UserPermission
            {
                UserId = jpUserId,
                PermissionId = perm.Id,
                IsGranted = permissionCodes.Contains(perm.Code, StringComparer.OrdinalIgnoreCase),
                GrantedBy = adminUserId,
                Reason = reason,
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }

        await _db.SaveChangesAsync();
    }
}

/// <summary>
/// Servicio de Protección y Validación Real de Fotografías y Evidencias (Sección 11)
/// </summary>
public class EvidenceService : IEvidenceService
{
    private readonly TideskDbContext _db;
    private readonly string _privateStorageRoot;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    public EvidenceService(TideskDbContext db)
    {
        _db = db;
        _privateStorageRoot = Path.Combine(AppContext.BaseDirectory, "PrivateStorage", "Evidences");
        Directory.CreateDirectory(_privateStorageRoot);
    }

    public async Task<TicketEvidence> StoreVerifiedEvidenceAsync(
        int ticketId,
        Guid uploadedBy,
        string stage,
        string originalFileName,
        string contentType,
        Stream fileStream,
        bool isVisibleToRequester)
    {
        var ext = Path.GetExtension(originalFileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
        {
            throw new InvalidOperationException("Formato no autorizado. Solo se permiten fotografías JPG, PNG o WEBP.");
        }

        using var ms = new MemoryStream();
        await fileStream.CopyToAsync(ms);
        var bytes = ms.ToArray();

        if (bytes.Length == 0 || bytes.Length > 5 * 1024 * 1024)
        {
            throw new InvalidOperationException("El archivo fotográfico excede el límite máximo permitido de 5 MB.");
        }

        // Validación de cabecera mágica (Magic Bytes) del tipo real de imagen
        if (!HasValidImageSignature(bytes, ext))
        {
            throw new InvalidOperationException("El tipo real del archivo no corresponde a una imagen válida.");
        }

        var uuid = Guid.NewGuid();
        var storedFilename = $"evid_{uuid:N}{ext}";
        var fullPath = Path.Combine(_privateStorageRoot, storedFilename);
        await File.WriteAllBytesAsync(fullPath, bytes);

        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        var evidence = new TicketEvidence
        {
            Uuid = uuid,
            TicketId = ticketId,
            UploadedBy = uploadedBy,
            Stage = stage,
            OriginalFilename = Path.GetFileName(originalFileName),
            StoredFilename = storedFilename,
            MimeType = contentType,
            FileExtension = ext.TrimStart('.'),
            FileSizeBytes = bytes.Length,
            Sha256Checksum = sha256,
            IsVisibleToRequester = isVisibleToRequester,
            CreatedAt = DateTimeOffset.UtcNow
        };

        _db.TicketEvidences.Add(evidence);
        await _db.SaveChangesAsync();
        return evidence;
    }

    private static bool HasValidImageSignature(byte[] bytes, string ext)
    {
        if (bytes.Length < 12) return false;

        // JPEG: FF D8 FF
        if ((ext == ".jpg" || ext == ".jpeg") && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return true;

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (ext == ".png" && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return true;

        // WEBP: RIFF....WEBP
        if (ext == ".webp" && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            return true;

        return false;
    }
}
