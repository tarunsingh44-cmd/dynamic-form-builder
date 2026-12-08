using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MySetu.FormEngine.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Phase10Configuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "approver_field_name",
                table: "workflow_steps",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "parent_master_id",
                table: "masters",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "parent_item_id",
                table: "master_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "depends_on",
                table: "form_fields",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "user_role_id",
                table: "form_fields",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "decided_as_override",
                table: "approval_tasks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_masters_parent_master_id",
                table: "masters",
                column: "parent_master_id");

            migrationBuilder.CreateIndex(
                name: "ix_master_items_parent_item_id",
                table: "master_items",
                column: "parent_item_id");

            migrationBuilder.AddForeignKey(
                name: "fk_master_items_master_items_parent_item_id",
                table: "master_items",
                column: "parent_item_id",
                principalTable: "master_items",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_masters_masters_parent_master_id",
                table: "masters",
                column: "parent_master_id",
                principalTable: "masters",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_master_items_master_items_parent_item_id",
                table: "master_items");

            migrationBuilder.DropForeignKey(
                name: "fk_masters_masters_parent_master_id",
                table: "masters");

            migrationBuilder.DropIndex(
                name: "ix_masters_parent_master_id",
                table: "masters");

            migrationBuilder.DropIndex(
                name: "ix_master_items_parent_item_id",
                table: "master_items");

            migrationBuilder.DropColumn(
                name: "approver_field_name",
                table: "workflow_steps");

            migrationBuilder.DropColumn(
                name: "parent_master_id",
                table: "masters");

            migrationBuilder.DropColumn(
                name: "parent_item_id",
                table: "master_items");

            migrationBuilder.DropColumn(
                name: "depends_on",
                table: "form_fields");

            migrationBuilder.DropColumn(
                name: "user_role_id",
                table: "form_fields");

            migrationBuilder.DropColumn(
                name: "decided_as_override",
                table: "approval_tasks");
        }
    }
}
