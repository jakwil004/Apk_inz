using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Usterki.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationAccessAudits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrganizationAccessAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    PreviousIsActive = table.Column<bool>(type: "boolean", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    UnassignedTickets = table.Column<int>(type: "integer", nullable: false),
                    RevokedInvitations = table.Column<int>(type: "integer", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationAccessAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationAccessAudits_AspNetUsers_ChangedByUserId",
                        column: x => x.ChangedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrganizationAccessAudits_AspNetUsers_TargetUserId",
                        column: x => x.TargetUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrganizationAccessAudits_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationAccessAudits_ChangedByUserId",
                table: "OrganizationAccessAudits",
                column: "ChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationAccessAudits_OrganizationId_ChangedAtUtc_Id",
                table: "OrganizationAccessAudits",
                columns: new[] { "OrganizationId", "ChangedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationAccessAudits_OrganizationId_TargetUserId_Change~",
                table: "OrganizationAccessAudits",
                columns: new[] { "OrganizationId", "TargetUserId", "ChangedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationAccessAudits_TargetUserId",
                table: "OrganizationAccessAudits",
                column: "TargetUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrganizationAccessAudits");
        }
    }
}
