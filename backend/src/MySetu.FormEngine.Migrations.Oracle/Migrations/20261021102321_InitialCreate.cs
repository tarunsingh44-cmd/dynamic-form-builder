using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MySetu.FormEngine.Migrations.Oracle.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "app_roles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    description = table.Column<string>(type: "NVARCHAR2(400)", maxLength: 400, nullable: true),
                    is_system_role = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    name = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: true),
                    normalized_name = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: true),
                    concurrency_stamp = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "app_users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    full_name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    department = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    designation = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    employee_code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    manager_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    must_change_password = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    last_login_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    user_name = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: true),
                    normalized_user_name = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: true),
                    email = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: true),
                    normalized_email = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: true),
                    email_confirmed = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    password_hash = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    security_stamp = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    concurrency_stamp = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    phone_number = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    phone_number_confirmed = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    two_factor_enabled = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    lockout_end = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    lockout_enabled = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    access_failed_count = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_users", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_users_app_users_manager_id",
                        column: x => x.manager_id,
                        principalTable: "app_users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "masters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    description = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    parent_master_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"code\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_masters", x => x.id);
                    table.ForeignKey(
                        name: "fk_masters_masters_parent_master_id",
                        column: x => x.parent_master_id,
                        principalTable: "masters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "modules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    description = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    icon = table.Column<string>(type: "NVARCHAR2(60)", maxLength: 60, nullable: true),
                    display_order = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    show_forms_as_tabs = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"code\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "submission_counters",
                columns: table => new
                {
                    form_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    year = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    last_value = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_counters", x => new { x.form_id, x.year });
                });

            migrationBuilder.CreateTable(
                name: "app_role_claims",
                columns: table => new
                {
                    id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    role_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    claim_type = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    claim_value = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_role_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_role_claims_app_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "app_roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_user_claims",
                columns: table => new
                {
                    id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    user_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    claim_type = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    claim_value = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_user_claims", x => x.id);
                    table.ForeignKey(
                        name: "fk_app_user_claims_app_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_user_logins",
                columns: table => new
                {
                    login_provider = table.Column<string>(type: "NVARCHAR2(450)", maxLength: 450, nullable: false),
                    provider_key = table.Column<string>(type: "NVARCHAR2(450)", maxLength: 450, nullable: false),
                    provider_display_name = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    user_id = table.Column<Guid>(type: "RAW(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_user_logins", x => new { x.login_provider, x.provider_key });
                    table.ForeignKey(
                        name: "fk_app_user_logins_app_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_user_roles",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    role_id = table.Column<Guid>(type: "RAW(16)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_user_roles", x => new { x.user_id, x.role_id });
                    table.ForeignKey(
                        name: "fk_app_user_roles_app_roles_role_id",
                        column: x => x.role_id,
                        principalTable: "app_roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_app_user_roles_app_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "app_user_tokens",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    login_provider = table.Column<string>(type: "NVARCHAR2(450)", maxLength: 450, nullable: false),
                    name = table.Column<string>(type: "NVARCHAR2(450)", maxLength: 450, nullable: false),
                    value = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_user_tokens", x => new { x.user_id, x.login_provider, x.name });
                    table.ForeignKey(
                        name: "fk_app_user_tokens_app_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "refresh_tokens",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    user_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    token = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    revoked_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    replaced_by_token = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    created_by_ip = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_refresh_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_refresh_tokens_app_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "master_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    master_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    label = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    display_order = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    parent_item_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"code\" END", stored: false),
                    master_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"master_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_master_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_master_items_master_items_parent_item_id",
                        column: x => x.parent_item_id,
                        principalTable: "master_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_master_items_masters_master_id",
                        column: x => x.master_id,
                        principalTable: "masters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "form_definitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    module_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    description = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    instructions = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    status = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false, defaultValue: "Draft"),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    display_order = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    published_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    published_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    show_sections_as_tabs = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"code\" END", stored: false),
                    module_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"module_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_definitions", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_definitions_modules_module_id",
                        column: x => x.module_id,
                        principalTable: "modules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "form_rules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_definition_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    description = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    priority = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    condition_json = table.Column<string>(type: "NCLOB", nullable: true),
                    actions_json = table.Column<string>(type: "NCLOB", nullable: true),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"code\" IS NOT NULL THEN \"code\" END", stored: false),
                    form_definition_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"code\" IS NOT NULL THEN \"form_definition_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_rules", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_rules_form_definitions_form_definition_id",
                        column: x => x.form_definition_id,
                        principalTable: "form_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "form_sections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_definition_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    title = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    description = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    display_order = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    is_collapsible = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    is_collapsed_by_default = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"code\" IS NOT NULL THEN \"code\" END", stored: false),
                    form_definition_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"code\" IS NOT NULL THEN \"form_definition_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_sections", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_sections_form_definitions_form_definition_id",
                        column: x => x.form_definition_id,
                        principalTable: "form_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "form_snapshots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    structure_hash = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    contract_json = table.Column<string>(type: "NCLOB", nullable: true),
                    form_code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    form_name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    form_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"structure_hash\" IS NOT NULL THEN \"form_id\" END", stored: false),
                    structure_hash_live = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true, computedColumnSql: "CASE WHEN \"structure_hash\" IS NOT NULL THEN \"structure_hash\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_snapshots", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_snapshots_form_definitions_form_id",
                        column: x => x.form_id,
                        principalTable: "form_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "workflow_definitions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    description = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    status = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    is_active = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    published_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    published_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    code_live = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"code\" END", stored: false),
                    form_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"form_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workflow_definitions", x => x.id);
                    table.ForeignKey(
                        name: "fk_workflow_definitions_form_definitions_form_id",
                        column: x => x.form_id,
                        principalTable: "form_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "form_rows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_section_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    display_order = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_rows", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_rows_form_sections_form_section_id",
                        column: x => x.form_section_id,
                        principalTable: "form_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "form_submissions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    reference_number = table.Column<string>(type: "NVARCHAR2(80)", maxLength: 80, nullable: true),
                    title = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    form_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    module_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    snapshot_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    status = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    answers_json = table.Column<string>(type: "NCLOB", nullable: true),
                    calculated_json = table.Column<string>(type: "NCLOB", nullable: true),
                    submitted_by = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    submitted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    comment = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    reference_number_live = table.Column<string>(type: "NVARCHAR2(80)", maxLength: 80, nullable: true, computedColumnSql: "CASE WHEN \"is_deleted\" = 0 THEN \"reference_number\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_submissions", x => x.id);
                    table.ForeignKey(
                        name: "fk_form_submissions_form_definitions_form_id",
                        column: x => x.form_id,
                        principalTable: "form_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_submissions_form_snapshots_snapshot_id",
                        column: x => x.snapshot_id,
                        principalTable: "form_snapshots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_form_submissions_modules_module_id",
                        column: x => x.module_id,
                        principalTable: "modules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "workflow_steps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    workflow_definition_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    sequence = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    instructions = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true),
                    approver_kind = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    approver_role_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    approver_user_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    approver_field_name = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    sla_days = table.Column<int>(type: "NUMBER(10)", nullable: true),
                    condition_json = table.Column<string>(type: "NCLOB", nullable: true),
                    allow_self_approval = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    is_retired = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    sequence_live = table.Column<int>(type: "NUMBER(10)", nullable: true, computedColumnSql: "CASE WHEN \"is_retired\" = 0 THEN \"sequence\" END", stored: false),
                    workflow_definition_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"is_retired\" = 0 THEN \"workflow_definition_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workflow_steps", x => x.id);
                    table.ForeignKey(
                        name: "fk_workflow_steps_workflow_definitions_workflow_definition_id",
                        column: x => x.workflow_definition_id,
                        principalTable: "workflow_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "form_fields",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_definition_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    form_row_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    parent_field_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    component_type = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    field_name = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    label = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    placeholder = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    help_text = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    default_value = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    is_required = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    is_read_only = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    is_hidden = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    column_span = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    display_order = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    master_code = table.Column<string>(type: "NVARCHAR2(50)", maxLength: 50, nullable: true),
                    static_options_json = table.Column<string>(type: "NCLOB", nullable: true),
                    validation_json = table.Column<string>(type: "NCLOB", nullable: true),
                    formula = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    table_config_json = table.Column<string>(type: "NCLOB", nullable: true),
                    depends_on = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    user_role_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    field_name_live = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true, computedColumnSql: "CASE WHEN \"field_name\" IS NOT NULL THEN \"field_name\" END", stored: false),
                    form_definition_id_live = table.Column<Guid>(type: "RAW(16)", nullable: true, computedColumnSql: "CASE WHEN \"field_name\" IS NOT NULL THEN \"form_definition_id\" END", stored: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_fields", x => x.id);
                    table.CheckConstraint("ck_form_fields_one_parent", "((\"form_row_id\" IS NULL AND \"parent_field_id\" IS NOT NULL) OR (\"form_row_id\" IS NOT NULL AND \"parent_field_id\" IS NULL))");
                    table.ForeignKey(
                        name: "fk_form_fields_form_definitions_form_definition_id",
                        column: x => x.form_definition_id,
                        principalTable: "form_definitions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_form_fields_form_fields_parent_field_id",
                        column: x => x.parent_field_id,
                        principalTable: "form_fields",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_form_fields_form_rows_form_row_id",
                        column: x => x.form_row_id,
                        principalTable: "form_rows",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "submission_attachments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    submission_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    field_name = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    file_name = table.Column<string>(type: "NVARCHAR2(260)", maxLength: 260, nullable: true),
                    storage_key = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: true),
                    content_type = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    size_bytes = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    content_hash = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_attachments", x => x.id);
                    table.ForeignKey(
                        name: "fk_submission_attachments_form_submissions_submission_id",
                        column: x => x.submission_id,
                        principalTable: "form_submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "submission_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    submission_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    event_type = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    from_status = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: true),
                    to_status = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: true),
                    actor_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    actor_name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    detail = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_submission_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_submission_events_form_submissions_submission_id",
                        column: x => x.submission_id,
                        principalTable: "form_submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "approval_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    submission_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    workflow_step_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    workflow_definition_id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    round = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    sequence = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    step_name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    status = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    approver_kind = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    approver_role_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    assigned_to_user_id = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_unassigned = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    due_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    decided_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    decided_by_name = table.Column<string>(type: "NVARCHAR2(150)", maxLength: 150, nullable: true),
                    decided_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    decision = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: true),
                    decided_as_override = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    comment = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: true),
                    skip_reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    created_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    modified_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    modified_by = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    is_deleted = table.Column<bool>(type: "NUMBER(1)", nullable: false),
                    deleted_at_utc = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    deleted_by = table.Column<Guid>(type: "RAW(16)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_approval_tasks", x => x.id);
                    table.ForeignKey(
                        name: "fk_approval_tasks_form_submissions_submission_id",
                        column: x => x.submission_id,
                        principalTable: "form_submissions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_approval_tasks_workflow_definitions_workflow_definition_id",
                        column: x => x.workflow_definition_id,
                        principalTable: "workflow_definitions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_approval_tasks_workflow_steps_workflow_step_id",
                        column: x => x.workflow_step_id,
                        principalTable: "workflow_steps",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_app_role_claims_role_id",
                table: "app_role_claims",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "role_name_index",
                table: "app_roles",
                column: "normalized_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_app_user_claims_user_id",
                table: "app_user_claims",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_user_logins_user_id",
                table: "app_user_logins",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_app_user_roles_role_id",
                table: "app_user_roles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "email_index",
                table: "app_users",
                column: "normalized_email");

            migrationBuilder.CreateIndex(
                name: "ix_app_users_employee_code",
                table: "app_users",
                column: "employee_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_app_users_manager_id",
                table: "app_users",
                column: "manager_id");

            migrationBuilder.CreateIndex(
                name: "user_name_index",
                table: "app_users",
                column: "normalized_user_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_approval_tasks_inbox_role",
                table: "approval_tasks",
                columns: new[] { "status", "approver_role_id" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_tasks_inbox_user",
                table: "approval_tasks",
                columns: new[] { "status", "assigned_to_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_tasks_submission",
                table: "approval_tasks",
                columns: new[] { "submission_id", "round", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_approval_tasks_workflow_definition_id",
                table: "approval_tasks",
                column: "workflow_definition_id");

            migrationBuilder.CreateIndex(
                name: "ix_approval_tasks_workflow_step_id",
                table: "approval_tasks",
                column: "workflow_step_id");

            migrationBuilder.CreateIndex(
                name: "IX_form_definitions_module_id",
                table: "form_definitions",
                column: "module_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_definitions_module_id_code",
                table: "form_definitions",
                columns: new[] { "module_id_live", "code_live" },
                unique: true,
                filter: "\"module_id_live\" IS NOT NULL AND \"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_form_definitions_status_is_active",
                table: "form_definitions",
                columns: new[] { "status", "is_active" });

            migrationBuilder.CreateIndex(
                name: "IX_form_fields_form_definition_id",
                table: "form_fields",
                column: "form_definition_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_fields_form_definition_id_field_name",
                table: "form_fields",
                columns: new[] { "form_definition_id_live", "field_name_live" },
                unique: true,
                filter: "\"form_definition_id_live\" IS NOT NULL AND \"field_name_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_form_fields_form_row_id_display_order",
                table: "form_fields",
                columns: new[] { "form_row_id", "display_order" });

            migrationBuilder.CreateIndex(
                name: "ix_form_fields_parent_field_id_display_order",
                table: "form_fields",
                columns: new[] { "parent_field_id", "display_order" });

            migrationBuilder.CreateIndex(
                name: "ix_form_rows_form_section_id_display_order",
                table: "form_rows",
                columns: new[] { "form_section_id", "display_order" });

            migrationBuilder.CreateIndex(
                name: "ix_form_rules_form_definition_id_code",
                table: "form_rules",
                columns: new[] { "form_definition_id_live", "code_live" },
                unique: true,
                filter: "\"form_definition_id_live\" IS NOT NULL AND \"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_form_rules_form_definition_id_priority",
                table: "form_rules",
                columns: new[] { "form_definition_id", "priority" });

            migrationBuilder.CreateIndex(
                name: "ix_form_sections_form_definition_id_code",
                table: "form_sections",
                columns: new[] { "form_definition_id_live", "code_live" },
                unique: true,
                filter: "\"form_definition_id_live\" IS NOT NULL AND \"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_form_sections_form_definition_id_display_order",
                table: "form_sections",
                columns: new[] { "form_definition_id", "display_order" });

            migrationBuilder.CreateIndex(
                name: "ix_form_snapshots_form_hash",
                table: "form_snapshots",
                columns: new[] { "form_id_live", "structure_hash_live" },
                unique: true,
                filter: "\"form_id_live\" IS NOT NULL AND \"structure_hash_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_form_snapshots_form_id",
                table: "form_snapshots",
                column: "form_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_submissions_form_status",
                table: "form_submissions",
                columns: new[] { "form_id", "status", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_form_submissions_module_status",
                table: "form_submissions",
                columns: new[] { "module_id", "status", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_form_submissions_reference_number",
                table: "form_submissions",
                column: "reference_number_live",
                unique: true,
                filter: "\"reference_number_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_form_submissions_snapshot_id",
                table: "form_submissions",
                column: "snapshot_id");

            migrationBuilder.CreateIndex(
                name: "ix_form_submissions_submitted_by",
                table: "form_submissions",
                columns: new[] { "submitted_by", "created_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_master_items_master_id_code",
                table: "master_items",
                columns: new[] { "master_id_live", "code_live" },
                unique: true,
                filter: "\"master_id_live\" IS NOT NULL AND \"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_master_items_master_id_is_active_display_order",
                table: "master_items",
                columns: new[] { "master_id", "is_active", "display_order" });

            migrationBuilder.CreateIndex(
                name: "ix_master_items_parent_item_id",
                table: "master_items",
                column: "parent_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_masters_code",
                table: "masters",
                column: "code_live",
                unique: true,
                filter: "\"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_masters_parent_master_id",
                table: "masters",
                column: "parent_master_id");

            migrationBuilder.CreateIndex(
                name: "ix_modules_code",
                table: "modules",
                column: "code_live",
                unique: true,
                filter: "\"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_modules_is_active_display_order",
                table: "modules",
                columns: new[] { "is_active", "display_order" });

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_token",
                table: "refresh_tokens",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_refresh_tokens_user_id_expires_at_utc",
                table: "refresh_tokens",
                columns: new[] { "user_id", "expires_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_submission_attachments_storage_key",
                table: "submission_attachments",
                column: "storage_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_submission_attachments_submission_id",
                table: "submission_attachments",
                column: "submission_id");

            migrationBuilder.CreateIndex(
                name: "ix_submission_events_submission",
                table: "submission_events",
                columns: new[] { "submission_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_workflow_definitions_code",
                table: "workflow_definitions",
                column: "code_live",
                unique: true,
                filter: "\"code_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_definitions_form",
                table: "workflow_definitions",
                column: "form_id_live",
                unique: true,
                filter: "\"form_id_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_definitions_form_id",
                table: "workflow_definitions",
                column: "form_id");

            migrationBuilder.CreateIndex(
                name: "ix_workflow_steps_sequence",
                table: "workflow_steps",
                columns: new[] { "workflow_definition_id_live", "sequence_live" },
                unique: true,
                filter: "\"workflow_definition_id_live\" IS NOT NULL AND \"sequence_live\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_steps_workflow_definition_id",
                table: "workflow_steps",
                column: "workflow_definition_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "app_role_claims");

            migrationBuilder.DropTable(
                name: "app_user_claims");

            migrationBuilder.DropTable(
                name: "app_user_logins");

            migrationBuilder.DropTable(
                name: "app_user_roles");

            migrationBuilder.DropTable(
                name: "app_user_tokens");

            migrationBuilder.DropTable(
                name: "approval_tasks");

            migrationBuilder.DropTable(
                name: "form_fields");

            migrationBuilder.DropTable(
                name: "form_rules");

            migrationBuilder.DropTable(
                name: "master_items");

            migrationBuilder.DropTable(
                name: "refresh_tokens");

            migrationBuilder.DropTable(
                name: "submission_attachments");

            migrationBuilder.DropTable(
                name: "submission_counters");

            migrationBuilder.DropTable(
                name: "submission_events");

            migrationBuilder.DropTable(
                name: "app_roles");

            migrationBuilder.DropTable(
                name: "workflow_steps");

            migrationBuilder.DropTable(
                name: "form_rows");

            migrationBuilder.DropTable(
                name: "masters");

            migrationBuilder.DropTable(
                name: "app_users");

            migrationBuilder.DropTable(
                name: "form_submissions");

            migrationBuilder.DropTable(
                name: "workflow_definitions");

            migrationBuilder.DropTable(
                name: "form_sections");

            migrationBuilder.DropTable(
                name: "form_snapshots");

            migrationBuilder.DropTable(
                name: "form_definitions");

            migrationBuilder.DropTable(
                name: "modules");
        }
    }
}
