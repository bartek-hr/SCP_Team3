using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHUB.Migrations
{
    /// <inheritdoc />
    public partial class CreateUsersAndRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Roles",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    name = table.Column<string>(type: "TEXT", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Roles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    username = table.Column<string>(type: "TEXT", nullable: false),
                    display_name = table.Column<string>(type: "TEXT", nullable: false),
                    email = table.Column<string>(type: "TEXT", nullable: true),
                    api_key_hash = table.Column<string>(type: "TEXT", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "RolePermissions",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    role_id = table.Column<int>(type: "INTEGER", nullable: false),
                    resource = table.Column<string>(type: "TEXT", nullable: false),
                    method = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RolePermissions", x => x.id);
                    table.ForeignKey(
                        name: "FK_RolePermissions_Roles_role_id",
                        column: x => x.role_id,
                        principalTable: "Roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserRoles",
                columns: table => new
                {
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    role_id = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserRoles", x => new { x.user_id, x.role_id });
                    table.ForeignKey(
                        name: "FK_UserRoles_Roles_role_id",
                        column: x => x.role_id,
                        principalTable: "Roles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserRoles_Users_user_id",
                        column: x => x.user_id,
                        principalTable: "Users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RolePermissions_role_id_resource_method",
                table: "RolePermissions",
                columns: new[] { "role_id", "resource", "method" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Roles_name",
                table: "Roles",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserRoles_role_id",
                table: "UserRoles",
                column: "role_id");

            migrationBuilder.CreateIndex(
                name: "IX_Users_api_key_hash",
                table: "Users",
                column: "api_key_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_username",
                table: "Users",
                column: "username",
                unique: true);

            // Starting roles for the V2 user management. The first six follow the user types behind
            // the legacy apps (docs/requirements-legacy) and copy their rights from CreateApiKeys;
            // user_admin may manage users and roles. Roles are data, so they can be changed later
            // through /api/v2/roles without a new migration.
            DateTime seededAt = new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            (string Name, string Description, string Rights)[] roles =
            [
            ("facility_manager", "Manages warehouses, locations, the item classification, suppliers and clients (legacy app facility_management).",
                "warehouses:get,post,put,delete;locations:get,post,put,delete;transfers:get;items:get;item_lines:get,post,put,delete;item_groups:get,post,put,delete;item_types:get,post,put,delete;suppliers:get,post,put,delete;orders:get;clients:get,post,put,delete;shipments:get;inventories:get"),
            ("receiving_clerk", "Registers incoming goods, new items and stock (legacy app receiving_station).",
                "warehouses:get;locations:get;transfers:get,post,put;items:get,post,put;item_lines:get,post,put;item_groups:get,post,put;item_types:get,post,put;suppliers:get,post,put;orders:get,post,put;clients:get;shipments:get,post,put;inventories:get,post,put"),
            ("shipping_clerk", "Creates shipments for orders and maintains delivery addresses (legacy app shipping_station).",
                "warehouses:get;locations:get;transfers:get,post,put;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get,put;clients:get,post,put;shipments:get,post,put;inventories:get,put"),
            ("order_picker", "Picks order lines and moves stock between locations with a handheld scanner (legacy app order_picker).",
                "warehouses:get;locations:get;transfers:get,put;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get,put;clients:get;shipments:get;inventories:get,put"),
            ("warehouse_operator", "Scans locations and items, corrects stock and carries out transfers with smart glasses (legacy app smartglass_reader).",
                "warehouses:get;locations:get;transfers:get,put;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get;clients:get;shipments:get;inventories:get,put"),
            ("analyst", "Reads all data for reports and planning (legacy app analytics_dashboard).",
                "warehouses:get;locations:get;transfers:get;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get;clients:get;shipments:get;inventories:get"),
            ("user_admin", "Manages users and roles.",
                "users:get,post,put,delete;roles:get,post,put,delete"),
            ];

            for (int index = 0; index < roles.Length; index++)
            {
                int id = index + 1;
                migrationBuilder.InsertData(
                    "Roles",
                    ["id", "name", "description", "created_at", "updated_at"],
                    [id, roles[index].Name, roles[index].Description, seededAt, seededAt]);

                // "orders:get,put;clients:get" -> one row per resource and method.
                foreach (string right in roles[index].Rights.Split(';'))
                {
                    string[] parts = right.Split(':');
                    foreach (string method in parts[1].Split(','))
                    {
                        migrationBuilder.InsertData(
                            "RolePermissions", ["role_id", "resource", "method"], [id, parts[0], method]);
                    }
                }
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RolePermissions");

            migrationBuilder.DropTable(
                name: "UserRoles");

            migrationBuilder.DropTable(
                name: "Roles");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
