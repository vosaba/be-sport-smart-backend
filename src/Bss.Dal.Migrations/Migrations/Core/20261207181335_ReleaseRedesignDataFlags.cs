using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bss.Dal.Migrations.Migrations.Core
{
    /// <inheritdoc />
    public partial class ReleaseRedesignDataFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Release of the redesign: the data the new features need (release checklist, 2026-12-07).
            // Combine Day: the three timed events are measured by a coach (MeasureAvailability.Facility = 8);
            // without this, staffSaveCombineDayResults refuses every result as NotFacility.
            migrationBuilder.Sql(
                "UPDATE \"Measures\" SET \"Availability\" = 8 " +
                "WHERE \"Name\" IN ('shuttle_run', 'throw', 'kick') AND \"Availability\" = 1;");

            // Guest card: projected height at 18 for guests (ComputationAvailability.NoRestriction = 1, was User = 2).
            // BMI and BMI at 18 stay User.
            migrationBuilder.Sql(
                "UPDATE \"Computations\" SET \"Availability\" = 1 " +
                "WHERE \"Name\" = 'height_at_18' AND \"Availability\" = 2;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE \"Computations\" SET \"Availability\" = 2 " +
                "WHERE \"Name\" = 'height_at_18' AND \"Availability\" = 1;");
            migrationBuilder.Sql(
                "UPDATE \"Measures\" SET \"Availability\" = 1 " +
                "WHERE \"Name\" IN ('shuttle_run', 'throw', 'kick') AND \"Availability\" = 8;");
        }
    }
}
