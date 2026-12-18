using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.CriminalRecords;
using Content.Server.Station.Systems;
using Content.Shared.CMU14.CriminalRecords;
using Content.Shared.CriminalRecords;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Preferences;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Systems;
using Content.Shared.UserInterface;

namespace Content.IntegrationTests.CMU14.CriminalRecords;

[TestFixture]
public sealed class OrbitalRecordsTabletTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase("AU14JobCivilianOrbitalArbiter")]
    [TestCase("AU14JobCivilianOrbitalLawyer")]
    public async Task StartingTabletShowsChargesAndRejectsEdits(string job)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var profile = new HumanoidCharacterProfile();
            var user = Server.System<StationSpawningSystem>().SpawnPlayerMob(map.GridCoords, job, profile, station: null);
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(user, "pocket1", out var pocket), Is.True);
            var tablet = pocket!.Value;
            var hands = Server.System<SharedHandsSystem>();
            hands.TryDrop(user);
            Assert.That(inventory.TryUnequip(user, "pocket1"), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, tablet), Is.True);

            var key = Server.System<CMUColonyRecordsSystem>().EnsureCharacterRecord("Test Suspect", 30, profile.Gender)!.Value;
            var records = Server.System<StationRecordsSystem>();
            Assert.That(records.TryGetRecord<CriminalRecord>(key, out var record), Is.True);
            record!.CMUWarrants.Add(new CMURecordWarrant { Charge = "Theft" });

            var ui = Server.System<SharedUserInterfaceSystem>();
            const CriminalRecordsConsoleKey uiKey = CriminalRecordsConsoleKey.Key;
            Assert.That(Server.System<ActivatableUISystem>().InteractUI(user, tablet), Is.True);
            ui.RaiseUiMessage(tablet, uiKey, new SelectStationRecord(key.Id) { Actor = user });
            Assert.That(ui.TryGetUiState<CriminalRecordsConsoleState>(tablet, uiKey, out var view), Is.True);
            Assert.That(view!.CriminalRecord!.CMUWarrants.Single().Charge, Is.EqualTo("Theft"));

            ui.RaiseUiMessage(tablet, uiKey, new CriminalRecordChangeStatus(SecurityStatus.Detained, null) { Actor = user });
            ui.RaiseUiMessage(tablet, uiKey, new CMURecordRevokeWarrantMsg(0) { Actor = user });
            Assert.That(record.Status, Is.EqualTo(SecurityStatus.None));
            Assert.That(record.History, Is.Empty);
            Assert.That(record.CMUWarrants.Single().Charge, Is.EqualTo("Theft"));
        });
    }
}
