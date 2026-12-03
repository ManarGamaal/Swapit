using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SwapIt.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleOrderPartyConfirmations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "BuyerReceiptConfirmedAt",
                table: "Orders",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SellerPaymentConfirmedAt",
                table: "Orders",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BuyerReceiptConfirmedAt",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "SellerPaymentConfirmedAt",
                table: "Orders");
        }
    }
}
