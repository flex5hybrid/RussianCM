using System.Linq;
using Content.Shared.Clock;
using Content.Shared.Examine;
using Content.Shared.GameTicking;

namespace Content.Shared._RMC14.RMCClock;

public sealed partial class RMCClockSystem : EntitySystem
{
    [Dependency] private SharedGameTicker _ticker = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RMCClockComponent, ExaminedEvent>(OnExamined);
    }

    public DateTime GetWorldTime() // RMC14
    {
        var globalTime = EntityQuery<GlobalTimeManagerComponent>().FirstOrDefault();
        var worldTime = (globalTime?.TimeOffset ?? TimeSpan.Zero) + _ticker.RoundDuration();
        return (globalTime?.DateOffset ?? DateTime.Today.AddYears(100)) + worldTime;
    }

    private void OnExamined(Entity<RMCClockComponent> ent, ref ExaminedEvent args)
    {
        var time = GetWorldTime().ToString("dd MMMM, yyyy - HH:mm");
        args.PushMarkup(Loc.GetString("rmc-clock-examine", ("device", ent.Owner), ("time", time)));
    }
}
