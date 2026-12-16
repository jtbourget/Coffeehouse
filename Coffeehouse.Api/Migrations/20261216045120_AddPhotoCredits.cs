using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coffeehouse.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPhotoCredits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PhotoCredit",
                table: "Candidates",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PhotoSourceUrl",
                table: "Candidates",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PhotoCredit",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "PhotoSourceUrl",
                table: "Candidates");
        }
    }
}
