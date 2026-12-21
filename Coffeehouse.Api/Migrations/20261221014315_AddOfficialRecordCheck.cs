using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coffeehouse.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddOfficialRecordCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "OfficialRecordMatched",
                table: "CandidateProfiles",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OfficialRecordSummary",
                table: "CandidateProfiles",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OfficialRecordMatched",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "OfficialRecordSummary",
                table: "CandidateProfiles");
        }
    }
}
