using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Content.Server.Database.Migrations.Postgres;

// CMU14: preserve Discord pardon details after the registry has delivered the event.
[DbContext(typeof(PostgresServerDbContext))]
[Migration("20261218010000_CMUDiscordUnban")]
public sealed class CMUDiscordUnban : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "unban", "rmc_chat_bans" })
        {
            migrationBuilder.AddColumn<string>("cmu_unban_admin_nickname", table, type: "text", nullable: true);
            migrationBuilder.AddColumn<string>("cmu_unban_reason", table, type: "text", nullable: true);
        }
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "unban", "rmc_chat_bans" })
        {
            migrationBuilder.DropColumn("cmu_unban_admin_nickname", table);
            migrationBuilder.DropColumn("cmu_unban_reason", table);
        }
    }
}
