using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PubNet.Database.Migrations
{
    /// <inheritdoc />
    public partial class EnableLocalPatchesForUpstreamPackages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LocalPatchPackages",
                columns: table => new
                {
                    Name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalPatchPackages", x => x.Name);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocalPatchPackages");
        }
    }
}
