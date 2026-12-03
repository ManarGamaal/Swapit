using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SwapIt.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationRecipientLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Link",
                table: "Notifications",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.Sql(
                @"UPDATE n
                  SET Link = CASE
                      WHEN o.Type = 'Swap' THEN CONCAT('/SwapOrders/Details/', CONVERT(nvarchar(36), o.Id))
                      WHEN p.Role = 'Seller' THEN CONCAT('/Sales/Details/', CONVERT(nvarchar(36), o.Id))
                      ELSE CONCAT('/Orders/Details/', CONVERT(nvarchar(36), o.Id))
                  END
                  FROM Notifications AS n
                  INNER JOIN Orders AS o ON o.Id = n.RelatedEntityId
                  INNER JOIN OrderParties AS p ON p.OrderId = o.Id AND p.UserId = n.UserId
                  WHERE n.RelatedEntityType IN ('Order', 'Sale', 'Seller', 'SwapOrder', 'Swap')
                    AND n.Type IN (
                        'OrderPlaced', 'OrderConfirmed', 'OrderShipped', 'OrderDelivered',
                        'OrderCompleted', 'OrderCancelled', 'OrderStatusChanged',
                        'ReviewReceived', 'SwapDetailsConfirmed')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Link",
                table: "Notifications");
        }
    }
}
