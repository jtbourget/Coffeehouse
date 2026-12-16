using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coffeehouse.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBallotSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Referendums",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceUrl",
                table: "Referendums",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "Elections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OcdId",
                table: "Elections",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Contests",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Source",
                table: "Referendums");

            migrationBuilder.DropColumn(
                name: "SourceUrl",
                table: "Referendums");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "OcdId",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Contests");
        }
    }
}
