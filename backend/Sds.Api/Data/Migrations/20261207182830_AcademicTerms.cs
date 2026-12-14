using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AcademicTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OpticTemplateJson",
                table: "Exams",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Season",
                table: "Courses",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Mevcut dersler: Bologna yarıyılı çiftse bahar, değilse (tek ya da bilinmiyor) güz.
            migrationBuilder.Sql("UPDATE \"Courses\" SET \"Season\" = 2 WHERE \"Semester\" % 2 = 0;");

            migrationBuilder.CreateTable(
                name: "AcademicTerms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AcademicYear = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    Season = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    GradingJson = table.Column<string>(type: "text", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcademicTerms", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AcademicTerms_AcademicYear_Season",
                table: "AcademicTerms",
                columns: new[] { "AcademicYear", "Season" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AcademicTerms");

            migrationBuilder.DropColumn(
                name: "OpticTemplateJson",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "Season",
                table: "Courses");
        }
    }
}
