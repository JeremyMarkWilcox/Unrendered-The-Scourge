using System;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.World;

/// <summary>
/// A clickable region on the screen. Built on Control, so it uses normal GUI input. A polygon can narrow
/// the hit shape.
/// </summary>
public partial class Hotspot : Control
{
    public HotspotData Data { get; private set; }

    /// <summary>Overridden label/verb for auto-generated entity hotspots.</summary>
    public string Label { get; set; } = "";
    public string Verb { get; set; } = "";

    /// <summary>
    /// What this is. Kept apart from <see cref="Data"/>, because entity hotspots are generated and have
    /// none.
    /// </summary>
    public HotspotKind Kind { get; set; } = HotspotKind.Examine;

    /// <summary>
    /// Draw the placeholder cue: a tinted fill, an outline and <see cref="Label"/>. Set by
    /// <see cref="RoomView"/> when the screen has no art.
    /// </summary>
    public bool ShowCue { get; set; }

    /// <summary>
    /// This hotspot exists, but its flag gate is shut. Drawn dimmed, and only while placeholder cues are
    /// on.
    /// </summary>
    public bool Locked { get; set; }

    /// <summary>Which flag is holding it shut, drawn under a locked hotspot's label.</summary>
    public string LockedBy { get; set; } = "";

    /// <summary>Cues are also drawn while the debug outline is on.</summary>
    private bool Cueing => ShowCue || DebugOutline;

    /// <summary>Set on hotspots generated from an <see cref="EntityPlacement"/>.</summary>
    public string EntityInstanceId { get; set; } = "";

    /// <summary>Raised on left click.</summary>
    public event Action<Hotspot> Activated;

    private Vector2[] _localPolygon = Array.Empty<Vector2>();
    private bool _hovered;
    private bool _debugOutline;

    public bool DebugOutline
    {
        get => _debugOutline;
        set { _debugOutline = value; QueueRedraw(); }
    }

    public override void _Ready()
    {
        // A locked hotspot must not hover, click or block what is behind it.
        MouseFilter = Locked ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.None;
        MouseDefaultCursorShape = CursorShape.PointingHand;

        MouseEntered += OnMouseEntered;
        MouseExited += OnMouseExited;
    }

    /// <summary>Position and size from a region in 1920x1080 design space.</summary>
    public void Setup(HotspotData data)
    {
        Data = data;
        Label = data.Label;
        Kind = data.Kind;
        Verb = VerbFor(data.Kind);

        var region = data.Polygon is { Length: >= 3 }
            ? BoundingBox(data.Polygon)
            : data.Region;

        Position = region.Position;
        Size = region.Size;

        // Polygon arrives in design space; hit testing happens in local space.
        if (data.Polygon is { Length: >= 3 })
        {
            _localPolygon = new Vector2[data.Polygon.Length];
            for (var i = 0; i < data.Polygon.Length; i++)
                _localPolygon[i] = data.Polygon[i] - region.Position;
        }
        else
        {
            _localPolygon = Array.Empty<Vector2>();
        }
    }

    /// <summary>Place a generated hotspot directly, used for entity overlays.</summary>
    public void SetupRect(Rect2 region, string label, string verb)
    {
        Data = null;
        Label = label;
        Kind = HotspotKind.Entity;
        Verb = verb;
        Position = region.Position;
        Size = region.Size;
        _localPolygon = Array.Empty<Vector2>();
    }

    /// <summary>
    /// The word under the cursor. Falls back to Look for any kind with no verb of its own.
    /// </summary>
    private static string VerbFor(HotspotKind kind) => kind switch
    {
        HotspotKind.Navigate => "Go",
        HotspotKind.Harvest => "Harvest",
        HotspotKind.Entity => "Approach",
        HotspotKind.Interact => "Use",
        HotspotKind.Station => "Craft",
        HotspotKind.Workbench => "Craft",
        _ => "Look",
    };

    private static Rect2 BoundingBox(Vector2[] pts)
    {
        var min = pts[0];
        var max = pts[0];
        foreach (var p in pts)
        {
            min = new Vector2(MathF.Min(min.X, p.X), MathF.Min(min.Y, p.Y));
            max = new Vector2(MathF.Max(max.X, p.X), MathF.Max(max.Y, p.Y));
        }
        return new Rect2(min, max - min);
    }

    // ---- Hit testing -----------------------------------------------------

    public override bool _HasPoint(Vector2 point)
    {
        if (_localPolygon.Length < 3)
            return new Rect2(Vector2.Zero, Size).HasPoint(point);

        return Geometry2D.IsPointInPolygon(point, _localPolygon);
    }

    // ---- Input -----------------------------------------------------------

    public override void _GuiInput(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            return;

        Activated?.Invoke(this);
        AcceptEvent();
    }

    private void OnMouseEntered()
    {
        _hovered = true;
        QueueRedraw();
        EventBus.Instance?.EmitHoverTargetChanged(Label, Verb);
    }

    private void OnMouseExited()
    {
        _hovered = false;
        QueueRedraw();
        EventBus.Instance?.EmitHoverTargetChanged("", "");
    }

    public override void _ExitTree()
    {
        // A hotspot destroyed under the cursor would otherwise leave a stale hover label.
        if (_hovered) EventBus.Instance?.EmitHoverTargetChanged("", "");
    }

    // ---- Drawing ---------------------------------------------------------

    /// <summary>
    /// Draws one of three states: nothing on a painted screen, the placeholder cue, or the hover highlight.
    /// </summary>
    public override void _Draw()
    {
        var cueing = Cueing;
        if (!_hovered && !cueing) return;

        var kind = Locked ? PlaceholderCues.Locked(Kind) : PlaceholderCues.ColorFor(Kind);

        Color line, fill;
        if (_hovered && cueing)
        {
            line = new Color(kind.Lightened(0.45f), 0.95f);
            fill = new Color(kind, 0.22f);
        }
        else if (_hovered)
        {
            line = new Color(1f, 0.95f, 0.82f, 0.75f);
            fill = new Color(1f, 0.95f, 0.82f, 0.06f);
        }
        else
        {
            line = new Color(kind, Locked ? 0.34f : 0.62f);
            fill = new Color(kind, Locked ? 0.04f : 0.09f);
        }

        DrawShape(fill, filled: true);
        DrawShape(line, filled: false);

        if (cueing) DrawCueText(kind);
    }

    private void DrawShape(Color colour, bool filled)
    {
        if (_localPolygon.Length >= 3)
        {
            if (filled)
            {
                DrawColoredPolygon(_localPolygon, colour);
                return;
            }

            var closed = new Vector2[_localPolygon.Length + 1];
            _localPolygon.CopyTo(closed, 0);
            closed[^1] = _localPolygon[0];
            DrawPolyline(closed, colour, 3f);
            return;
        }

        DrawRect(new Rect2(Vector2.Zero, Size), colour, filled, filled ? -1f : 3f);
    }

    /// <summary>
    /// The label in place and, on a door, where it goes. Drawn inside the region, so that it stays on
    /// screen.
    /// </summary>
    private void DrawCueText(Color kind)
    {
        var alpha = Locked ? 0.72f : 1f;
        var baseline = new Vector2(8f, 26f);

        PlaceholderCues.DrawLabel(this, baseline, Label, kind.Lightened(0.25f), alpha: alpha);

        // Show where a door leads.
        if (Kind == HotspotKind.Navigate && !string.IsNullOrEmpty(Data?.TargetRoomId))
        {
            baseline += new Vector2(0f, 24f);
            PlaceholderCues.DrawLabel(this, baseline, $"→ {Data.TargetRoomId}",
                kind, fontSize: 17, alpha: alpha * 0.9f);
        }

        // Show which flag is holding it shut.
        if (Locked && !string.IsNullOrEmpty(LockedBy))
        {
            baseline += new Vector2(0f, 24f);
            PlaceholderCues.DrawLabel(this, baseline, $"⊘ {LockedBy}",
                new Color("#ff9c9c"), fontSize: 17, alpha: 0.85f);
        }
    }
}
