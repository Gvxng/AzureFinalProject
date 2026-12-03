using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace CampusResourceBooking.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddResourceCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Resources",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CategoryId = table.Column<int>(type: "int", nullable: false),
                    IsRetired = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Resources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Resources_ResourceCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "ResourceCategories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Resources",
                columns: new[] { "Id", "CategoryId", "Description", "IsRetired", "Name" },
                values: new object[,]
                {
                    { 1, 1, "Seats 30 with a whiteboard and a ceiling projector.", false, "Classroom A-101" },
                    { 2, 1, "Seats 30 with a whiteboard.", false, "Classroom A-102" },
                    { 3, 1, "Seats 40 in tiered rows.", false, "Classroom A-201" },
                    { 4, 1, "Seats 40 with movable tables.", false, "Classroom A-202" },
                    { 5, 1, "Seats 25 with a smart board.", false, "Classroom B-101" },
                    { 6, 1, "Seats 25 with a smart board.", false, "Classroom B-102" },
                    { 7, 1, "Seats 50 with a lecture podium.", false, "Classroom B-201" },
                    { 8, 1, "Seats 50 with a lecture podium.", false, "Classroom B-202" },
                    { 9, 2, "Seats four.", false, "Study Room 1" },
                    { 10, 2, "Seats four.", false, "Study Room 2" },
                    { 11, 2, "Seats six with a wall screen.", false, "Study Room 3" },
                    { 12, 2, "Seats eight with a wall screen.", false, "Study Room 4" },
                    { 13, 3, "24 Windows workstations.", false, "Computer Lab C-110" },
                    { 14, 3, "16 workstations with switching and routing equipment.", false, "Network Lab C-120" },
                    { 15, 4, "Portable HD projector with HDMI.", false, "Projector P-01" },
                    { 16, 4, "Portable HD projector with HDMI.", false, "Projector P-02" },
                    { 17, 4, "Portable 4K projector with HDMI and USB-C.", false, "Projector P-03" },
                    { 18, 4, "Short-throw projector for small rooms.", false, "Projector P-04" },
                    { 19, 5, "Camera, tripod, and wireless microphone.", false, "Audiovisual Kit AV-01" },
                    { 20, 5, "Portable speaker, mixer, and two microphones.", false, "Audiovisual Kit AV-02" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Resources_CategoryId",
                table: "Resources",
                column: "CategoryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Resources");
        }
    }
}
