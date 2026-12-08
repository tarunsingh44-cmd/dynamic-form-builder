using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MySetu.FormEngine.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase9Configuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_workflow_steps_sequence",
                table: "workflow_steps");

            migrationBuilder.AddColumn<bool>(
                name: "is_retired",
                table: "workflow_steps",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "show_sections_as_tabs",
                table: "form_definitions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_workflow_steps_sequence",
                table: "workflow_steps",
                columns: new[] { "workflow_definition_id", "sequence" },
                unique: true,
                filter: "is_retired = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_workflow_steps_sequence",
                table: "workflow_steps");

            migrationBuilder.DropColumn(
                name: "is_retired",
                table: "workflow_steps");

            migrationBuilder.DropColumn(
                name: "show_sections_as_tabs",
                table: "form_definitions");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_steps_sequence",
                table: "workflow_steps",
                columns: new[] { "workflow_definition_id", "sequence" },
                unique: true);
        }
    }
}
