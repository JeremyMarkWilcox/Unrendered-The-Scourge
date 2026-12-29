using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.UI;

/// <summary>
/// The journal: one book with two sides, his Craft and her Physick, where known recipes are made. Unknown
/// recipes are not listed.
/// </summary>
public partial class CraftingPanel : Control
{
    private Container _recipeList;
    private Button _recipeTemplate;
    private Button _craftTab;
    private Button _physickTab;
    private Button _closeButton;
    private Label _heading;
    private ColorRect _dim;

    private readonly List<(string RecipeId, Button Button)> _rows = new();

    /// <summary>Which side is open.</summary>
    private KnowledgeTrack _side = KnowledgeTrack.Craft;

    /// <summary>The station that was clicked. Used for the caption only.</summary>
    private string _stationId = "";

    /// <summary>The theme the other panels carry, so this one looks like them.</summary>
    private const string PanelThemePath = "res://scenes/ui/PanelTheme.tres";

    // ---- Readouts --------------------------------------------------------

    public bool IsOpen => Visible;

    /// <summary>Which half of the book is open.</summary>
    public KnowledgeTrack ActiveSide => _side;

    /// <summary>The label on the tab drawn as pressed, read off the button.</summary>
    public string ActiveSideLabel =>
        _craftTab is { ButtonPressed: true } ? _craftTab.Text
        : _physickTab is { ButtonPressed: true } ? _physickTab.Text
        : "";

    /// <summary>Which station the caption is naming, or "".</summary>
    public string VenueStationId => _stationId;

    /// <summary>How many recipes this side is showing.</summary>
    public int RowCount => _rows.Count;

    /// <summary>The text of a row as drawn, or "" out of range.</summary>
    public string RowLabelAt(int index) =>
        index >= 0 && index < _rows.Count ? _rows[index].Button.Text : "";

    /// <summary>
    /// Whether that row can be pressed. A known recipe that cannot be made right now is listed, but
    /// disabled.
    /// </summary>
    public bool RowEnabledAt(int index) =>
        index >= 0 && index < _rows.Count && !_rows[index].Button.Disabled;

    /// <summary>The recipe ids on show, in draw order.</summary>
    public IEnumerable<string> RowRecipeIds => _rows.Select(r => r.RecipeId);

    /// <summary>The heading line, or "".</summary>
    public string HeadingText => _heading?.Text ?? "";

    /// <summary>
    /// The height the book needs, in pixels. Valid in a headless run, so the verifier can check that it
    /// fits on screen.
    /// </summary>
    public float DemandedHeight =>
        _closeButton?.GetParent() is Control box ? box.GetCombinedMinimumSize().Y : 0f;

    /// <summary>The width the book needs, in pixels.</summary>
    public float DemandedWidth =>
        _closeButton?.GetParent() is Control box ? box.GetCombinedMinimumSize().X : 0f;

    /// <summary>Whether a tint is drawn over the whole room.</summary>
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
            if (_dim == null || _recipeList == null) return false;

            Node branch = _recipeList;
            while (branch.GetParent() != null && branch.GetParent() != this) branch = branch.GetParent();

            return branch.GetParent() == this && _dim.GetIndex() < branch.GetIndex();
        }
    }

    public override void _Ready()
    {
        _recipeList = Bind<Container>("RecipeList");
        _recipeTemplate = Bind<Button>("RecipeTemplate");
        _craftTab = Bind<Button>("CraftTab");
        _physickTab = Bind<Button>("PhysickTab");
        _closeButton = Bind<Button>("CloseButton");
        _heading = Bind<Label>("Heading", optional: true);
        _dim = Bind<ColorRect>("Dim", optional: true) ?? BuildDim();

        if (_recipeTemplate != null) _recipeTemplate.Visible = false;
        if (_closeButton != null) _closeButton.Pressed += Close;

        // Drawn as pressed and not disabled, because a greyed tab would read as unavailable.
        if (_craftTab != null)
        {
            _craftTab.ToggleMode = true;
            _craftTab.FocusMode = FocusModeEnum.None;
            _craftTab.Pressed += OnCraftTabPressed;
        }

        if (_physickTab != null)
        {
            _physickTab.ToggleMode = true;
            _physickTab.FocusMode = FocusModeEnum.None;
            _physickTab.Pressed += OnPhysickTabPressed;
        }

        Visible = false;
    }

    public override void _ExitTree()
    {
        if (_closeButton != null) _closeButton.Pressed -= Close;
        if (_craftTab != null) _craftTab.Pressed -= OnCraftTabPressed;
        if (_physickTab != null) _physickTab.Pressed -= OnPhysickTabPressed;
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

        if (!optional) GD.PushError($"[CraftingPanel] contract node '{name}' is missing.");
        return null;
    }

    // ---- Opening and closing ---------------------------------------------

    /// <summary>Open the book at a station. Returns whether it opened.</summary>
    public bool Open(string stationId)
    {
        _stationId = stationId ?? "";
        _side = SideToOpenOn();

        Rebuild();
        Visible = true;
        return true;
    }

    public void Close() => Visible = false;

    /// <summary>
    /// Which side to open on: his, or hers when his has nothing to offer at this station.
    /// </summary>
    private KnowledgeTrack SideToOpenOn() =>
        AnythingMakeableOn(KnowledgeTrack.Craft) ? KnowledgeTrack.Craft
        : AnythingMakeableOn(KnowledgeTrack.Physick) ? KnowledgeTrack.Physick
        : KnowledgeTrack.Craft;

    private static bool AnythingMakeableOn(KnowledgeTrack side)
    {
        var inv = InventoryCraftingManager.Instance;
        if (inv == null) return false;

        return inv.Recipes.Values.Any(recipe =>
            recipe != null &&
            inv.BelongsToSide(recipe, side) &&
            inv.Inspect(recipe.Id) == CraftBlock.None);
    }

    // ---- Painting --------------------------------------------------------

    private void Rebuild()
    {
        // Removed before freeing, because QueueFree waits for the end of the frame and the old rows would
        // still be counted.
        foreach (var (_, button) in _rows)
        {
            _recipeList?.RemoveChild(button);
            button.QueueFree();
        }
        _rows.Clear();

        if (_craftTab != null) _craftTab.ButtonPressed = _side == KnowledgeTrack.Craft;
        if (_physickTab != null) _physickTab.ButtonPressed = _side == KnowledgeTrack.Physick;

        var inv = InventoryCraftingManager.Instance;
        if (inv == null || _recipeList == null || _recipeTemplate == null) return;

        // Ordered by id, so that the list never reshuffles.
        foreach (var recipe in inv.Recipes.Values.Where(r => r != null).OrderBy(r => r.Id))
        {
            if (!inv.BelongsToSide(recipe, _side)) continue;

            var verdict = inv.Inspect(recipe.Id);

            // Unknown recipes are not listed.
            if (verdict == CraftBlock.Unknown) continue;

            var button = (Button)_recipeTemplate.Duplicate();
            button.Name = $"Page_{recipe.Id}";
            button.Text = RowText(inv, recipe, verdict);
            button.Visible = true;
            button.Disabled = verdict != CraftBlock.None;

            // Captured by value for the lambda below.
            var made = recipe.Id;
            button.Pressed += () => OnRowPressed(made);

            _recipeList.AddChild(button);
            _rows.Add((recipe.Id, button));
        }

        if (_heading != null) _heading.Text = HeadingFor(_rows.Count);
    }

    /// <summary>One recipe as a line: what it makes, what it costs, and why it cannot be made.</summary>
    private static string RowText(InventoryCraftingManager inv, RecipeData recipe, CraftBlock verdict)
    {
        var name = string.IsNullOrEmpty(recipe.DisplayName)
            ? inv.DisplayNameOf(recipe.OutputItemId)
            : recipe.DisplayName;

        if (string.IsNullOrEmpty(name)) name = recipe.Id;

        var cost = string.Join(", ", recipe.Inputs
            .Where(input => input != null && !string.IsNullOrEmpty(input.ItemId))
            .Select(input =>
            {
                var held = inv.GetCount(input.ItemId);
                var line = $"{inv.DisplayNameOf(input.ItemId)} ×{input.Amount}";
                return held >= input.Amount ? line : $"{line} (have {held})";
            }));

        // A repair can cost nothing, and an empty segment would leave a stray separator behind.
        var parts = new List<string> { name };
        if (!string.IsNullOrEmpty(cost)) parts.Add(cost);

        var why = InventoryCraftingManager.Words(verdict);
        if (!string.IsNullOrEmpty(why)) parts.Add(why);

        return string.Join("  ·  ", parts);
    }

    /// <summary>The line above the list. It names the side and not the station.</summary>
    private string HeadingFor(int rows)
    {
        var side = _side == KnowledgeTrack.Physick ? "Her physick" : "His craft";

        return rows switch
        {
            0 => $"{side} — nothing written here yet.",
            1 => $"{side} — one page.",
            _ => $"{side} — {rows} pages.",
        };
    }

    /// <summary>Make it, and stay open, because crafting is often repeated.</summary>
    private void OnRowPressed(string recipeId)
    {
        InventoryCraftingManager.Instance?.Craft(recipeId);
        Rebuild();
    }

    // ---- The two sides ---------------------------------------------------

    private void OnCraftTabPressed() => SelectSide(KnowledgeTrack.Craft);

    private void OnPhysickTabPressed() => SelectSide(KnowledgeTrack.Physick);

    private void SelectSide(KnowledgeTrack side)
    {
        _side = side;
        Rebuild();
    }

    // ---- For the verifier ------------------------------------------------

    /// <summary>Turn to a side without a mouse.</summary>
    public void DebugSelectSide(KnowledgeTrack side) => SelectSide(side);

    /// <summary>Press a row by index.</summary>
    public bool DebugPressRow(int index)
    {
        if (index < 0 || index >= _rows.Count || _rows[index].Button.Disabled) return false;

        _rows[index].Button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary>Press the row for a named recipe, whichever side it is on.</summary>
    public bool DebugPressRecipe(string recipeId)
    {
        for (var i = 0; i < _rows.Count; i++)
            if (_rows[i].RecipeId == recipeId) return DebugPressRow(i);

        return false;
    }

    /// <summary>Press the tab for the given side, as a click would.</summary>
    public bool DebugPressSideTab(KnowledgeTrack side)
    {
        var tab = side == KnowledgeTrack.Physick ? _physickTab : _craftTab;
        if (tab == null) return false;

        tab.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    // ---- Fallback layout -------------------------------------------------

    /// <summary>
    /// Builds the layout in code while <c>scenes/ui/CraftingPanel.tscn</c> does not exist. That scene must
    /// use the same node names.
    /// </summary>
    public static CraftingPanel BuildFallback()
    {
        var panel = new CraftingPanel
        {
            Name = "CraftingPanel",
            MouseFilter = MouseFilterEnum.Stop,
        };
        // Anchors and offsets. SetAnchorsPreset alone would keep the node's current 0x0 size.
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        panel.Theme = ResourceLoader.Load<Theme>(PanelThemePath);

        var backing = new PanelContainer { Name = "Backing" };
        backing.SetAnchorsPreset(LayoutPreset.Center);
        backing.OffsetLeft = -400f;
        backing.OffsetTop = -240f;
        backing.OffsetRight = 400f;
        backing.OffsetBottom = 240f;
        panel.AddChild(backing);

        var column = new VBoxContainer { Name = "Column" };
        backing.AddChild(column);

        // The two side tabs go above everything else.
        var sides = new HBoxContainer { Name = "Sides" };
        column.AddChild(sides);
        sides.AddChild(new Button { Name = "CraftTab", Text = "Craft" });
        sides.AddChild(new Button { Name = "PhysickTab", Text = "Physick" });

        column.AddChild(new Label { Name = "Heading", Text = "" });

        // The list scrolls. Without this, a full book grows past the screen and pushes the close button out
        // of reach.
        var scroll = new ScrollContainer
        {
            Name = "RecipeScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(740f, 300f),
        };
        column.AddChild(scroll);

        var list = new VBoxContainer
        {
            Name = "RecipeList",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        scroll.AddChild(list);

        // The template sits inside the container it fills, so duplicates land beside it. AutowrapMode stops
        // a long row from widening the whole book.
        list.AddChild(new Button
        {
            Name = "RecipeTemplate",
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(720f, 0f),
        });

        column.AddChild(new Button { Name = "CloseButton", Text = "✕" });

        return panel;
    }

    /// <summary>Tint the room while the book is open.</summary>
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
