using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SwapIt.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderVerificationCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VerificationCode",
                table: "Orders",
                type: "nvarchar(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE Orders SET VerificationCode = RIGHT('000000' + CONVERT(varchar(6), ABS(CONVERT(bigint, CHECKSUM(NEWID()))) % 1000000), 6)");

            migrationBuilder.AlterColumn<string>(
                name: "VerificationCode",
                table: "Orders",
                type: "nvarchar(6)",
                maxLength: 6,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(6)",
                oldMaxLength: 6,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VerificationCode",
                table: "Orders");
        }
    }
}
