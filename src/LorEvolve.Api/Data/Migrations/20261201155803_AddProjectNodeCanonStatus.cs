using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LorEvolve.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectNodeCanonStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CanonStatus",
                table: "ProjectNodes",
                type: "INTEGER",
                nullable: false,
                // Existing nodes are Draft (CanonStatus.Draft = 1, #598); the model keeps no default of its own.
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CanonStatus",
                table: "ProjectNodes");
        }
    }
}
