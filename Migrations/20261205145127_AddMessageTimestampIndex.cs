using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RedFox.Migrations
{
    /// <inheritdoc />
    public partial class AddMessageTimestampIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Messages_Timestamp_Id",
                table: "Messages",
                columns: new[] { "Timestamp", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Messages_Timestamp_Id",
                table: "Messages");
        }
    }
}
