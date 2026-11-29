using System;
using System.IO;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tidesk.Infrastructure.Persistence;

#nullable disable

namespace Tidesk.Infrastructure.Migrations;

[DbContext(typeof(TideskDbContext))]
[Migration("20261116000001_InitialPostgreSql18Schema")]
public partial class InitialPostgreSql18Schema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Ejecuta la definición relacional PostgreSQL 18 completa e inicialización de catálogos UNDC
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "database", "01_schema_postgresql18.sql");
        if (File.Exists(schemaPath))
        {
            migrationBuilder.Sql(File.ReadAllText(schemaPath));
        }

        var seedPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "database", "02_seed_institutional_undc.sql");
        if (File.Exists(seedPath))
        {
            migrationBuilder.Sql(File.ReadAllText(seedPath));
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            DROP TRIGGER IF EXISTS trg_audit_logs_immutable ON audit_logs;
            DROP TABLE IF EXISTS audit_logs CASCADE;
            DROP TABLE IF EXISTS notifications CASCADE;
            DROP TABLE IF EXISTS sla_trackings CASCADE;
            DROP TABLE IF EXISTS ticket_status_history CASCADE;
            DROP TABLE IF EXISTS ticket_evidences CASCADE;
            DROP TABLE IF EXISTS ticket_solutions CASCADE;
            DROP TABLE IF EXISTS ticket_diagnostics CASCADE;
            DROP TABLE IF EXISTS ticket_comments CASCADE;
            DROP TABLE IF EXISTS ticket_assignments CASCADE;
            DROP TABLE IF EXISTS tickets CASCADE;
            DROP TABLE IF EXISTS ticket_sequences CASCADE;
            DROP TABLE IF EXISTS sla_policies CASCADE;
            DROP TABLE IF EXISTS ticket_statuses CASCADE;
            DROP TABLE IF EXISTS priorities CASCADE;
            DROP TABLE IF EXISTS locations CASCADE;
            DROP TABLE IF EXISTS location_types CASCADE;
            DROP TABLE IF EXISTS it_services CASCADE;
            DROP TABLE IF EXISTS subcategories CASCADE;
            DROP TABLE IF EXISTS categories CASCADE;
            DROP TABLE IF EXISTS it_areas CASCADE;
            DROP TABLE IF EXISTS user_permissions CASCADE;
            DROP TABLE IF EXISTS permissions CASCADE;
            DROP TABLE IF EXISTS asp_net_role_claims CASCADE;
            DROP TABLE IF EXISTS asp_net_user_claims CASCADE;
            DROP TABLE IF EXISTS asp_net_user_roles CASCADE;
            DROP TABLE IF EXISTS asp_net_users CASCADE;
            DROP TABLE IF EXISTS campuses CASCADE;
            DROP TABLE IF EXISTS asp_net_roles CASCADE;
            DROP TABLE IF EXISTS system_settings CASCADE;
        ");
    }
}
