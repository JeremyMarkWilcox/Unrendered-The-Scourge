using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.UI;

/// <summary>
/// The satchel screen. A thin view over <see cref="InventoryCraftingManager"/>: it never decides what is
/// held or what can be used. The layout lives in <c>scenes/ui/InventoryPanel.tscn</c>.
/// </summary>
public partial class InventoryPanel : Control
{
    private Container _slotContainer;
    private Control _slotTemplate;
    private Label _itemName;
    private Label _itemDescription;
    private Button _useButton;
    private Button _equipButton;
    private Button _setButton;
    private Button _closeButton;
    private Container _tabStrip;

    /// <summary>Slots built on the last refresh, in the order they are drawn.</summary>
    private readonly List<Control> _slots = new();

    /// <summary>
    /// Tabs built on the last refresh, in draw order: <c>null</c> for All, then one per category carried.
    /// </summary>
    private readonly List<(ItemCategory? Category, Button Button)> _tabs = new();

    /// <summary>Which category the grid is filtered to. <c>null</c> means All.</summary>
    private ItemCategory? _activeCategory;

    private string _selectedItemId = "";

    /// <summary>Set when the satchel changed while the panel was closed.</summary>
    private bool _dirty = true;

    /// <summary>Brightness of the slots that are not selected.</summary>
    private const float UnselectedSlotAlpha = 0.62f;

    // ---- Readouts --------------------------------------------------------

    /// <summary>Whether the panel is up.</summary>
    public bool IsOpen => Visible;

    /// <summary>How many slots are drawn: one per held stack, not counting the template.</summary>
    public int SlotCount => _slots.Count;

    /// <summary>Item id of the selected slot, or "" when nothing is selected.</summary>
    public string SelectedItemId => _selectedItemId;

    /// <summary>The name shown in the detail column.</summary>
    public string DetailName => _itemName?.Text ?? "";

    /// <summary>Whether the Use button is clickable as drawn.</summary>
    public bool UseEnabled => _useButton != null && !_useButton.Disabled;

    /// <summary>Whether the Equip button is clickable as drawn.</summary>
    public bool EquipEnabled => _equipButton != null && !_equipButton.Disabled;

    /// <summary>Whether the Set button is clickable as drawn.</summary>
    public bool SetEnabled => _setButton != null && !_setButton.Disabled;

    /// <summary>How many tabs are drawn, counting All.</summary>
    public int TabCount => _tabs.Count;

    /// <summary>The label on the tab currently filtering the grid, read off the button.</summary>
    public string ActiveTabLabel
    {
        get
        {
            foreach (var (category, button) in _tabs)
                if (category.Equals(_activeCategory)) return button.Text;

            return "";
        }
    }

    /// <summary>The categories the tab strip offers, not counting All.</summary>
    public IEnumerable<ItemCategory> TabbedCategories =>
        _tabs.Where(t => t.Category.HasValue).Select(t => t.Category.Value);

    /// <summary>The caption drawn on each slot, in draw order.</summary>
    public IEnumerable<string> SlotNames =>
        _slots.Select(slot => slot.FindChild("SlotName", true, false) is Label label ? label.Text : "");

    /// <summary>
    /// Whether every drawn stack count has a colour of its own, so that it is readable on a pale swatch.
    /// </summary>
    public bool SlotCountsAreLegible =>
        _slots.All(slot => slot.FindChild("SlotCount", true, false) is not Label label ||
                           (label.HasThemeColorOverride("font_color") &&
                            label.GetThemeColor("font_color").Luminance < 0.3f &&
                            label.HasThemeColorOverride("font_outline_color")));

    /// <summary>
    /// Whether <see cref="MakeCountLegible"/> leaves a label alone when the scene has already given it a
    /// colour.
    /// </summary>
    public static bool CountColourDefersToTheScene()
    {
        var authored = new Color(0.85f, 0.15f, 0.1f);

        var probe = new Label();
        probe.AddThemeColorOverride("font_color", authored);

        MakeCountLegible(probe);

        var kept = probe.GetThemeColor("font_color").IsEqualApprox(authored);
        var leftAlone = !probe.HasThemeColorOverride("font_outline_color");
        probe.Free();

        return kept && leftAlone;
    }

    /// <summary>
    /// Where the caption, the stack count and the swatch land on a tile, in tile-local pixels. Measured on
    /// a synthetic tile, so that it does not depend on the authored scene.
    /// </summary>
    public static (Rect2 Caption, Rect2 Count, Rect2 Swatch) CaptionLayoutOnATile()
    {
        const float side = SlotTemplateSide;

        var tile = new Control { Name = "Probe", Size = new Vector2(side, side) };

        var swatch = new ColorRect { Name = "SlotSwatch" };
        tile.AddChild(swatch);
        swatch.SetAnchorsPreset(LayoutPreset.FullRect);
        swatch.OffsetLeft = SwatchInset;
        swatch.OffsetTop = SwatchInset;
        swatch.OffsetRight = -SwatchInset;
        swatch.OffsetBottom = -SwatchInset;

        var count = new Label { Name = "SlotCount" };
        tile.AddChild(count);
        count.SetAnchorsPreset(LayoutPreset.BottomRight);
        count.OffsetLeft = -44f;
        count.OffsetTop = -34f;
        count.OffsetRight = -8f;
        count.OffsetBottom = -6f;

        EnsureSlotNameOnTemplate(tile);

        var boxes = (
            Box(tile.FindChild("SlotName", true, false) as Control, side),
            Box(count, side),
            Box(swatch, side));

        tile.Free();
        return boxes;

        static Rect2 Box(Control control, float side)
        {
            if (control == null) return new Rect2();
            var left = control.AnchorLeft * side + control.OffsetLeft;
            var top = control.AnchorTop * side + control.OffsetTop;
            return new Rect2(left, top,
                             control.AnchorRight * side + control.OffsetRight - left,
                             control.AnchorBottom * side + control.OffsetBottom - top);
        }
    }

    /// <summary>The tile's authored side, from <c>SlotTemplate</c> in <c>InventoryPanel.tscn</c>.</summary>
    private const float SlotTemplateSide = 112f;

    /// <summary><c>SlotSwatch</c>'s authored inset inside the tile, all four sides.</summary>
    private const float SwatchInset = 11f;

    /// <summary>
    /// Height of the caption strip at the bottom of a tile. The swatch is shortened to make room for it.
    /// </summary>
    private const float CaptionBand = 40f;

    /// <summary>How far inside the swatch's corner the stack count sits.</summary>
    public const float CountInset = 5f;

    public override void _Ready()
    {
        _slotContainer = GetNode<Container>("%SlotContainer");
        _slotTemplate = GetNode<Control>("%SlotTemplate");
        _itemName = GetNode<Label>("%ItemName");
        _itemDescription = GetNode<Label>("%ItemDescription");
        _useButton = GetNode<Button>("%UseButton");
        _closeButton = GetNode<Button>("%CloseButton");

        _slotTemplate.Visible = false;

        // Optional in the scene; built here when it is missing.
        _equipButton = GetNodeOrNull<Button>("%EquipButton") ?? BuildEquipButtonBeside(_useButton);

        // The Set button is optional in the same way.
        _setButton = GetNodeOrNull<Button>("%SetButton")
                     ?? BuildButtonBeside(_equipButton ?? _useButton, "SetButton", "Set");

        // So are the tab strip and the slot captions.
        _tabStrip = GetNodeOrNull<Container>("%CategoryTabs") ?? BuildTabStripAboveTheGrid();
        EnsureSlotNameOnTemplate(_slotTemplate);

        _useButton.Pressed += OnUsePressed;
        if (_equipButton != null) _equipButton.Pressed += OnEquipPressed;
        if (_setButton != null) _setButton.Pressed += OnSetPressed;
        _closeButton.Pressed += Close;

        var bus = EventBus.Instance;
        if (bus != null)
        {
            bus.InventoryChanged += OnInventoryChanged;
            // The Use button depends on Vitality as well: a salve is refused at full health.
            bus.VitalityChanged += OnVitalityChanged;
        }

        Refresh();
    }

    public override void _ExitTree()
    {
        if (_useButton != null) _useButton.Pressed -= OnUsePressed;
        if (_equipButton != null) _equipButton.Pressed -= OnEquipPressed;
        if (_setButton != null) _setButton.Pressed -= OnSetPressed;
        if (_closeButton != null) _closeButton.Pressed -= Close;

        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.InventoryChanged -= OnInventoryChanged;
        bus.VitalityChanged -= OnVitalityChanged;
    }

    // ---- Opening and closing ---------------------------------------------

    /// <summary>Open the panel, catching up on any changes made while it was closed.</summary>
    public void Open()
    {
        if (_dirty) Refresh();
        Visible = true;
    }

    public void Close() => Visible = false;

    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    // ---- Building the grid -----------------------------------------------

    /// <summary>Rebuild every slot from the manager.</summary>
    private void Refresh()
    {
        if (_slotContainer == null || _slotTemplate == null) return;

        _dirty = false;

        // Removed before freeing, so that the container re-flows this frame.
        foreach (var slot in _slots)
        {
            _slotContainer.RemoveChild(slot);
            slot.QueueFree();
        }
        _slots.Clear();

        var inv = InventoryCraftingManager.Instance;
        if (inv == null)
        {
            RefreshTabs(null);
            RefreshDetail();
            return;
        }

        // Before the grid, because a tab that just emptied disappears and the filter falls back to All.
        RefreshTabs(inv);

        foreach (var (itemId, count) in Ordered(inv, _activeCategory))
        {
            var slot = (Control)_slotTemplate.Duplicate();
            slot.Name = $"Slot_{itemId}";
            slot.Visible = true;
            // Duplicated nodes have no owner, so %UniqueName does not resolve inside one.
            slot.MouseFilter = MouseFilterEnum.Stop;

            if (slot.FindChild("SlotSwatch", true, false) is ColorRect swatch)
                swatch.Color = inv.GetItem(itemId)?.PlaceholderColor ?? new Color("#6b7f5e");

            if (slot.FindChild("SlotCount", true, false) is Label countLabel)
            {
                countLabel.Text = count > 1 ? count.ToString() : "";
                MakeCountLegible(countLabel);
            }

            // The name goes on the tile, not only in the tooltip.
            if (slot.FindChild("SlotName", true, false) is Label nameLabel)
                nameLabel.Text = inv.DisplayNameOf(itemId);

            slot.TooltipText = inv.DisplayNameOf(itemId);

            var captured = itemId;
            slot.GuiInput += @event => OnSlotInput(@event, captured);

            _slotContainer.AddChild(slot);
            _slots.Add(slot);
        }

        // Clear the selection when its stack is used up.
        if (!string.IsNullOrEmpty(_selectedItemId) && !inv.Has(_selectedItemId))
            _selectedItemId = "";

        RefreshDetail();
    }

    /// <summary>
    /// A stable order, so that the grid does not reshuffle on every pickup: carried items first, then
    /// materials, with salves leading each group.
    /// </summary>
    private static IEnumerable<(string ItemId, int Count)> Ordered(
        InventoryCraftingManager inv, ItemCategory? only = null) =>
        inv.Stacks
           .Where(pair => pair.Value > 0)
           .Where(pair => only == null || CategoryOf(inv, pair.Key) == only.Value)
           .OrderByDescending(pair => InventoryCraftingManager.CountsAgainstSlots(
               inv.GetItem(pair.Key)?.Category ?? ItemCategory.Component))
           .ThenBy(pair => (int)(inv.GetItem(pair.Key)?.Category ?? ItemCategory.Component))
           .ThenBy(pair => inv.DisplayNameOf(pair.Key))
           .Select(pair => (pair.Key, pair.Value));

    /// <summary>The category of an item, with one fallback for items whose data failed to load.</summary>
    private static ItemCategory CategoryOf(InventoryCraftingManager inv, string itemId) =>
        inv.GetItem(itemId)?.Category ?? ItemCategory.Component;

    // ---- The tab strip ---------------------------------------------------

    /// <summary>The player-facing name for each category.</summary>
    private static string LabelFor(ItemCategory category) => category switch
    {
        ItemCategory.Component => "Materials",
        ItemCategory.Salve => "Salves",
        ItemCategory.Catalyst => "Catalysts",
        ItemCategory.Relic => "Tools",
        ItemCategory.Lore => "Lore",
        ItemCategory.Trap => "Traps",
        ItemCategory.Equipment => "Equipment",
        _ => category.ToString(),
    };

    /// <summary>The label on the tab that filters nothing.</summary>
    public const string AllTabLabel = "All";

    /// <summary>Rebuild the tabs from what is carried: All, then one per category present.</summary>
    private void RefreshTabs(InventoryCraftingManager inv)
    {
        if (_tabStrip == null) return;

        foreach (var (_, button) in _tabs)
        {
            _tabStrip.RemoveChild(button);
            button.QueueFree();
        }
        _tabs.Clear();

        var carried = inv == null
            ? new List<ItemCategory>()
            : inv.Stacks
                 .Where(pair => pair.Value > 0)
                 .Select(pair => CategoryOf(inv, pair.Key))
                 .Distinct()
                 .OrderBy(category => (int)category)
                 .ToList();

        // The filter cannot outlive its tab.
        if (_activeCategory.HasValue && !carried.Contains(_activeCategory.Value)) _activeCategory = null;

        AddTab(null, AllTabLabel);
        foreach (var category in carried) AddTab(category, LabelFor(category));
    }

    private void AddTab(ItemCategory? category, string label)
    {
        var button = new Button
        {
            Name = $"Tab_{category?.ToString() ?? AllTabLabel}",
            Text = label,
            // Drawn as pressed and not disabled, because a greyed tab would read as unavailable.
            ToggleMode = true,
            ButtonPressed = category.Equals(_activeCategory),
            FocusMode = FocusModeEnum.None,
        };

        button.Pressed += () => SelectTab(category);

        _tabStrip.AddChild(button);
        _tabs.Add((category, button));
    }

    /// <summary>Filter the grid to one category.</summary>
    private void SelectTab(ItemCategory? category)
    {
        _activeCategory = category;
        Refresh();
    }

    /// <summary>Select a tab without a mouse, for the verifier.</summary>
    public void DebugSelectTab(ItemCategory? category) => SelectTab(category);

    /// <summary>
    /// Add a tab strip above the grid when the scene has no <c>%CategoryTabs</c> of its own.
    /// </summary>
    private Container BuildTabStripAboveTheGrid()
    {
        if (_slotContainer == null) return null;

        Node child = _slotContainer;
        while (child.GetParent() is Control and not VBoxContainer) child = child.GetParent();

        if (child.GetParent() is not VBoxContainer column) return null;

        var strip = new HBoxContainer { Name = "CategoryTabs" };
        column.AddChild(strip);
        column.MoveChild(strip, child.GetIndex());

        return strip;
    }

    // ---- The detail column -----------------------------------------------

    private void RefreshDetail()
    {
        var inv = InventoryCraftingManager.Instance;
        var item = string.IsNullOrEmpty(_selectedItemId) ? null : inv?.GetItem(_selectedItemId);

        if (_itemName != null)
            _itemName.Text = item != null ? item.DisplayName : "Nothing selected";

        if (_itemDescription != null)
            _itemDescription.Text = item?.Description ?? "";

        // Ask the manager, so that the button and the action always agree.
        if (_useButton != null)
            _useButton.Disabled = item == null || inv?.CanUse(_selectedItemId) != true;

        // The same for Equip.
        var worn = item != null && inv != null && inv.EquippedIn(item.Slot) == item.Id;

        if (_equipButton != null)
        {
            _equipButton.Disabled = item == null || inv?.CanEquip(_selectedItemId) != true;

            // One button does both, because putting an item away is always allowed.
            _equipButton.Text = worn ? "Put away" : "Equip";
            if (worn) _equipButton.Disabled = false;
        }

        // Set depends on the room as well: with no creature here there is nothing to rig.
        if (_setButton != null)
        {
            var target = NavigationManager.Instance?.SoleCreatureHere();
            _setButton.Disabled = item == null || target == null ||
                                  EncounterManager.Instance?.CanRig(target.InstanceId, _selectedItemId) != true;
        }

        // Shown in the detail column, because a worn item still sits in its stack.
        if (_itemName != null && worn) _itemName.Text += "  (worn)";

        for (var i = 0; i < _slots.Count; i++)
        {
            var isSelected = _slots[i].Name.ToString() == $"Slot_{_selectedItemId}";
            _slots[i].Modulate = new Color(1f, 1f, 1f, isSelected ? 1f : UnselectedSlotAlpha);
        }
    }

    private void Select(string itemId)
    {
        _selectedItemId = itemId;
        RefreshDetail();
    }

    /// <summary>Select an item without a mouse, for the verifier.</summary>
    public void DebugSelect(string itemId) => Select(itemId);

    /// <summary>
    /// Press Set through its signal, as a click would. Returns false when there is no button.
    /// </summary>
    public bool DebugPressSet()
    {
        if (_setButton == null) return false;

        _setButton.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    // ---- Signals ----------------------------------------------------------

    private void OnSlotInput(InputEvent @event, string itemId)
    {
        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            Select(itemId);
    }

    private void OnUsePressed()
    {
        if (string.IsNullOrEmpty(_selectedItemId)) return;

        // The manager decides and reports any refusal. InventoryChanged then redraws this panel.
        InventoryCraftingManager.Instance?.UseItem(_selectedItemId);
    }

    /// <summary>Equip the selection, or put it away if it is already worn.</summary>
    private void OnEquipPressed()
    {
        var inv = InventoryCraftingManager.Instance;
        if (inv == null || string.IsNullOrEmpty(_selectedItemId)) return;

        var item = inv.GetItem(_selectedItemId);
        if (item == null) return;

        if (inv.EquippedIn(item.Slot) == item.Id) inv.Unequip(item.Slot);
        else inv.Equip(_selectedItemId);

        // Refresh now, because the button's label has to change even if the stack list did not.
        RefreshDetail();
    }

    /// <summary>
    /// Rig the selected trap on the creature on this screen. There is at most one, so no target picker is
    /// needed.
    /// </summary>
    private void OnSetPressed()
    {
        if (string.IsNullOrEmpty(_selectedItemId)) return;

        var target = NavigationManager.Instance?.SoleCreatureHere();
        if (target == null) return;

        EncounterManager.Instance?.Rig(target.InstanceId, _selectedItemId);
        RefreshDetail();
    }

    /// <summary>Give the stack count a readable colour, unless the scene already sets one.</summary>
    private static void MakeCountLegible(Label count)
    {
        if (count.HasThemeColorOverride("font_color")) return;

        count.AddThemeColorOverride("font_color", new Color(0.07f, 0.07f, 0.08f));
        count.AddThemeColorOverride("font_outline_color", new Color(0.93f, 0.92f, 0.88f, 0.85f));
        count.AddThemeConstantOverride("outline_size", 2);
    }

    /// <summary>
    /// Add a name caption across the bottom of every slot when <c>SlotTemplate</c> has no <c>SlotName</c>
    /// of its own.
    /// </summary>
    private static void EnsureSlotNameOnTemplate(Control template)
    {
        if (template == null || template.FindChild("SlotName", true, false) != null) return;

        var name = new Label
        {
            Name = "SlotName",
            MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            // Two lines and then an ellipsis, rather than clipping mid-word.
            MaxLinesVisible = 2,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };

        template.AddChild(name);

        // Make room for the caption: shorten the swatch, then narrow it to match so that it stays square.
        if (template.FindChild("SlotSwatch", true, false) is Control art)
            SquareTheSwatchAboveTheCaption(art, TileSide(template));

        // Bottom strip, anchored so it follows the tile if the scene resizes it.
        name.SetAnchorsPreset(LayoutPreset.BottomWide);
        name.OffsetLeft = 6f;
        name.OffsetTop = -CaptionBand;
        name.OffsetRight = -6f;
        name.OffsetBottom = -4f;

        name.AddThemeFontSizeOverride("font_size", 12);
        name.AddThemeColorOverride("font_color", new Color(0.97f, 0.96f, 0.93f));
        name.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        name.AddThemeConstantOverride("outline_size", 6);

        NudgeCountOntoTheSwatch(template);
    }

    /// <summary>
    /// The tile's side in pixels. Falls back to the authored constant, because <see cref="Control.Size"/>
    /// is zero before layout.
    /// </summary>
    private static float TileSide(Control template) =>
        template.Size.X > 0f ? template.Size.X : SlotTemplateSide;

    /// <summary>
    /// Shrink <c>SlotSwatch</c> to the largest square that fits above the caption, centred on the tile.
    /// </summary>
    private static void SquareTheSwatchAboveTheCaption(Control art, float side)
    {
        var top = art.AnchorTop * side + art.OffsetTop;
        var square = side - CaptionBand - top;
        if (square <= 0f) return;

        var left = Mathf.Round((side - square) * 0.5f);

        art.OffsetLeft = left - art.AnchorLeft * side;
        art.OffsetRight = left + square - art.AnchorRight * side;
        art.OffsetBottom = -CaptionBand;
    }

    /// <summary>Move <c>SlotCount</c> inside the swatch's bottom-right corner.</summary>
    private static void NudgeCountOntoTheSwatch(Control template)
    {
        if (template.FindChild("SlotCount", true, false) is not Label count) return;
        if (template.FindChild("SlotSwatch", true, false) is not Control swatch) return;

        var side = TileSide(template);
        var right = swatch.AnchorRight * side + swatch.OffsetRight;

        // Re-anchor to the top left, so that the offsets below are in tile pixels.
        count.SetAnchorsPreset(LayoutPreset.TopLeft);
        count.OffsetRight = right - CountInset;
        count.OffsetLeft = count.OffsetRight - 36f;
        // Measured from the swatch's own bottom edge, because that is what the eye compares it with.
        count.OffsetBottom = swatch.AnchorBottom * side + swatch.OffsetBottom - CountInset;
        count.OffsetTop = count.OffsetBottom - 26f;

        // Aligned so that the digits sit in the corner, however many there are.
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.VerticalAlignment = VerticalAlignment.Bottom;
    }

    /// <summary>Add a verb button beside an existing one when the scene does not have its own.</summary>
    private static Button BuildButtonBeside(Button sibling, string name, string text)
    {
        var parent = sibling?.GetParent();
        if (parent == null) return null;

        var button = new Button { Name = name, Text = text, Disabled = true };
        parent.AddChild(button);
        parent.MoveChild(button, sibling.GetIndex() + 1);

        return button;
    }

    /// <inheritdoc cref="BuildButtonBeside"/>
    private static Button BuildEquipButtonBeside(Button useButton) =>
        BuildButtonBeside(useButton, "EquipButton", "Equip");

    /// <summary>Rebuild now if the panel is open; otherwise let <see cref="Open"/> catch up.</summary>
    private void OnInventoryChanged()
    {
        if (Visible) Refresh();
        else _dirty = true;
    }

    private void OnVitalityChanged(float current, float max) => RefreshDetail();
}
