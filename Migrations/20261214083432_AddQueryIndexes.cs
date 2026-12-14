using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CargoHUB.Migrations
{
    /// <inheritdoc />
    public partial class AddQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_TransferItems_item_id",
                table: "TransferItems",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "IX_Shipments_order_id",
                table: "Shipments",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "IX_ShipmentItems_item_id",
                table: "ShipmentItems",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_bill_to_client_id",
                table: "Orders",
                column: "bill_to_client_id");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_client_id",
                table: "Orders",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_ship_to_client_id",
                table: "Orders",
                column: "ship_to_client_id");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_warehouse_id",
                table: "Orders",
                column: "warehouse_id");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_item_id",
                table: "OrderItems",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "IX_Items_item_type_id",
                table: "Items",
                column: "item_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_Items_supplier_id",
                table: "Items",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "IX_Inventories_LocationId",
                table: "Inventories",
                column: "LocationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TransferItems_item_id",
                table: "TransferItems");

            migrationBuilder.DropIndex(
                name: "IX_Shipments_order_id",
                table: "Shipments");

            migrationBuilder.DropIndex(
                name: "IX_ShipmentItems_item_id",
                table: "ShipmentItems");

            migrationBuilder.DropIndex(
                name: "IX_Orders_bill_to_client_id",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_client_id",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_ship_to_client_id",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_warehouse_id",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_item_id",
                table: "OrderItems");

            migrationBuilder.DropIndex(
                name: "IX_Items_item_type_id",
                table: "Items");

            migrationBuilder.DropIndex(
                name: "IX_Items_supplier_id",
                table: "Items");

            migrationBuilder.DropIndex(
                name: "IX_Inventories_LocationId",
                table: "Inventories");
        }
    }
}
