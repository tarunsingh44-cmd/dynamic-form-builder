using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MySetu.FormEngine.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase11ModuleFormTabs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "show_forms_as_tabs",
                table: "modules",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "show_forms_as_tabs",
                table: "modules");
        }
    }
}
