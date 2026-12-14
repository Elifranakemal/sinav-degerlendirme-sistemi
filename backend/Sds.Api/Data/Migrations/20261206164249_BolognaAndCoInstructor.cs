using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sds.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class BolognaAndCoInstructor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BolognaProgram",
                table: "Departments",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BolognaProgramName",
                table: "Departments",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "InstructorId",
                table: "Courses",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<int>(
                name: "CoInstructorId",
                table: "Courses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Ects",
                table: "Courses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Elective",
                table: "Courses",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PracticeHours",
                table: "Courses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Semester",
                table: "Courses",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TheoryHours",
                table: "Courses",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Courses_CoInstructorId",
                table: "Courses",
                column: "CoInstructorId");

            migrationBuilder.AddForeignKey(
                name: "FK_Courses_Users_CoInstructorId",
                table: "Courses",
                column: "CoInstructorId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Courses_Users_CoInstructorId",
                table: "Courses");

            migrationBuilder.DropIndex(
                name: "IX_Courses_CoInstructorId",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "BolognaProgram",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "BolognaProgramName",
                table: "Departments");

            migrationBuilder.DropColumn(
                name: "CoInstructorId",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "Ects",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "Elective",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "PracticeHours",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "Semester",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "TheoryHours",
                table: "Courses");

            migrationBuilder.AlterColumn<int>(
                name: "InstructorId",
                table: "Courses",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
