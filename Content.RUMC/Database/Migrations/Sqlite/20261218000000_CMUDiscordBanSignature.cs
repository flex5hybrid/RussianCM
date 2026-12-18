using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Content.Server.Database.Migrations.Sqlite;

// CMU14: existing bans and bans issued in game have no manual signature.
[DbContext(typeof(SqliteServerDbContext))]
[Migration("20261218000000_CMUDiscordBanSignature")]
public sealed class CMUDiscordBanSignature : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "cmu_admin_nickname", table: "ban", type: "TEXT", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "cmu_admin_nickname", table: "ban");
}
