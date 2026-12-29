using System.Collections.Generic;
using System.Text;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.World;

/// <summary>
/// A corner plate that names the current screen and its exits. Only drawn while the screen has no art.
/// </summary>
public partial class RoomCard : Control
{
    /// <summary>How far above the bottom edge the plate sits, to clear the HUD's key hints.</summary>
    private const float BottomInset = 64f;

    /// <summary>
    /// Where the plate's top-left corner goes, for a viewport and a plate of these heights. Pure, so it can
    /// be checked without a layout pass.
    /// </summary>
    public static Vector2 PlateOrigin(float viewportHeight, float plateHeight) =>
        new(24f, viewportHeight - BottomInset - plateHeight);

    private string _id = "";
    private string _chapter = "";
    private readonly List<string> _exits = new();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    /// <summary>Hidden on a painted screen.</summary>
    public void Show(RoomData room, bool visible)
    {
        Visible = visible && room != null;
        if (!Visible) return;

        _id = room.Id ?? "";
        _chapter = room.ChapterId ?? "";

        // Every door in the room, including ones held shut by a flag.
        _exits.Clear();
        foreach (var h in room.Hotspots)
        {
            if (h is not { Kind: HotspotKind.Navigate }) continue;
            if (string.IsNullOrEmpty(h.TargetRoomId)) continue;
            if (!_exits.Contains(h.TargetRoomId)) _exits.Add(h.TargetRoomId);
        }

        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = PlaceholderCues.Font;
        if (font == null) return;

        // DisplayName is left out, because the HUD already shows it.
        var lines = new List<(string Text, int Size, Color Colour)>
        {
            (_id, 26, new Color("#ffd24a")),
        };

        if (!string.IsNullOrEmpty(_chapter))
            lines.Add(($"chapter: {_chapter}", 16, new Color("#9aa3ad")));

        lines.Add((ExitLine(), 16, PlaceholderCues.ColorFor(HotspotKind.Navigate)));

        // Measure first, so that the plate fits the longest line.
        var width = 0f;
        var height = 14f;
        foreach (var (text, size, _) in lines)
        {
            width = Mathf.Max(width, font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X);
            height += size + 9f;
        }

        var origin = PlateOrigin(Size.Y, height);
        DrawRect(new Rect2(origin, new Vector2(width + 32f, height)), new Color(0.04f, 0.05f, 0.06f, 0.74f));
        DrawRect(new Rect2(origin, new Vector2(width + 32f, height)),
            new Color(1f, 1f, 1f, 0.10f), filled: false, width: 2f);

        var y = origin.Y + 12f;
        foreach (var (text, size, colour) in lines)
        {
            y += size;
            DrawString(font, new Vector2(origin.X + 16f, y), text, HorizontalAlignment.Left, -1, size, colour);
            y += 9f;
        }
    }

    private string ExitLine()
    {
        if (_exits.Count == 0) return "exits: none";

        var sb = new StringBuilder("exits: ");
        for (var i = 0; i < _exits.Count; i++)
        {
            if (i > 0) sb.Append("  ·  ");
            sb.Append(_exits[i]);
        }
        return sb.ToString();
    }
}
