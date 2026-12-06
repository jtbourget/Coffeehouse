using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coffeehouse.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCandidateVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "VerificationEmail",
                table: "CandidateProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationFilingId",
                table: "CandidateProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationNotes",
                table: "CandidateProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerificationRequestedAt",
                table: "CandidateProfiles",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationStatus",
                table: "CandidateProfiles",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "VerifiedAt",
                table: "CandidateProfiles",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerifiedBy",
                table: "CandidateProfiles",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VerificationEmail",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "VerificationFilingId",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "VerificationNotes",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "VerificationRequestedAt",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "VerificationStatus",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "CandidateProfiles");

            migrationBuilder.DropColumn(
                name: "VerifiedBy",
                table: "CandidateProfiles");
        }
    }
}
