using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class GradingVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EffectiveSeason",
                table: "GradingSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EffectiveYear",
                table: "GradingSettings",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EffectiveSeason",
                table: "GradingSettings");

            migrationBuilder.DropColumn(
                name: "EffectiveYear",
                table: "GradingSettings");
        }
    }
}
