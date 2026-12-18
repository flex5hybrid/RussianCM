using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Content.Server.Database.Migrations.Postgres;

// CMU14: existing bans and bans issued in game have no manual signature.
[DbContext(typeof(PostgresServerDbContext))]
[Migration("20261218000000_CMUDiscordBanSignature")]
public sealed class CMUDiscordBanSignature : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "cmu_admin_nickname", table: "ban", type: "text", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "cmu_admin_nickname", table: "ban");
}
