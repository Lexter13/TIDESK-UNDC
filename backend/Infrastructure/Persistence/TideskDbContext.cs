using System;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Tidesk.Domain.Entities;

namespace Tidesk.Infrastructure.Persistence;

/// <summary>
/// Contexto de Persistencia Relacional en PostgreSQL 18 mediante Entity Framework Core 10
/// </summary>
public class TideskDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    public TideskDbContext(DbContextOptions<TideskDbContext> options) : base(options)
    {
    }

    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserPermission> UserPermissions => Set<UserPermission>();
    public DbSet<Campus> Campuses => Set<Campus>();
    public DbSet<ItArea> ItAreas => Set<ItArea>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Subcategory> Subcategories => Set<Subcategory>();
    public DbSet<ItService> ItServices => Set<ItService>();
    public DbSet<LocationType> LocationTypes => Set<LocationType>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Priority> Priorities => Set<Priority>();
    public DbSet<TicketStatus> TicketStatuses => Set<TicketStatus>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<TicketSequence> TicketSequences => Set<TicketSequence>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketAssignment> TicketAssignments => Set<TicketAssignment>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<TicketDiagnostic> TicketDiagnostics => Set<TicketDiagnostic>();
    public DbSet<TicketSolution> TicketSolutions => Set<TicketSolution>();
    public DbSet<TicketEvidence> TicketEvidences => Set<TicketEvidence>();
    public DbSet<TicketStatusHistory> TicketStatusHistories => Set<TicketStatusHistory>();
    public DbSet<SlaTracking> SlaTrackings => Set<SlaTracking>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(b =>
        {
            b.ToTable("asp_net_users");
            b.HasIndex(u => u.Email).IsUnique();
            b.HasOne(u => u.Campus)
                .WithMany()
                .HasForeignKey(u => u.CampusId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ApplicationRole>(b => b.ToTable("asp_net_roles"));
        builder.Entity<IdentityUserRole<Guid>>(b => b.ToTable("asp_net_user_roles"));
        builder.Entity<IdentityUserClaim<Guid>>(b => b.ToTable("asp_net_user_claims"));
        builder.Entity<IdentityRoleClaim<Guid>>(b => b.ToTable("asp_net_role_claims"));
        builder.Entity<IdentityUserLogin<Guid>>(b => b.ToTable("asp_net_user_logins"));
        builder.Entity<IdentityUserToken<Guid>>(b => b.ToTable("asp_net_user_tokens"));

        builder.Entity<Permission>(b =>
        {
            b.ToTable("permissions");
            b.HasIndex(p => p.Code).IsUnique();
        });

        builder.Entity<UserPermission>(b =>
        {
            b.ToTable("user_permissions");
            b.HasIndex(up => new { up.UserId, up.PermissionId }).IsUnique();
        });

        builder.Entity<Campus>(b =>
        {
            b.ToTable("campuses");
            b.HasIndex(c => c.Code).IsUnique();
        });

        builder.Entity<ItArea>(b =>
        {
            b.ToTable("it_areas");
            b.HasIndex(a => a.Code).IsUnique();
        });

        builder.Entity<Category>(b =>
        {
            b.ToTable("categories");
            b.HasIndex(c => c.Code).IsUnique();
            b.HasOne(c => c.ItArea)
                .WithMany()
                .HasForeignKey(c => c.ItAreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Subcategory>(b =>
        {
            b.ToTable("subcategories");
            b.HasIndex(s => s.Code).IsUnique();
            b.HasOne(s => s.Category)
                .WithMany()
                .HasForeignKey(s => s.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ItService>(b =>
        {
            b.ToTable("it_services");
            b.HasIndex(s => s.Code).IsUnique();
            b.HasOne(s => s.ItArea)
                .WithMany()
                .HasForeignKey(s => s.ItAreaId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<LocationType>(b =>
        {
            b.ToTable("location_types");
            b.HasIndex(lt => lt.Code).IsUnique();
        });

        builder.Entity<Location>(b =>
        {
            b.ToTable("locations");
            b.HasIndex(l => l.Code).IsUnique();
            b.HasOne(l => l.Campus)
                .WithMany()
                .HasForeignKey(l => l.CampusId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne(l => l.LocationType)
                .WithMany()
                .HasForeignKey(l => l.LocationTypeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Priority>(b =>
        {
            b.ToTable("priorities");
            b.HasIndex(p => p.Code).IsUnique();
        });

        builder.Entity<TicketStatus>(b =>
        {
            b.ToTable("ticket_statuses");
            b.HasIndex(s => s.Code).IsUnique();
        });

        builder.Entity<SlaPolicy>(b =>
        {
            b.ToTable("sla_policies");
            b.HasIndex(sp => sp.PriorityId).IsUnique();
        });

        builder.Entity<TicketSequence>(b =>
        {
            b.ToTable("ticket_sequences");
            b.HasKey(ts => ts.Year);
        });

        builder.Entity<Ticket>(b =>
        {
            b.ToTable("tickets");
            b.HasIndex(t => t.Code).IsUnique();
            b.HasIndex(t => t.RequesterId);
            b.HasIndex(t => t.StatusId);
            b.HasIndex(t => t.PriorityId);
            b.HasIndex(t => t.AssignedJpId);
            b.HasIndex(t => t.CreatedAt);

            b.HasOne(t => t.Requester)
                .WithMany()
                .HasForeignKey(t => t.RequesterId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.Priority)
                .WithMany()
                .HasForeignKey(t => t.PriorityId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.InitialPriority)
                .WithMany()
                .HasForeignKey(t => t.InitialPriorityId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.Status)
                .WithMany()
                .HasForeignKey(t => t.StatusId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.AssignedJp)
                .WithMany()
                .HasForeignKey(t => t.AssignedJpId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(t => t.SlaTracking)
                .WithOne()
                .HasForeignKey<SlaTracking>(s => s.TicketId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(t => t.Solution)
                .WithOne()
                .HasForeignKey<TicketSolution>(s => s.TicketId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TicketAssignment>(b => b.ToTable("ticket_assignments"));
        builder.Entity<TicketComment>(b => b.ToTable("ticket_comments"));
        builder.Entity<TicketDiagnostic>(b => b.ToTable("ticket_diagnostics"));
        builder.Entity<TicketSolution>(b => b.ToTable("ticket_solutions"));
        builder.Entity<TicketEvidence>(b =>
        {
            b.ToTable("ticket_evidences");
            b.HasIndex(e => e.Uuid).IsUnique();
            b.HasIndex(e => e.StoredFilename).IsUnique();
        });
        builder.Entity<TicketStatusHistory>(b => b.ToTable("ticket_status_history"));
        builder.Entity<SlaTracking>(b => b.ToTable("sla_trackings"));
        builder.Entity<Notification>(b => b.ToTable("notifications"));
        builder.Entity<SystemSetting>(b =>
        {
            b.ToTable("system_settings");
            b.HasIndex(s => s.SettingKey).IsUnique();
        });
        builder.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs");
            b.HasIndex(a => a.CreatedAt);
            b.HasIndex(a => a.AffectedRecord);
        });
    }
}
