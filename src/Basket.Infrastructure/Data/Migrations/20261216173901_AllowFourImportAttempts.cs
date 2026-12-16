using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Basket.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowFourImportAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ImportRuns_Attempts",
                table: "ImportRuns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ImportRuns_Attempts",
                table: "ImportRuns",
                sql: "\"Attempts\" BETWEEN 0 AND 4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ImportRuns_Attempts",
                table: "ImportRuns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ImportRuns_Attempts",
                table: "ImportRuns",
                sql: "\"Attempts\" BETWEEN 0 AND 3");
        }
    }
}
