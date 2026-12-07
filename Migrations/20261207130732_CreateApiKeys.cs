using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHUB.Migrations
{
    /// <inheritdoc />
    public partial class CreateApiKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiKeys",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    app = table.Column<string>(type: "TEXT", nullable: false),
                    key_hash = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiKeys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ApiKeyPermissions",
                columns: table => new
                {
                    id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    api_key_id = table.Column<int>(type: "INTEGER", nullable: false),
                    resource = table.Column<string>(type: "TEXT", nullable: false),
                    method = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiKeyPermissions", x => x.id);
                    table.ForeignKey(
                        name: "FK_ApiKeyPermissions_ApiKeys_api_key_id",
                        column: x => x.api_key_id,
                        principalTable: "ApiKeys",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeyPermissions_api_key_id_resource_method",
                table: "ApiKeyPermissions",
                columns: new[] { "api_key_id", "resource", "method" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_key_hash",
                table: "ApiKeys",
                column: "key_hash",
                unique: true);

            // The six apps of the legacy API (legacy/data/user.json). Only the SHA-256 hash of
            // each key is stored, so the keys the apps already use keep working.
            (string App, string KeyHash, string Rights)[] apps =
            [
            ("analytics_dashboard", "669b8766d96afed78300187e89e2035281521e821f32031faf2bf79f96f33df9",
                "warehouses:get;locations:get;transfers:get;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get;clients:get;shipments:get;inventories:get"),
            ("smartglass_reader", "9967325bf2d4bf2ae7051131d76fe8f96f6d3f1298bea76b7c6789335bc9fb12",
                "warehouses:get;locations:get;transfers:get,put;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get;clients:get;shipments:get;inventories:get,put"),
            ("order_picker", "c33aba3ad0ba9e81d07ed6fa103fd1f4ea939e86212121988ca6ec48ed9b5c3f",
                "warehouses:get;locations:get;transfers:get,put;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get,put;clients:get;shipments:get;inventories:get,put"),
            ("receiving_station", "73d0e2c55f8411524eb2b5d4fbbecd853fd5c302e4d5ac0c0a88b5a36913a989",
                "warehouses:get;locations:get;transfers:get,post,put;items:get,post,put;item_lines:get,post,put;item_groups:get,post,put;item_types:get,post,put;suppliers:get,post,put;orders:get,post,put;clients:get;shipments:get,post,put;inventories:get,post,put"),
            ("shipping_station", "7d272184c40cf74cba614b11ce8414151f3dfc90164c55b833ddbb7cb8c37a27",
                "warehouses:get;locations:get;transfers:get,post,put;items:get;item_lines:get;item_groups:get;item_types:get;suppliers:get;orders:get,put;clients:get,post,put;shipments:get,post,put;inventories:get,put"),
            ("facility_management", "6327f8f042473dfe41f982647344e31a9a1d5ca2a27c40f8f93e82db62561d2a",
                "warehouses:get,post,put,delete;locations:get,post,put,delete;transfers:get;items:get;item_lines:get,post,put,delete;item_groups:get,post,put,delete;item_types:get,post,put,delete;suppliers:get,post,put,delete;orders:get;clients:get,post,put,delete;shipments:get;inventories:get"),
            ];

            for (int index = 0; index < apps.Length; index++)
            {
                int id = index + 1;
                migrationBuilder.InsertData("ApiKeys", ["id", "app", "key_hash"], [id, apps[index].App, apps[index].KeyHash]);

                // "orders:get,put;clients:get" -> one row per resource and method.
                foreach (string right in apps[index].Rights.Split(';'))
                {
                    string[] parts = right.Split(':');
                    foreach (string method in parts[1].Split(','))
                    {
                        migrationBuilder.InsertData(
                            "ApiKeyPermissions", ["api_key_id", "resource", "method"], [id, parts[0], method]);
                    }
                }
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApiKeyPermissions");

            migrationBuilder.DropTable(
                name: "ApiKeys");
        }
    }
}
