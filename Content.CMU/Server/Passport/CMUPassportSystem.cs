using System.Linq;
using System.Text;
using Content.Server.Hands.Systems;
using Content.Shared.Clock;
using Content.Shared.CMU14.Passport;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared._RMC14.Synth;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Passport;

/// <summary>
/// Issues each spawning character the passport of their origin, with a data page filled in from their character: name, nationality, place of birth, sex, height, weight, issue date,
/// passport number and the machine-readable lines.
/// </summary>
public sealed class CMUPassportSystem : EntitySystem
{
    private static readonly string[] PocketSlots = ["pocket1", "pocket2"];

    [Dependency] private HandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedStorageSystem _storage = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUPassportComponent, ExaminedEvent>(OnExamined);
    }

    private void OnExamined(Entity<CMUPassportComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || string.IsNullOrEmpty(ent.Comp.Holder))
            return;

        args.PushMarkup(Loc.GetString("cmu-passport-examine",
            ("holder", ent.Comp.Holder),
            ("number", ent.Comp.Number),
            ("state", Loc.GetString(ent.Comp.IssuingState))));
    }

    /// <summary>The passport for this character's origin, or null if their origin issues none.</summary>
    public EntProtoId? GetPassportFor(HumanoidCharacterProfile profile)
    {
        if (profile.Origin is not { } originId || !_prototypes.TryIndex(originId, out var origin))
            return null;

        return origin.Passport;
    }

    /// <summary>
    /// Whether someone in this job carries a passport. Synthetics are property, not citizens; GOVFOR and OPFOR serve
    /// on military papers instead.
    /// </summary>
    public bool CarriesPassport(EntityUid mob, JobPrototype? job)
    {
        if (!HasComp<HumanoidProfileComponent>(mob) || HasComp<SynthComponent>(mob))
            return false;

        return job is not ({ IsSynthetic: true } or { RoundSide: RoundJobSide.Govfor or RoundJobSide.Opfor });
    }

    /// <summary>Spawns the character's passport, fills it in, and puts it in a pocket, their bag or their hands.</summary>
    public EntityUid? GivePassport(EntityUid mob, HumanoidCharacterProfile profile, JobPrototype? job = null)
    {
        if (!CarriesPassport(mob, job))
            return null;

        if (GetPassportFor(profile) is not { } proto)
            return null;

        var passport = Spawn(proto, Transform(mob).Coordinates);
        if (TryComp(passport, out CMUPassportComponent? comp))
            FillIn((passport, comp), profile);

        Stow(mob, passport);
        return passport;
    }

    private void Stow(EntityUid mob, EntityUid item)
    {
        foreach (var slot in PocketSlots)
        {
            if (_inventory.TryGetSlotEntity(mob, slot, out _))
                continue;

            if (_inventory.TryEquip(mob, item, slot, silent: true, force: true))
                return;
        }

        if (_inventory.TryGetSlotEntity(mob, "back", out var back) &&
            TryComp(back, out StorageComponent? storage) &&
            _storage.Insert(back.Value, item, out _, storageComp: storage, playSound: false))
        {
            return;
        }

        _hands.PickupOrDrop(mob, item, checkActionBlocker: false, animate: false);
    }

    private void FillIn(Entity<CMUPassportComponent> passport, HumanoidCharacterProfile profile)
    {
        var comp = passport.Comp;
        var today = GetWorldDate();

        SplitName(profile.Name, out var surname, out var given);

        // Issued some time in the last few years, but never further back than they've been alive.
        var maxDaysAgo = Math.Clamp(365 * Math.Min(comp.ValidYears, Math.Max(profile.Age, 1)), 31, int.MaxValue);
        var issued = today.AddDays(-_random.Next(30, maxDaysAgo));

        var number = $"{comp.Code[0]}{_random.Next(10000000, 100000000)}";
        var sex = profile.Sex switch
        {
            Sex.Male => "M",
            Sex.Female => "F",
            _ => "X",
        };

        var placeOfBirth = profile.Origin is { } originId && _prototypes.TryIndex(originId, out var origin)
            ? Loc.GetString(origin.Name)
            : Loc.GetString("cmu-passport-unknown");

        var height = string.IsNullOrWhiteSpace(profile.Height) ? Loc.GetString("cmu-passport-unknown") : profile.Height;
        var weight = Loc.GetString("cmu-passport-weight", ("weight", profile.Weight));

        comp.Holder = profile.Name;
        comp.Number = number;
        comp.Surname = surname.ToUpperInvariant();
        comp.GivenNames = given.ToUpperInvariant();
        comp.SexCode = sex;
        comp.PlaceOfBirth = placeOfBirth.ToUpperInvariant();
        comp.Height = height;
        comp.Weight = weight;
        comp.IssueDate = FormatDate(issued);
        comp.Mrz1 = MrzLine1(comp, surname, given);
        comp.Mrz2 = MrzLine2(comp, number, sex);

        // The photo: them as they are now, at round start.
        comp.PortraitSpecies = profile.Species;
        comp.PortraitSex = profile.Sex;
        comp.PortraitGender = profile.Gender;
        comp.PortraitAppearance = profile.Appearance;
        Dirty(passport);
    }

    private DateTime GetWorldDate()
    {
        // The same in-world date the calendars show.
        return EntityQuery<GlobalTimeManagerComponent>().FirstOrDefault()?.DateOffset ?? DateTime.Today.AddYears(215);
    }

    private static string FormatDate(DateTime date) => date.ToString("dd MMM yyyy").ToUpperInvariant();

    private static void SplitName(string name, out string surname, out string given)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
        {
            surname = name.Trim();
            given = string.Empty;
            return;
        }

        surname = parts[^1];
        given = string.Join(' ', parts[..^1]);
    }

    // Machine-readable zone, after the real two-line, 44-character passport format.
    private static string MrzLine1(CMUPassportComponent comp, string surname, string given)
    {
        var line = $"{comp.DocumentType}<{comp.Code}{MrzText(surname)}<<{MrzText(given)}";
        return Pad(line);
    }

    // The birth and expiry date fields are left blank ('<'), as these passports print neither.
    private static string MrzLine2(CMUPassportComponent comp, string number, string sex)
    {
        var doc = number.PadRight(9, '<')[..9];
        var mrzSex = sex == "X" ? "<" : sex;
        var line = $"{doc}{CheckDigit(doc)}{comp.Code}<<<<<<<{mrzSex}<<<<<<<";
        return Pad(line);
    }

    private static string MrzText(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.ToUpperInvariant())
        {
            builder.Append(c is >= 'A' and <= 'Z' or >= '0' and <= '9' ? c : '<');
        }

        return builder.ToString();
    }

    private static string Pad(string line)
    {
        return line.Length > 44 ? line[..44] : line.PadRight(44, '<');
    }

    private static int CheckDigit(string field)
    {
        int[] weights = [7, 3, 1];
        var sum = 0;
        for (var i = 0; i < field.Length; i++)
        {
            var c = field[i];
            var value = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'Z' => c - 'A' + 10,
                _ => 0,
            };
            sum += value * weights[i % 3];
        }

        return sum % 10;
    }
}
