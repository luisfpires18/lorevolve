using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LorEvolve.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStoryStructureLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "ProjectId",
                table: "ProjectNodes",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.AddColumn<Guid>(
                name: "BeatId",
                table: "ProjectNodes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StoryId",
                table: "ProjectNodes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "ProjectId",
                table: "ProjectLevels",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.AddColumn<Guid>(
                name: "StoryId",
                table: "ProjectLevels",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectNodes_BeatId",
                table: "ProjectNodes",
                column: "BeatId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectNodes_StoryId_BeatId_ParentId_SortOrder",
                table: "ProjectNodes",
                columns: new[] { "StoryId", "BeatId", "ParentId", "SortOrder" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProjectNodes_Owner",
                table: "ProjectNodes",
                sql: "(\"ProjectId\" IS NOT NULL AND \"StoryId\" IS NULL AND \"BeatId\" IS NULL) OR (\"ProjectId\" IS NULL AND \"StoryId\" IS NOT NULL AND \"BeatId\" IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectLevels_StoryId_Key",
                table: "ProjectLevels",
                columns: new[] { "StoryId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectLevels_StoryId_SortOrder",
                table: "ProjectLevels",
                columns: new[] { "StoryId", "SortOrder" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProjectLevels_Owner",
                table: "ProjectLevels",
                sql: "(\"ProjectId\" IS NULL) <> (\"StoryId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectLevels_Stories_StoryId",
                table: "ProjectLevels",
                column: "StoryId",
                principalTable: "Stories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectNodes_SceneBeats_BeatId",
                table: "ProjectNodes",
                column: "BeatId",
                principalTable: "SceneBeats",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectNodes_Stories_StoryId",
                table: "ProjectNodes",
                column: "StoryId",
                principalTable: "Stories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Story-owned rows (#616) have no project to keep them under once ProjectId is required again. They are
            // removed first; every project row survives the rebuild below.
            migrationBuilder.Sql("DELETE FROM \"ProjectNodes\" WHERE \"ProjectId\" IS NULL;");
            migrationBuilder.Sql("DELETE FROM \"ProjectLevels\" WHERE \"ProjectId\" IS NULL;");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectLevels_Stories_StoryId",
                table: "ProjectLevels");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectNodes_SceneBeats_BeatId",
                table: "ProjectNodes");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectNodes_Stories_StoryId",
                table: "ProjectNodes");

            migrationBuilder.DropIndex(
                name: "IX_ProjectNodes_BeatId",
                table: "ProjectNodes");

            migrationBuilder.DropIndex(
                name: "IX_ProjectNodes_StoryId_BeatId_ParentId_SortOrder",
                table: "ProjectNodes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProjectNodes_Owner",
                table: "ProjectNodes");

            migrationBuilder.DropIndex(
                name: "IX_ProjectLevels_StoryId_Key",
                table: "ProjectLevels");

            migrationBuilder.DropIndex(
                name: "IX_ProjectLevels_StoryId_SortOrder",
                table: "ProjectLevels");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProjectLevels_Owner",
                table: "ProjectLevels");

            migrationBuilder.DropColumn(
                name: "BeatId",
                table: "ProjectNodes");

            migrationBuilder.DropColumn(
                name: "StoryId",
                table: "ProjectNodes");

            migrationBuilder.DropColumn(
                name: "StoryId",
                table: "ProjectLevels");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProjectId",
                table: "ProjectNodes",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "ProjectId",
                table: "ProjectLevels",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}
