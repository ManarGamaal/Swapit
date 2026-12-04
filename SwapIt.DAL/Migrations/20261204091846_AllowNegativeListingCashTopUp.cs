using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SwapIt.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AllowNegativeListingCashTopUp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Listing_CashTopUp",
                table: "Listings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Listing_CashTopUp",
                table: "Listings",
                sql: "\"CashTopUp\" >= 0");
        }
    }
}
