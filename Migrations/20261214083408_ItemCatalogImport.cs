using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHUB.Migrations
{
    /// <inheritdoc />
    public partial class ItemCatalogImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // CreateItems only made the tables, so stock, orders, shipments and transfers
            // referred to items that did not exist. Lines and groups go first: Items has
            // foreign keys to both.
            LegacyJsonImport.Import(migrationBuilder, "ItemLines", "item_line");
            LegacyJsonImport.Import(migrationBuilder, "ItemGroups", "item_group");
            LegacyJsonImport.Import(migrationBuilder, "Items", "item");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM Items; DELETE FROM ItemLines; DELETE FROM ItemGroups;");
        }
    }
}
