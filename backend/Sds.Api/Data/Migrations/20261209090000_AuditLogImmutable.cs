using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <summary>Denetim kaydı yalnız eklenir: satır güncellenemez, silinemez, tablo boşaltılamaz (DB düzeyinde).</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261209090000_AuditLogImmutable")]
    public partial class AuditLogImmutable : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION audit_log_append_only() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'AuditLogs yalnız eklenebilir; güncelleme ve silme yasaktır.';
                END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER audit_log_no_change BEFORE UPDATE OR DELETE ON "AuditLogs"
                    FOR EACH ROW EXECUTE FUNCTION audit_log_append_only();
                CREATE TRIGGER audit_log_no_truncate BEFORE TRUNCATE ON "AuditLogs"
                    FOR EACH STATEMENT EXECUTE FUNCTION audit_log_append_only();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS audit_log_no_truncate ON "AuditLogs";
                DROP TRIGGER IF EXISTS audit_log_no_change ON "AuditLogs";
                DROP FUNCTION IF EXISTS audit_log_append_only();
                """);
        }
    }
}
