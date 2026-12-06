using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bss.Dal.Migrations.Migrations.Core
{
    /// <inheritdoc />
    public partial class AddCombineDay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CombineDayRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Zip = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    PreferredDays = table.Column<string>(type: "jsonb", nullable: false),
                    Phone = table.Column<string>(type: "character varying(21)", maxLength: 21, nullable: false),
                    ContactedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    StaffNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CombineDayRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CombineDayTickets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    AthleteId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ScheduledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    StartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    TimeZoneId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    PlaceName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    PlaceAddress = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ReminderSentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResultsEnteredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ParentReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ConfirmedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ResultsEnteredBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CancelledBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CombineDayTickets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CombineDayTickets_Athletes_AthleteId",
                        column: x => x.AthleteId,
                        principalTable: "Athletes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_CombineDayTickets_CombineDayRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "CombineDayRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CombineDayRequests_ParentUserId",
                table: "CombineDayRequests",
                column: "ParentUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CombineDayTickets_AthleteId",
                table: "CombineDayTickets",
                column: "AthleteId");

            migrationBuilder.CreateIndex(
                name: "IX_CombineDayTickets_AthleteId_Open",
                table: "CombineDayTickets",
                column: "AthleteId",
                unique: true,
                filter: "\"AthleteId\" IS NOT NULL AND \"Status\" IN ('Requested', 'RescheduleRequested', 'Confirmed')");

            migrationBuilder.CreateIndex(
                name: "IX_CombineDayTickets_RequestId",
                table: "CombineDayTickets",
                column: "RequestId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CombineDayTickets");

            migrationBuilder.DropTable(
                name: "CombineDayRequests");
        }
    }
}
