using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MovieWeb.Migrations
{
    /// <inheritdoc />
    public partial class AddMovieSeoContent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DescriptionVi",
                table: "Movies",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoIntro",
                table: "Movies",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeoIntroStatus",
                table: "Movies",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SeoIntroUpdatedAt",
                table: "Movies",
                type: "timestamp without time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DescriptionVi",
                table: "Movies");

            migrationBuilder.DropColumn(
                name: "SeoIntro",
                table: "Movies");

            migrationBuilder.DropColumn(
                name: "SeoIntroStatus",
                table: "Movies");

            migrationBuilder.DropColumn(
                name: "SeoIntroUpdatedAt",
                table: "Movies");
        }
    }
}
