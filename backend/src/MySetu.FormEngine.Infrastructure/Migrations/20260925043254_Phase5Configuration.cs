using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MySetu.FormEngine.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase5Configuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "form_row_id",
                table: "form_fields",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "parent_field_id",
                table: "form_fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "table_config_json",
                table: "form_fields",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_form_fields_parent_field_id_display_order",
                table: "form_fields",
                columns: new[] { "parent_field_id", "display_order" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_form_fields_one_parent",
                table: "form_fields",
                sql: "(form_row_id IS NULL) <> (parent_field_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_form_fields_form_fields_parent_field_id",
                table: "form_fields",
                column: "parent_field_id",
                principalTable: "form_fields",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_form_fields_form_fields_parent_field_id",
                table: "form_fields");

            migrationBuilder.DropIndex(
                name: "ix_form_fields_parent_field_id_display_order",
                table: "form_fields");

            migrationBuilder.DropCheckConstraint(
                name: "ck_form_fields_one_parent",
                table: "form_fields");

            migrationBuilder.DropColumn(
                name: "parent_field_id",
                table: "form_fields");

            migrationBuilder.DropColumn(
                name: "table_config_json",
                table: "form_fields");

            migrationBuilder.AlterColumn<Guid>(
                name: "form_row_id",
                table: "form_fields",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
