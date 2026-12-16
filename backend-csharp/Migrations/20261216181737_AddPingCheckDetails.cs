using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PulseGuard.Migrations
{
    /// <inheritdoc />
    public partial class AddPingCheckDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CertificateExpiresAt",
                table: "PingLogs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DnsMs",
                table: "PingLogs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IcmpReachable",
                table: "PingLogs",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CertificateExpiresAt",
                table: "PingLogs");

            migrationBuilder.DropColumn(
                name: "DnsMs",
                table: "PingLogs");

            migrationBuilder.DropColumn(
                name: "IcmpReachable",
                table: "PingLogs");
        }
    }
}
