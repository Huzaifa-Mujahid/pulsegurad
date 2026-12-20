using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PulseGuard.Migrations
{
    /// <inheritdoc />
    public partial class RemoveAlertWebhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiscordWebhookUrl",
                table: "AlertSettings");

            migrationBuilder.DropColumn(
                name: "SlackWebhookUrl",
                table: "AlertSettings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DiscordWebhookUrl",
                table: "AlertSettings",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SlackWebhookUrl",
                table: "AlertSettings",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);
        }
    }
}
