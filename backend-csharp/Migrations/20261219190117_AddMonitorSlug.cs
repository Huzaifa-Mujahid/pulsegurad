using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PulseGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddMonitorSlug : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Monitors",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Monitors_Slug",
                table: "Monitors",
                column: "Slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Monitors_Slug",
                table: "Monitors");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Monitors");
        }
    }
}
