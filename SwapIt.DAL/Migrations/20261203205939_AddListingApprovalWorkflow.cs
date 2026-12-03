using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SwapIt.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddListingApprovalWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovalStatus",
                table: "Listings",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.Sql("UPDATE [Listings] SET [ApprovalStatus] = N'Approved';");

            migrationBuilder.AlterColumn<string>(
                name: "ApprovalStatus",
                table: "Listings",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "Listings",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "Listings",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByAdminId",
                table: "Listings",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Listings_ApprovalStatus_Status_CreatedAt",
                table: "Listings",
                columns: new[] { "ApprovalStatus", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_ReviewedByAdminId",
                table: "Listings",
                column: "ReviewedByAdminId");

            migrationBuilder.AddForeignKey(
                name: "FK_Listings_AspNetUsers_ReviewedByAdminId",
                table: "Listings",
                column: "ReviewedByAdminId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Listings_AspNetUsers_ReviewedByAdminId",
                table: "Listings");

            migrationBuilder.DropIndex(
                name: "IX_Listings_ApprovalStatus_Status_CreatedAt",
                table: "Listings");

            migrationBuilder.DropIndex(
                name: "IX_Listings_ReviewedByAdminId",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ApprovalStatus",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ReviewedByAdminId",
                table: "Listings");
        }
    }
}
