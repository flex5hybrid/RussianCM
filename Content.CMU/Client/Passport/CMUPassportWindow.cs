using System.Numerics;
using Content.Client.Resources;
using Content.Shared.CMU14.Passport;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Passport;

/// <summary>
/// A passport's data page: the cover band with the issuing state, the holder's photo, the printed fields, the
/// holder's signature and the two machine-readable lines along the bottom.
/// </summary>
public sealed class CMUPassportWindow : DefaultWindow
{
    private static readonly Color PageColor = Color.FromHex("#EEE7D4");
    private static readonly Color PageEdge = Color.FromHex("#B9AE92");
    private static readonly Color PhotoBack = Color.FromHex("#C9D3DB");
    private static readonly Color LabelColor = Color.FromHex("#6E6650");
    private static readonly Color ValueColor = Color.FromHex("#1C1A16");
    private static readonly Color MrzBack = Color.FromHex("#E4DCC6");

    private readonly IResourceCache _cache;
    private readonly BoxContainer _root;

    public CMUPassportWindow()
    {
        IoCManager.InjectDependencies(this);
        _cache = IoCManager.Resolve<IResourceCache>();

        Title = Loc.GetString("cmu-passport-window-title");
        Resizable = false;
        MinSize = new Vector2(560, 0);

        _root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        Contents.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = PageColor,
                BorderColor = PageEdge,
                BorderThickness = new Thickness(2),
            },
            Children = { _root },
        });
    }

    public void Populate(CMUPassportComponent passport, EntityUid? portrait)
    {
        _root.RemoveAllChildren();
        _root.AddChild(Header(passport));

        if (string.IsNullOrEmpty(passport.Holder))
        {
            _root.AddChild(new Label
            {
                Text = Loc.GetString("cmu-passport-blank"),
                FontColorOverride = LabelColor,
                Margin = new Thickness(12),
            });
            return;
        }

        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            Margin = new Thickness(12, 10, 12, 6),
            SeparationOverride = 14,
        };
        body.AddChild(Photo(portrait));
        body.AddChild(Fields(passport));
        _root.AddChild(body);

        _root.AddChild(Signature(passport));
        _root.AddChild(Mrz(passport));
    }

    private Control Header(CMUPassportComponent passport)
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            Margin = new Thickness(10, 6),
        };
        row.AddChild(new Label
        {
            Text = Loc.GetString(passport.IssuingState).ToUpperInvariant(),
            FontOverride = _cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 14),
            FontColorOverride = Color.White,
            HorizontalExpand = true,
        });
        row.AddChild(new Label
        {
            Text = Loc.GetString("cmu-passport-heading"),
            FontOverride = _cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 14),
            FontColorOverride = Color.FromHex("#E8D9A8"),
        });

        return new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = passport.CoverColor },
            Children = { row },
        };
    }

    private Control Photo(EntityUid? portrait)
    {
        var view = new SpriteView
        {
            OverrideDirection = Direction.South,
            Scale = new Vector2(4, 4),
            SetSize = new Vector2(128, 160),
            Stretch = SpriteView.StretchMode.None,
        };
        view.SetEntity(portrait);

        return new PanelContainer
        {
            VerticalAlignment = VAlignment.Top,
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = PhotoBack,
                BorderColor = PageEdge,
                BorderThickness = new Thickness(1),
            },
            Children = { view },
        };
    }

    private Control Fields(CMUPassportComponent passport)
    {
        var column = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            SeparationOverride = 4,
        };

        column.AddChild(Row(
            Field("cmu-passport-field-type", passport.DocumentType),
            Field("cmu-passport-field-code", passport.Code),
            Field("cmu-passport-field-number", passport.Number)));
        column.AddChild(Field("cmu-passport-field-surname", passport.Surname));
        column.AddChild(Field("cmu-passport-field-given", passport.GivenNames));
        column.AddChild(Field("cmu-passport-field-nationality", Loc.GetString(passport.Nationality).ToUpperInvariant()));
        column.AddChild(Row(
            Field("cmu-passport-field-sex", passport.SexCode),
            Field("cmu-passport-field-height", passport.Height),
            Field("cmu-passport-field-weight", passport.Weight)));
        column.AddChild(Field("cmu-passport-field-place-of-birth", passport.PlaceOfBirth));
        column.AddChild(Field("cmu-passport-field-issued", passport.IssueDate));
        column.AddChild(Field("cmu-passport-field-authority", Loc.GetString(passport.Authority).ToUpperInvariant()));
        return column;
    }

    private static Control Row(params Control[] fields)
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 16,
        };
        foreach (var field in fields)
        {
            field.HorizontalExpand = true;
            row.AddChild(field);
        }

        return row;
    }

    private Control Field(string label, string value)
    {
        var box = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        box.AddChild(new Label
        {
            Text = Loc.GetString(label),
            FontOverride = _cache.GetFont("/Fonts/NotoSans/NotoSans-Italic.ttf", 9),
            FontColorOverride = LabelColor,
        });
        box.AddChild(new Label
        {
            Text = value,
            FontOverride = _cache.GetFont("/Fonts/NotoSans/NotoSans-Bold.ttf", 12),
            FontColorOverride = ValueColor,
            ClipText = true,
        });
        return box;
    }

    private Control Signature(CMUPassportComponent passport)
    {
        var box = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            Margin = new Thickness(12, 0, 12, 8),
            SeparationOverride = 8,
        };
        box.AddChild(new Label
        {
            Text = Loc.GetString("cmu-passport-field-signature"),
            FontOverride = _cache.GetFont("/Fonts/NotoSans/NotoSans-Italic.ttf", 9),
            FontColorOverride = LabelColor,
            VerticalAlignment = VAlignment.Bottom,
        });
        box.AddChild(new Label
        {
            Text = passport.Holder,
            FontOverride = _cache.GetFont("/Fonts/NotoSans/NotoSans-BoldItalic.ttf", 15),
            FontColorOverride = Color.FromHex("#23305E"),
        });
        return box;
    }

    private Control Mrz(CMUPassportComponent passport)
    {
        var font = _cache.GetFont("/Fonts/RobotoMono/RobotoMono-Regular.ttf", 12);
        var lines = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(12, 6),
        };
        lines.AddChild(new Label { Text = passport.Mrz1, FontOverride = font, FontColorOverride = ValueColor });
        lines.AddChild(new Label { Text = passport.Mrz2, FontOverride = font, FontColorOverride = ValueColor });

        return new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = MrzBack },
            Children = { lines },
        };
    }
}
