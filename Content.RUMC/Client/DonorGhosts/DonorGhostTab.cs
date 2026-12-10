using System.Linq;
using System.Numerics;
using Content.Client._RMC14.LinkAccount;
using Content.Client.Stylesheets;
using Content.Shared._RMC14.DonorCapes;
using Content.Shared._RMC14.DonorGhosts;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client._RMC14.DonorGhosts;

/// <summary>
///     Character setup tab where a sponsor picks their ghost skin. The choice is an account setting (a replicated
///     client CVar), not part of the character profile, so it applies immediately and to every character.
/// </summary>
public sealed class DonorGhostTab : BoxContainer
{
    private readonly IConfigurationManager _config;
    private readonly LinkAccountManager _linkAccount;
    private readonly SpriteSystem _sprite;
    private readonly ButtonGroup _group = new();
    private readonly Label _tierLabel = new();
    private readonly Button _noneButton;
    private readonly List<(RMCDonorGhostPrototype Ghost, Button Button)> _buttons = new();

    public DonorGhostTab(IPrototypeManager prototypes, LinkAccountManager linkAccount, SpriteSystem sprite, IConfigurationManager config)
    {
        _config = config;
        _linkAccount = linkAccount;
        _sprite = sprite;

        Orientation = LayoutOrientation.Vertical;
        HorizontalExpand = true;
        VerticalExpand = true;
        SeparationOverride = 8;

        AddChild(_tierLabel);
        var description = new RichTextLabel { HorizontalExpand = true };
        description.SetMessage(Loc.GetString("rmc-donor-ghosts-description"), defaultColor: Color.Gray);
        AddChild(description);

        var grid = new GridContainer { Columns = 4, HorizontalExpand = true };
        var scroll = new ScrollContainer { HorizontalExpand = true, VerticalExpand = true };
        scroll.AddChild(grid);
        AddChild(scroll);

        _noneButton = BuildButton(Loc.GetString("rmc-donor-ghosts-none"), null, null);
        _noneButton.OnPressed += _ => Select(string.Empty);
        grid.AddChild(_noneButton);

        var ghosts = prototypes.EnumeratePrototypes<RMCDonorGhostPrototype>()
            .OrderByDescending(g => g.Free)
            .ThenByDescending(g => g.RequiredPriority)
            .ThenBy(g => g.Number);
        foreach (var ghost in ghosts)
        {
            var button = BuildButton(
                Loc.GetString(ghost.Name),
                ghost,
                ghost.Free
                    ? Loc.GetString("rmc-donor-ghosts-free")
                    : Loc.GetString("rmc-donor-ghosts-required", ("tier", TierName(ghost.RequiredPriority))));
            button.OnPressed += _ => Select(ghost.ID);
            _buttons.Add((ghost, button));
            grid.AddChild(button);
        }
    }

    // The lobby orphans the profile editor instead of disposing it, so follow the tree for the subscription.
    protected override void EnteredTree()
    {
        base.EnteredTree();
        _linkAccount.Updated += Refresh;
        _config.OnValueChanged(RMCDonorGhostCVars.Enabled, OnEnabledChanged, true);
        Refresh();
    }

    protected override void ExitedTree()
    {
        _linkAccount.Updated -= Refresh;
        _config.UnsubValueChanged(RMCDonorGhostCVars.Enabled, OnEnabledChanged);
        base.ExitedTree();
    }

    // The server can turn sponsor ghosts off; then the tab disappears and everyone keeps the regular ghost.
    private void OnEnabledChanged(bool enabled)
    {
        TabContainer.SetTabVisible(this, enabled);
    }

    private void Select(string id)
    {
        _config.SetCVar(RMCDonorGhostCVars.GhostSkin, id);
        _config.SaveToFile();
        Refresh();
    }

    private Button BuildButton(string label, RMCDonorGhostPrototype? ghost, string? subtitle)
    {
        var button = new Button
        {
            MinSize = new Vector2(160, 170),
            MaxSize = new Vector2(160, 170),
            ToggleMode = true,
            Group = _group,
            ToolTip = label,
            StyleClasses = { StyleClass.ButtonSquare },
        };

        var box = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center,
            SeparationOverride = 2,
        };

        var icon = new TextureRect
        {
            MinSize = new Vector2(112, 112),
            MaxSize = new Vector2(112, 112),
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            HorizontalAlignment = HAlignment.Center,
        };
        if (ghost != null)
            icon.Texture = _sprite.Frame0(ghost.Icon);
        box.AddChild(icon);

        box.AddChild(new Label { Text = label, Align = Label.AlignMode.Center, ClipText = true });
        if (subtitle != null)
        {
            box.AddChild(new Label
            {
                Text = subtitle,
                Align = Label.AlignMode.Center,
                ClipText = true,
                FontColorOverride = Color.Gray,
            });
        }

        button.AddChild(box);
        return button;
    }

    private void Refresh()
    {
        var tier = _linkAccount.Tier;
        _tierLabel.Text = tier is { } current
            ? Loc.GetString("rmc-donor-capes-tier", ("tier", current.Tier))
            : Loc.GetString("rmc-donor-capes-no-access");

        var selected = _config.GetCVar(RMCDonorGhostCVars.GhostSkin);
        var anySelected = false;
        foreach (var (ghost, button) in _buttons)
        {
            var access = ghost.HasAccess(tier);
            button.Disabled = !access;
            button.Pressed = access && ghost.ID == selected;
            anySelected |= button.Pressed;
            button.ToolTip = access
                ? Loc.GetString(ghost.Name)
                : Loc.GetString("rmc-donor-ghosts-locked", ("tier", TierName(ghost.RequiredPriority)));
        }

        _noneButton.Pressed = !anySelected;
    }

    private static string TierName(int priority)
    {
        return Loc.TryGetString($"rmc-donor-ghosts-tier-{priority}", out var name) ? name : priority.ToString();
    }
}
