using System.Collections.Generic;
using Godot;
using Unrendered.Core;

namespace Unrendered.World;

/// <summary>
/// Colours and drawing helpers for the placeholder cues, which show what is clickable on screens with no
/// art yet.
/// </summary>
public static class PlaceholderCues
{
    /// <summary>
    /// One colour per <see cref="HotspotKind"/>. A dictionary and not a switch, so that the verifier can
    /// spot a missing kind.
    /// </summary>
    public static readonly IReadOnlyDictionary<HotspotKind, Color> KindColors =
        new Dictionary<HotspotKind, Color>
        {
            // Exits are what the player scans a new screen for.
            [HotspotKind.Navigate] = new("#38d6ff"),

            // Something to take.
            [HotspotKind.Harvest] = new("#a3e635"),

            // Something to fight.
            [HotspotKind.Entity] = new("#ff4d4d"),

            // Something happens, but it is not taking or moving.
            [HotspotKind.Interact] = new("#ffa83c"),

            // The quietest, because examining changes nothing.
            [HotspotKind.Examine] = new("#c8ccd2"),

            // The camp bench.
            [HotspotKind.Workbench] = new("#ffd24a"),

            // Otherworldly, and absent from both backdrop palettes.
            [HotspotKind.CrossToDream] = new("#b07cff"),

            // Brighter and bluer than purified ground (#6f8f5e), so that it does not vanish on a cleansed
            // screen.
            [HotspotKind.Mend] = new("#4ade80"),

            // Bronze, which neither backdrop palette uses.
            [HotspotKind.Station] = new("#c98a4b"),
        };

    /// <summary>Falls back to magenta, so that an unmapped kind is obvious.</summary>
    public static Color ColorFor(HotspotKind kind) =>
        KindColors.TryGetValue(kind, out var c) ? c : Colors.Magenta;

    /// <summary>
    /// A hotspot that exists but is shut, drawn so that a flag gate can be tested by walking into the room.
    /// </summary>
    public static Color Locked(HotspotKind kind)
    {
        var c = ColorFor(kind);
        // Desaturated and darker: still recognisable as its kind, clearly not available.
        return c.Lerp(new Color("#6b7280"), 0.62f);
    }

    /// <summary>The font every cue draws with.</summary>
    public static Font Font => ThemeDB.Singleton.FallbackFont;

    /// <summary>
    /// Text on a dark backing, drawn at <paramref name="baseline"/>, so that it is readable over any
    /// backdrop.
    /// </summary>
    public static void DrawLabel(CanvasItem where, Vector2 baseline, string text, Color colour,
                                 int fontSize = 22, float alpha = 1f)
    {
        if (string.IsNullOrEmpty(text)) return;

        var font = Font;
        if (font == null) return;

        var extent = font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize);
        var pad = new Vector2(6f, 4f);

        where.DrawRect(
            new Rect2(baseline - new Vector2(pad.X, extent.Y * 0.80f + pad.Y),
                      extent + pad * 2f),
            new Color(0.04f, 0.05f, 0.06f, 0.72f * alpha));

        where.DrawString(font, baseline, text, HorizontalAlignment.Left, -1, fontSize,
            new Color(colour.R, colour.G, colour.B, alpha));
    }

    /// <summary>Width of a label's backing slab, for laying two of them out side by side.</summary>
    public static float LabelWidth(string text, int fontSize = 22)
    {
        var font = Font;
        if (font == null || string.IsNullOrEmpty(text)) return 0f;
        return font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X + 12f;
    }
}
