using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DocumentPerBooklet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_ExamDocuments",
                table: "ExamDocuments");

            migrationBuilder.AddColumn<string>(
                name: "Booklet",
                table: "ExamDocuments",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "A");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExamDocuments",
                table: "ExamDocuments",
                columns: new[] { "ExamId", "Booklet" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_ExamDocuments",
                table: "ExamDocuments");

            migrationBuilder.DropColumn(
                name: "Booklet",
                table: "ExamDocuments");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ExamDocuments",
                table: "ExamDocuments",
                column: "ExamId");
        }
    }
}
