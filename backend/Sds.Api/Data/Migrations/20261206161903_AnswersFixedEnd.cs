using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AnswersFixedEnd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Cevap alanı artık hep sabit boyutlu: satır sonuna kadar (-1) okunan eski şablonlar 100 soruluk alan alır.
            migrationBuilder.Sql("""UPDATE "OpticFormSettings" SET "AnswersEnd" = "AnswersStart" + 99 WHERE "AnswersEnd" < 0""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
