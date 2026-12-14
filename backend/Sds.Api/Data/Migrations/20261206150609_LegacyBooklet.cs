using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class LegacyBooklet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Örnek veriler artık 23. sütunda kitapçık taşıyor; eski düzen şablonu kitapçıksızsa (-1) bu sütunu okusun.
            migrationBuilder.Sql("""UPDATE "OpticFormSettings" SET "BookletStart" = 23, "BookletEnd" = 23 WHERE ("Name" = 'Eski örnek düzen (örnek.txt)' OR "Name" = '') AND "BookletStart" = -1 AND "AnswersStart" = 24""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE "OpticFormSettings" SET "BookletStart" = -1, "BookletEnd" = -1 WHERE "Name" = 'Eski örnek düzen (örnek.txt)' AND "BookletStart" = 23 AND "BookletEnd" = 23""");
        }
    }
}
