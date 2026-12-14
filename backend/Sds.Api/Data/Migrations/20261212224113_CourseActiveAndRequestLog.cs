using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CourseActiveAndRequestLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Veri korunur: onaylı ders aktif, bekleyen/reddedilen ders pasif olur. Bekleyen yardımcı talepleri doğrudan atanmış sayılır (silinmez).
            migrationBuilder.AddColumn<bool>(
                name: "Active",
                table: "Courses",
                type: "boolean",
                nullable: false,
                defaultValue: true);
            migrationBuilder.Sql("UPDATE \"Courses\" SET \"Active\" = (\"Approval\" = 1);");

            migrationBuilder.DropColumn(
                name: "Approval",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "RequestNote",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "Approved",
                table: "CourseAssistants");

            migrationBuilder.DropColumn(
                name: "RemovalRequested",
                table: "CourseAssistants");

            migrationBuilder.DropColumn(
                name: "RequestNote",
                table: "CourseAssistants");

            migrationBuilder.CreateTable(
                name: "RequestLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: true),
                    UserName = table.Column<string>(type: "text", nullable: true),
                    Role = table.Column<string>(type: "text", nullable: true),
                    Method = table.Column<string>(type: "text", nullable: false),
                    Path = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    DurationMs = table.Column<int>(type: "integer", nullable: false),
                    Ip = table.Column<string>(type: "text", nullable: true),
                    UserAgent = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RequestLogs_At",
                table: "RequestLogs",
                column: "At");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RequestLogs");

            migrationBuilder.DropColumn(
                name: "Active",
                table: "Courses");

            migrationBuilder.AddColumn<int>(
                name: "Approval",
                table: "Courses",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "RequestNote",
                table: "Courses",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Approved",
                table: "CourseAssistants",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RemovalRequested",
                table: "CourseAssistants",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RequestNote",
                table: "CourseAssistants",
                type: "text",
                nullable: true);
        }
    }
}
