using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tasker.Storage.Db.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "edit_locks",
                columns: table => new
                {
                    Entity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    HolderKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    HolderName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    AcquiredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_edit_locks", x => new { x.Entity, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "projects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_projects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Username = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    NormalizedUsername = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    SecurityStamp = table.Column<Guid>(type: "uuid", nullable: false),
                    IsAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.Id);
                    table.ForeignKey(
                        name: "FK_users_users_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "boards",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_boards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_boards_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "field_enums",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_field_enums", x => x.Id);
                    table.ForeignKey(
                        name: "FK_field_enums_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "link_types",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OutwardName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    InwardName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AllowCycles = table.Column<bool>(type: "boolean", nullable: false),
                    Hierarchical = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_link_types", x => x.Id);
                    table.ForeignKey(
                        name: "FK_link_types_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "series",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Prefix = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_series", x => x.Id);
                    table.ForeignKey(
                        name: "FK_series_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "status_sets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_status_sets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_status_sets_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "statuses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Color = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    Icon = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_statuses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_statuses_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "agent_tokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Prefix = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agent_tokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_agent_tokens_users_AgentId",
                        column: x => x.AgentId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "project_members",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AgentRights = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_members", x => new { x.ProjectId, x.UserId });
                    table.ForeignKey(
                        name: "FK_project_members_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_project_members_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "refresh_tokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FamilyRevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_refresh_tokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_refresh_tokens_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "board_columns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BoardId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Query = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_board_columns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_board_columns_boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "field_enum_values",
                columns: table => new
                {
                    EnumId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_field_enum_values", x => new { x.EnumId, x.Id });
                    table.ForeignKey(
                        name: "FK_field_enum_values_field_enums_EnumId",
                        column: x => x.EnumId,
                        principalTable: "field_enums",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "fields",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Multiple = table.Column<bool>(type: "boolean", nullable: false),
                    EnumId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_fields_field_enums_EnumId",
                        column: x => x.EnumId,
                        principalTable: "field_enums",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_fields_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "board_status_sets",
                columns: table => new
                {
                    BoardId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatusSetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_board_status_sets", x => new { x.BoardId, x.StatusSetId });
                    table.ForeignKey(
                        name: "FK_board_status_sets_boards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "boards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_board_status_sets_status_sets_StatusSetId",
                        column: x => x.StatusSetId,
                        principalTable: "status_sets",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "task_types",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    StatusSetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_types", x => x.Id);
                    table.ForeignKey(
                        name: "FK_task_types_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_task_types_status_sets_StatusSetId",
                        column: x => x.StatusSetId,
                        principalTable: "status_sets",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "status_set_statuses",
                columns: table => new
                {
                    StatusSetId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatusId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_status_set_statuses", x => new { x.StatusSetId, x.StatusId });
                    table.ForeignKey(
                        name: "FK_status_set_statuses_status_sets_StatusSetId",
                        column: x => x.StatusSetId,
                        principalTable: "status_sets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_status_set_statuses_statuses_StatusId",
                        column: x => x.StatusId,
                        principalTable: "statuses",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "board_column_drop_statuses",
                columns: table => new
                {
                    ColumnId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatusSetId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatusId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_board_column_drop_statuses", x => new { x.ColumnId, x.StatusSetId });
                    table.ForeignKey(
                        name: "FK_board_column_drop_statuses_board_columns_ColumnId",
                        column: x => x.ColumnId,
                        principalTable: "board_columns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_board_column_drop_statuses_status_sets_StatusSetId",
                        column: x => x.StatusSetId,
                        principalTable: "status_sets",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_board_column_drop_statuses_statuses_StatusId",
                        column: x => x.StatusId,
                        principalTable: "statuses",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "board_column_statuses",
                columns: table => new
                {
                    ColumnId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatusId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_board_column_statuses", x => new { x.ColumnId, x.StatusId });
                    table.ForeignKey(
                        name: "FK_board_column_statuses_board_columns_ColumnId",
                        column: x => x.ColumnId,
                        principalTable: "board_columns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_board_column_statuses_statuses_StatusId",
                        column: x => x.StatusId,
                        principalTable: "statuses",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "task_type_fields",
                columns: table => new
                {
                    TypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    FieldId = table.Column<Guid>(type: "uuid", nullable: false),
                    Required = table.Column<bool>(type: "boolean", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_type_fields", x => new { x.TypeId, x.FieldId });
                    table.ForeignKey(
                        name: "FK_task_type_fields_fields_FieldId",
                        column: x => x.FieldId,
                        principalTable: "fields",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_task_type_fields_task_types_TypeId",
                        column: x => x.TypeId,
                        principalTable: "task_types",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    ExternalId = table.Column<string>(type: "text", nullable: true),
                    TypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    StatusId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tasks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tasks_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_tasks_statuses_StatusId",
                        column: x => x.StatusId,
                        principalTable: "statuses",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_tasks_task_types_TypeId",
                        column: x => x.TypeId,
                        principalTable: "task_types",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "task_comments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AuthorKind = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EditedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Deleted = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_comments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_task_comments_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_fields",
                columns: table => new
                {
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    FieldId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    OwnName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OwnKey = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    OwnType = table.Column<int>(type: "integer", nullable: true),
                    OwnRequired = table.Column<bool>(type: "boolean", nullable: false),
                    OwnMultiple = table.Column<bool>(type: "boolean", nullable: false),
                    OwnEnumId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_fields", x => new { x.TaskId, x.FieldId });
                    table.ForeignKey(
                        name: "FK_task_fields_field_enums_OwnEnumId",
                        column: x => x.OwnEnumId,
                        principalTable: "field_enums",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_task_fields_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_links",
                columns: table => new
                {
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    TypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_links", x => new { x.TaskId, x.TypeId, x.TargetId });
                    table.ForeignKey(
                        name: "FK_task_links_link_types_TypeId",
                        column: x => x.TypeId,
                        principalTable: "link_types",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_task_links_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_series_numbers",
                columns: table => new
                {
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeriesId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_series_numbers", x => new { x.TaskId, x.SeriesId });
                    table.ForeignKey(
                        name: "FK_task_series_numbers_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "task_field_values",
                columns: table => new
                {
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    FieldId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Value = table.Column<string>(type: "text", nullable: false),
                    Number = table.Column<double>(type: "double precision", nullable: true),
                    OwnKey = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    OwnType = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_field_values", x => new { x.TaskId, x.FieldId, x.Position });
                    table.ForeignKey(
                        name: "FK_task_field_values_task_fields_TaskId_FieldId",
                        columns: x => new { x.TaskId, x.FieldId },
                        principalTable: "task_fields",
                        principalColumns: new[] { "TaskId", "FieldId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_agent_tokens_AgentId",
                table: "agent_tokens",
                column: "AgentId");

            migrationBuilder.CreateIndex(
                name: "IX_agent_tokens_TokenHash",
                table: "agent_tokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_board_column_drop_statuses_StatusId",
                table: "board_column_drop_statuses",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_board_column_drop_statuses_StatusSetId",
                table: "board_column_drop_statuses",
                column: "StatusSetId");

            migrationBuilder.CreateIndex(
                name: "IX_board_column_statuses_StatusId",
                table: "board_column_statuses",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_board_columns_BoardId",
                table: "board_columns",
                column: "BoardId");

            migrationBuilder.CreateIndex(
                name: "IX_board_status_sets_StatusSetId",
                table: "board_status_sets",
                column: "StatusSetId");

            migrationBuilder.CreateIndex(
                name: "IX_boards_ProjectId",
                table: "boards",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_edit_locks_ProjectId",
                table: "edit_locks",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_field_enums_ProjectId",
                table: "field_enums",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_fields_EnumId",
                table: "fields",
                column: "EnumId");

            migrationBuilder.CreateIndex(
                name: "IX_fields_ProjectId",
                table: "fields",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_link_types_ProjectId",
                table: "link_types",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_project_members_UserId",
                table: "project_members",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_FamilyId",
                table: "refresh_tokens",
                column: "FamilyId");

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_TokenHash",
                table: "refresh_tokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_refresh_tokens_UserId",
                table: "refresh_tokens",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_series_ProjectId_Prefix",
                table: "series",
                columns: new[] { "ProjectId", "Prefix" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_status_set_statuses_StatusId",
                table: "status_set_statuses",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_status_sets_ProjectId",
                table: "status_sets",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_statuses_ProjectId",
                table: "statuses",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_task_comments_ProjectId_TaskId_CreatedAt",
                table: "task_comments",
                columns: new[] { "ProjectId", "TaskId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_task_comments_TaskId",
                table: "task_comments",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_task_field_values_FieldId_Number",
                table: "task_field_values",
                columns: new[] { "FieldId", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_task_field_values_FieldId_Value",
                table: "task_field_values",
                columns: new[] { "FieldId", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_task_field_values_OwnKey_Number",
                table: "task_field_values",
                columns: new[] { "OwnKey", "Number" });

            migrationBuilder.CreateIndex(
                name: "IX_task_field_values_OwnKey_Value",
                table: "task_field_values",
                columns: new[] { "OwnKey", "Value" });

            migrationBuilder.CreateIndex(
                name: "IX_task_fields_FieldId",
                table: "task_fields",
                column: "FieldId");

            migrationBuilder.CreateIndex(
                name: "IX_task_fields_OwnEnumId",
                table: "task_fields",
                column: "OwnEnumId");

            migrationBuilder.CreateIndex(
                name: "IX_task_fields_OwnKey",
                table: "task_fields",
                column: "OwnKey");

            migrationBuilder.CreateIndex(
                name: "IX_task_links_TargetId",
                table: "task_links",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_task_links_TypeId",
                table: "task_links",
                column: "TypeId");

            migrationBuilder.CreateIndex(
                name: "IX_task_series_numbers_ProjectId_SeriesId_Number",
                table: "task_series_numbers",
                columns: new[] { "ProjectId", "SeriesId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_task_type_fields_FieldId",
                table: "task_type_fields",
                column: "FieldId");

            migrationBuilder.CreateIndex(
                name: "IX_task_types_ProjectId",
                table: "task_types",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_task_types_StatusSetId",
                table: "task_types",
                column: "StatusSetId");

            migrationBuilder.CreateIndex(
                name: "IX_tasks_ProjectId_CreatedAt",
                table: "tasks",
                columns: new[] { "ProjectId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_tasks_StatusId",
                table: "tasks",
                column: "StatusId");

            migrationBuilder.CreateIndex(
                name: "IX_tasks_TypeId",
                table: "tasks",
                column: "TypeId");

            migrationBuilder.CreateIndex(
                name: "IX_users_NormalizedEmail",
                table: "users",
                column: "NormalizedEmail",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_NormalizedUsername",
                table: "users",
                column: "NormalizedUsername",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_OwnerId",
                table: "users",
                column: "OwnerId");

            // Activity is stored with SQL because it is an append-only journal with provider-specific
            // identity/sequence syntax. It is part of the same versioned schema as the EF entities.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS task_activity (
                    seq BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                    agent TEXT NOT NULL, project TEXT, task TEXT,
                    operation INTEGER NOT NULL, outcome INTEGER NOT NULL, at_ticks BIGINT NOT NULL,
                    before_snapshot TEXT NULL, after_snapshot TEXT NULL, tool TEXT NULL,
                    entity_kind TEXT NULL, entity_id TEXT NULL, comment_before TEXT NULL,
                    comment_after TEXT NULL, entity_before TEXT NULL, entity_after TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS task_activity_agent_seq ON task_activity(agent, seq DESC);
                CREATE TABLE IF NOT EXISTS task_activity_lock (id INTEGER PRIMARY KEY);
                INSERT INTO task_activity_lock(id) VALUES (1) ON CONFLICT (id) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS task_activity; DROP TABLE IF EXISTS task_activity_lock;");

            migrationBuilder.DropTable(
                name: "agent_tokens");

            migrationBuilder.DropTable(
                name: "board_column_drop_statuses");

            migrationBuilder.DropTable(
                name: "board_column_statuses");

            migrationBuilder.DropTable(
                name: "board_status_sets");

            migrationBuilder.DropTable(
                name: "edit_locks");

            migrationBuilder.DropTable(
                name: "field_enum_values");

            migrationBuilder.DropTable(
                name: "project_members");

            migrationBuilder.DropTable(
                name: "refresh_tokens");

            migrationBuilder.DropTable(
                name: "series");

            migrationBuilder.DropTable(
                name: "status_set_statuses");

            migrationBuilder.DropTable(
                name: "task_comments");

            migrationBuilder.DropTable(
                name: "task_field_values");

            migrationBuilder.DropTable(
                name: "task_links");

            migrationBuilder.DropTable(
                name: "task_series_numbers");

            migrationBuilder.DropTable(
                name: "task_type_fields");

            migrationBuilder.DropTable(
                name: "board_columns");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "task_fields");

            migrationBuilder.DropTable(
                name: "link_types");

            migrationBuilder.DropTable(
                name: "fields");

            migrationBuilder.DropTable(
                name: "boards");

            migrationBuilder.DropTable(
                name: "tasks");

            migrationBuilder.DropTable(
                name: "field_enums");

            migrationBuilder.DropTable(
                name: "statuses");

            migrationBuilder.DropTable(
                name: "task_types");

            migrationBuilder.DropTable(
                name: "status_sets");

            migrationBuilder.DropTable(
                name: "projects");
        }
    }
}
