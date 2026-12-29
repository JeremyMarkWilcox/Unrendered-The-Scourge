using System.Collections.Generic;
using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.UI;

/// <summary>
/// The camp menu: one row per camp the player has visited, and pressing a row travels there.
/// </summary>
public partial class CampPanel : Control
{
    private Container _campList;
    private Button _campTemplate;
    private Button _closeButton;
    private Label _heading;
    private ColorRect _dim;

    private readonly List<Button> _rows = new();

    /// <summary>The theme the other panels carry, so this one looks like them.</summary>
    private const string PanelThemePath = "res://scenes/ui/PanelTheme.tres";

    // ---- Readouts --------------------------------------------------------

    public bool IsOpen => Visible;

    /// <summary>How many camps the menu is offering.</summary>
    public int RowCount => _rows.Count;

    /// <summary>The text of a row as drawn, or "" out of range.</summary>
    public string RowLabelAt(int index) =>
        index >= 0 && index < _rows.Count ? _rows[index].Text : "";

    /// <summary>
    /// Whether that row can be pressed. The camp the player is standing in is listed, but disabled.
    /// </summary>
    public bool RowEnabledAt(int index) =>
        index >= 0 && index < _rows.Count && !_rows[index].Disabled;

    /// <summary>The heading line, or "".</summary>
    public string HeadingText => _heading?.Text ?? "";

    /// <summary>
    /// Whether a tint is drawn over the whole room. Checks anchors and offsets, because <c>Size</c> is zero
    /// in a headless run.
    /// </summary>
    public bool DimsTheRoom =>
        _dim is { Visible: true } &&
        _dim.Color.A >= 0.4f &&
        Mathf.IsEqualApprox(_dim.AnchorRight, 1f) &&
        Mathf.IsEqualApprox(_dim.AnchorBottom, 1f) &&
        Mathf.IsZeroApprox(_dim.OffsetLeft) && Mathf.IsZeroApprox(_dim.OffsetTop) &&
        Mathf.IsZeroApprox(_dim.OffsetRight) && Mathf.IsZeroApprox(_dim.OffsetBottom);

    /// <summary>
    /// Whether the panel's root covers the screen and takes clicks, so that nothing underneath can be
    /// clicked.
    /// </summary>
    public bool BlocksTheRoom =>
        MouseFilter == MouseFilterEnum.Stop &&
        Mathf.IsEqualApprox(AnchorRight, 1f) && Mathf.IsEqualApprox(AnchorBottom, 1f) &&
        Mathf.IsZeroApprox(OffsetLeft) && Mathf.IsZeroApprox(OffsetTop) &&
        Mathf.IsZeroApprox(OffsetRight) && Mathf.IsZeroApprox(OffsetBottom);

    /// <summary>
    /// Whether the tint draws behind the rows. In front, it would grey out everything the player needs to
    /// press.
    /// </summary>
    public bool DimDrawsBehindTheRows
    {
        get
        {
            if (_dim == null || _campList == null) return false;

            Node branch = _campList;
            while (branch.GetParent() != null && branch.GetParent() != this) branch = branch.GetParent();

            return branch.GetParent() == this && _dim.GetIndex() < branch.GetIndex();
        }
    }

    public override void _Ready()
    {
        _campList = Bind<Container>("CampList");
        _campTemplate = Bind<Button>("CampTemplate");
        _closeButton = Bind<Button>("CloseButton");
        _heading = Bind<Label>("Heading", optional: true);
        _dim = Bind<ColorRect>("Dim", optional: true) ?? BuildDim();

        if (_campTemplate != null) _campTemplate.Visible = false;
        if (_closeButton != null) _closeButton.Pressed += Close;

        Visible = false;
    }

    public override void _ExitTree()
    {
        if (_closeButton != null) _closeButton.Pressed -= Close;
    }

    /// <summary>
    /// Find a contract node whether the tree came from a <c>.tscn</c> or from <see cref="BuildFallback"/>.
    /// </summary>
    private T Bind<T>(string name, bool optional = false) where T : Node
    {
        var byUnique = GetNodeOrNull<T>($"%{name}");
        if (byUnique != null) return byUnique;

        var found = FindChild(name, true, false);
        if (found is T typed) return typed;

        if (!optional) GD.PushError($"[CampPanel] contract node '{name}' is missing.");
        return null;
    }

    // ---- Opening and closing ---------------------------------------------

    /// <summary>
    /// Open the menu, or show the reason when the player cannot leave from here. Returns whether it opened.
    /// </summary>
    public bool Open()
    {
        var camp = CampManager.Instance;
        if (camp == null) return false;

        var departure = camp.InspectDeparture();
        if (departure != TravelBlock.None)
        {
            EventBus.Instance?.EmitNotify(CampManager.Words(departure));
            return false;
        }

        Rebuild();
        Visible = true;
        return true;
    }

    public void Close() => Visible = false;

    // ---- Painting --------------------------------------------------------

    private void Rebuild()
    {
        // Removed before freeing, because QueueFree waits for the end of the frame and the old rows would
        // still be counted.
        foreach (var row in _rows)
        {
            _campList?.RemoveChild(row);
            row.QueueFree();
        }
        _rows.Clear();

        var camp = CampManager.Instance;
        var nav = NavigationManager.Instance;
        if (camp == null || _campList == null || _campTemplate == null) return;

        var known = CampManager.KnownCamps;

        foreach (var roomId in known)
        {
            var room = nav?.GetRoom(roomId);
            var verdict = camp.InspectTravel(roomId);

            var name = string.IsNullOrEmpty(room?.DisplayName) ? roomId : room.DisplayName;
            var chapter = string.IsNullOrEmpty(room?.ChapterId) ? "" : $"  ·  {room.ChapterId}";

            // Say why on the row itself.
            var why = verdict == TravelBlock.None ? "" : $"  ·  {CampManager.Words(verdict)}";

            var button = (Button)_campTemplate.Duplicate();
            button.Name = $"Camp_{roomId}";
            button.Text = $"{name}{chapter}{why}";
            button.Visible = true;
            button.Disabled = verdict != TravelBlock.None;

            // Captured by value for the lambda below.
            var destination = roomId;
            button.Pressed += () => OnRowPressed(destination);

            _campList.AddChild(button);
            _rows.Add(button);
        }

        if (_heading != null)
            _heading.Text = known.Count == 1
                ? "One camp. You have not been anywhere else."
                : $"{known.Count} camps.";
    }

    /// <summary>Travel, and close the menu if it worked. A refusal leaves it open.</summary>
    private void OnRowPressed(string roomId)
    {
        if (CampManager.Instance?.TravelToCamp(roomId) == true) Close();
        else Rebuild();
    }

    // ---- For the verifier ------------------------------------------------

    /// <summary>Press a row by index.</summary>
    public bool DebugPressRow(int index)
    {
        if (index < 0 || index >= _rows.Count || _rows[index].Disabled) return false;

        _rows[index].EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary>Press the first row whose text contains <paramref name="fragment"/>.</summary>
    public bool DebugPressRowNamed(string fragment)
    {
        for (var i = 0; i < _rows.Count; i++)
            if (_rows[i].Text.Contains(fragment)) return DebugPressRow(i);

        return false;
    }

    // ---- Fallback layout -------------------------------------------------

    /// <summary>
    /// Builds the layout in code while <c>scenes/ui/CampPanel.tscn</c> does not exist. That scene must use
    /// the same node names.
    /// </summary>
    public static CampPanel BuildFallback()
    {
        var panel = new CampPanel
        {
            Name = "CampPanel",
            MouseFilter = MouseFilterEnum.Stop,
        };
        panel.SetAnchorsPreset(LayoutPreset.FullRect);
        panel.Theme = ResourceLoader.Load<Theme>(PanelThemePath);

        var backing = new PanelContainer { Name = "Backing" };
        backing.SetAnchorsPreset(LayoutPreset.Center);
        backing.OffsetLeft = -320f;
        backing.OffsetTop = -180f;
        backing.OffsetRight = 320f;
        backing.OffsetBottom = 180f;
        panel.AddChild(backing);

        var column = new VBoxContainer { Name = "Column" };
        backing.AddChild(column);

        column.AddChild(new Label { Name = "Heading", Text = "" });

        var list = new VBoxContainer { Name = "CampList" };
        column.AddChild(list);

        // The template sits inside the container it fills, so duplicates land beside it.
        list.AddChild(new Button
        {
            Name = "CampTemplate",
            Text = "",
            CustomMinimumSize = new Vector2(560f, 0f),
        });

        column.AddChild(new Button { Name = "CloseButton", Text = "✕" });

        return panel;
    }

    /// <summary>Tint the room while the menu is up.</summary>
    private ColorRect BuildDim()
    {
        var dim = new ColorRect
        {
            Name = "Dim",
            Color = new Color(0f, 0f, 0f, 0.55f),
            MouseFilter = MouseFilterEnum.Ignore,
        };

        AddChild(dim);

        // Anchors and offsets. SetAnchorsPreset alone would keep the node's current 0x0 size.
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // First, so that the rows draw over it.
        MoveChild(dim, 0);

        return dim;
    }
}
