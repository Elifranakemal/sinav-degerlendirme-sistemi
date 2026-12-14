using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OpticExtraField : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExtraEnd",
                table: "OpticFormSettings",
                type: "integer",
                nullable: false,
                defaultValue: -1);

            migrationBuilder.AddColumn<string>(
                name: "ExtraLabel",
                table: "OpticFormSettings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExtraStart",
                table: "OpticFormSettings",
                type: "integer",
                nullable: false,
                defaultValue: -1);

            migrationBuilder.AddColumn<string>(
                name: "OpticExtra",
                table: "ExamStudents",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExtraEnd",
                table: "OpticFormSettings");

            migrationBuilder.DropColumn(
                name: "ExtraLabel",
                table: "OpticFormSettings");

            migrationBuilder.DropColumn(
                name: "ExtraStart",
                table: "OpticFormSettings");

            migrationBuilder.DropColumn(
                name: "OpticExtra",
                table: "ExamStudents");
        }
    }
}
