using Content.Shared.Interaction.Components;
using Content.Shared.Verbs;

namespace Content.Shared.Interaction;

[RegisterComponent]
public sealed partial class CMUPettableComponent : Component;

public sealed partial class InteractionPopupSystem
{
    private void InitializeCMUPetting()
    {
        SubscribeLocalEvent<CMUPettableComponent, GetVerbsEvent<AlternativeVerb>>(OnPetVerbs);
    }

    private void OnPetVerbs(Entity<CMUPettableComponent> pet, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || user == pet.Owner ||
            !_mobStateSystem.IsAlive(pet.Owner) || !TryComp(pet, out InteractionPopupComponent? popup))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cmu-pet-cat"),
            Act = () => SharedInteract(pet, popup, new InteractHandEvent(user, pet), pet, user),
        });
    }
}
