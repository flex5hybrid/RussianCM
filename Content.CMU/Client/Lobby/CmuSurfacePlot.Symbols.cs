using System.Numerics;
using Content.Shared.CMU14.Lobby;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuSurfacePlot
{
    // Keep the map and the list on the same palette. The glyphs are independent
    // of font coverage and distinguish every category on a monochrome display.
    private static readonly Color Transit = Color.FromHex("#78E4FF");
    private static readonly Color Medical = Color.FromHex("#FF999A");
    private static readonly Color Security = Color.FromHex("#A5BFFF");
    private static readonly Color Logistics = Color.FromHex("#DEEF77");
    private static readonly Color Industrial = Color.FromHex("#FFAB6D");
    private static readonly Color Command = Color.FromHex("#EDACFF");

    internal static Color SiteColor(CmuSurveyKind kind) => kind switch
    {
        CmuSurveyKind.Landing => Ink.Caution,
        CmuSurveyKind.Transit => Transit,
        CmuSurveyKind.Medical => Medical,
        CmuSurveyKind.Security => Security,
        CmuSurveyKind.Logistics => Logistics,
        CmuSurveyKind.Industrial => Industrial,
        CmuSurveyKind.Civil => Ink.Accent,
        CmuSurveyKind.Command => Command,
        _ => Ink.TextBright
    };

    internal static void DrawSiteSymbol(DrawingHandleScreen h, Vector2 center, CmuSurveyKind kind, float scale)
    {
        var color = SiteColor(kind);
        var radius = kind == CmuSurveyKind.Area ? 4 : 7;
        var half = new Vector2(radius * scale);
        h.DrawRect(new UIBox2(center - half, center + half), Ink.Void);

        Vector2 At(float x, float y) => center + new Vector2(x, y) * scale;
        void Line(float x, float y, float u, float v) => h.DrawLine(At(x, y), At(u, v), color);
        void Bar(float x, float y, float u, float v) => h.DrawRect(new UIBox2(At(x, y), At(u, v)), color);

        switch (kind)
        {
            case CmuSurveyKind.Landing:
                h.DrawCircle(center, 6 * scale, color, false);
                Bar(-3, -3, -1, 3);
                Bar(1, -3, 3, 3);
                Bar(-1, -1, 1, 1);
                break;
            case CmuSurveyKind.Transit:
                Line(-5, -2, 5, -2);
                Line(5, -2, 2, -5);
                Line(5, 2, -5, 2);
                Line(-5, 2, -2, 5);
                break;
            case CmuSurveyKind.Medical:
                Bar(-5, -1.5f, 5, 1.5f);
                Bar(-1.5f, -5, 1.5f, 5);
                break;
            case CmuSurveyKind.Security:
                Bar(-4, -5, 4, -3);
                Line(-4, -4, -4, 1);
                Line(4, -4, 4, 1);
                Line(-4, 1, 0, 5);
                Line(0, 5, 4, 1);
                Bar(-1, -2, 1, 2);
                break;
            case CmuSurveyKind.Logistics:
                h.DrawRect(new UIBox2(At(-5, -4), At(5, 4)), color, false);
                Line(-5, -1, 5, -1);
                Bar(-1, -4, 1, 1);
                break;
            case CmuSurveyKind.Industrial:
                Line(2, -5, -3, 0);
                Line(3, -5, -2, 0);
                Bar(-3, -1, 4, 1);
                Line(3, 0, -2, 5);
                Line(4, 0, -1, 5);
                break;
            case CmuSurveyKind.Civil:
                Line(-5, 0, 0, -5);
                Line(0, -5, 5, 0);
                Bar(-4, 0, -1, 4);
                Bar(1, 0, 4, 4);
                Bar(-1, 0, 1, 1);
                break;
            case CmuSurveyKind.Command:
                Line(0, -5, 3, 5);
                Line(3, 5, -5, -2);
                Line(-5, -2, 5, -2);
                Line(5, -2, -3, 5);
                Line(-3, 5, 0, -5);
                break;
            default:
                h.DrawCircle(center, 2.5f * scale, color);
                break;
        }
    }
}
