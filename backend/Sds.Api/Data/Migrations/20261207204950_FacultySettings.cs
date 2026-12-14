using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FacultySettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FacultyId",
                table: "OpticFormSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FacultyId",
                table: "GradingSettings",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FacultyId",
                table: "OpticFormSettings");

            migrationBuilder.DropColumn(
                name: "FacultyId",
                table: "GradingSettings");
        }
    }
}
