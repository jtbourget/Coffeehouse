using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coffeehouse.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddFavoriteCandidateUsername : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FavoriteCandidates_ContestId",
                table: "FavoriteCandidates");

            migrationBuilder.AddColumn<string>(
                name: "Username",
                table: "FavoriteCandidates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteCandidates_ContestId",
                table: "FavoriteCandidates",
                column: "ContestId");

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteCandidates_Username_ContestId",
                table: "FavoriteCandidates",
                columns: new[] { "Username", "ContestId" },
                unique: true,
                filter: "[Username] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FavoriteCandidates_ContestId",
                table: "FavoriteCandidates");

            migrationBuilder.DropIndex(
                name: "IX_FavoriteCandidates_Username_ContestId",
                table: "FavoriteCandidates");

            migrationBuilder.DropColumn(
                name: "Username",
                table: "FavoriteCandidates");

            migrationBuilder.CreateIndex(
                name: "IX_FavoriteCandidates_ContestId",
                table: "FavoriteCandidates",
                column: "ContestId",
                unique: true);
        }
    }
}
