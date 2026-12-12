using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubNet.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddVersionUpstreamOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UseUpstream",
                table: "PackageVersions",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UseUpstream",
                table: "PackageVersions");
        }
    }
}
