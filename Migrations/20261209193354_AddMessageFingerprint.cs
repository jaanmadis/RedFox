using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RedFox.Migrations
{
    /// <inheritdoc />
    public partial class AddMessageFingerprint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Fingerprint",
                table: "Messages",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            // Freeze the v1 canonical bytes here: UTF-8 lengths/int64 time are big-endian.
            // Fail rather than round legacy timestamps or silently delete duplicate rows.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM "Messages"
                    WHERE NOT isfinite("Timestamp") OR "Timestamp" <> date_trunc('milliseconds', "Timestamp")) THEN
                    RAISE EXCEPTION 'Cannot fingerprint messages with non-finite or sub-millisecond timestamps; review existing data.';
                  END IF;
                END $$;
                UPDATE "Messages" SET "Fingerprint" = encode(sha256(
                  int4send(octet_length(convert_to("SenderName", 'UTF8'))) || convert_to("SenderName", 'UTF8') ||
                  int8send((extract(epoch FROM "Timestamp") * 1000)::bigint) ||
                  int4send(octet_length(convert_to("Text", 'UTF8'))) || convert_to("Text", 'UTF8')
                ), 'hex');
                DO $$ BEGIN
                  IF EXISTS (SELECT 1 FROM "Messages" GROUP BY "Fingerprint" HAVING count(*) > 1) THEN
                    RAISE EXCEPTION 'Duplicate legacy messages found. Review and resolve duplicates before retrying this migration. No rows were deleted.';
                  END IF;
                END $$;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "Fingerprint", table: "Messages", type: "character varying(64)",
                maxLength: 64, nullable: false, oldClrType: typeof(string),
                oldType: "character varying(64)", oldMaxLength: 64, oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Messages_Fingerprint",
                table: "Messages",
                column: "Fingerprint",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Messages_Fingerprint",
                table: "Messages");

            migrationBuilder.DropColumn(
                name: "Fingerprint",
                table: "Messages");
        }
    }
}

