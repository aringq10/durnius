using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Durnius.Web.Migrations
{
    /// <inheritdoc />
    public partial class AddSkins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CurrentSkinId",
                table: "Users",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Skins",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Price = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Skins", x => x.Id);
                    table.CheckConstraint("CK_Skins_Price", "\"Price\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "UserSkins",
                columns: table => new
                {
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    SkinId = table.Column<int>(type: "integer", nullable: false),
                    BoughtTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserSkins", x => new { x.UserId, x.SkinId });
                    table.ForeignKey(
                        name: "FK_UserSkins_Skins_SkinId",
                        column: x => x.SkinId,
                        principalTable: "Skins",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UserSkins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_CurrentSkinId",
                table: "Users",
                column: "CurrentSkinId");

            migrationBuilder.CreateIndex(
                name: "IX_UserSkins_SkinId",
                table: "UserSkins",
                column: "SkinId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Skins_CurrentSkinId",
                table: "Users",
                column: "CurrentSkinId",
                principalTable: "Skins",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Skins_CurrentSkinId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "UserSkins");

            migrationBuilder.DropTable(
                name: "Skins");

            migrationBuilder.DropIndex(
                name: "IX_Users_CurrentSkinId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CurrentSkinId",
                table: "Users");
        }
    }
}
