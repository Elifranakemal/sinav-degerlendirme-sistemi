using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FacultyTerms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AcademicTerms_AcademicYear_Season",
                table: "AcademicTerms");

            migrationBuilder.AddColumn<int>(
                name: "FacultyId",
                table: "AcademicTerms",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AcademicTerms_AcademicYear_Season_FacultyId",
                table: "AcademicTerms",
                columns: new[] { "AcademicYear", "Season", "FacultyId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AcademicTerms_AcademicYear_Season_FacultyId",
                table: "AcademicTerms");

            migrationBuilder.DropColumn(
                name: "FacultyId",
                table: "AcademicTerms");

            migrationBuilder.CreateIndex(
                name: "IX_AcademicTerms_AcademicYear_Season",
                table: "AcademicTerms",
                columns: new[] { "AcademicYear", "Season" },
                unique: true);
        }
    }
}
