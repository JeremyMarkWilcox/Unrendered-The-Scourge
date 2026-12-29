using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;
using Unrendered.World;

namespace Unrendered.UI;

/// <summary>
/// The HUD: location, realm, Resolve and Vitality, the hover label and the last message. It also owns the
/// panels and decides which of them may be open together.
/// </summary>
public partial class Hud : CanvasLayer
{
    private Label _roomLabel;
    private Label _realmLabel;
    private Label _hoverLabel;
    private Label _notifyLabel;
    private ResolveMeter _resolve;
    private VitalityMeter _vitality;
    private VBoxContainer _poolColumn;
    private VBoxContainer _resolveGroup;
    private VBoxContainer _vitalityGroup;
    private DebugPanel _debug;
    private InventoryPanel _inventory;
    private MendPanel _mend;
    private FightPanel _fight;
    private CampPanel _camp;
    private CraftingPanel _crafting;

    private float _notifyTimer;
    private const float NotifyHoldSeconds = 5f;

    /// <summary>Opacity of the pool that cannot currently change.</summary>
    private const float InertPoolAlpha = 0.45f;

    /// <summary>The room name on screen.</summary>
    public string DisplayedRoomName => _roomLabel?.Text ?? "";

    /// <summary>The satchel panel, or null if its scene failed to load.</summary>
    public InventoryPanel Inventory => _inventory;

    /// <summary>The mending board, or null if its scene failed to load.</summary>
    public MendPanel Mend => _mend;

    /// <summary>The fight screen. Never null, because it falls back to a code-built layout.</summary>
    public FightPanel Fight => _fight;

    /// <summary>The camp menu. Never null, because it falls back to a code-built layout.</summary>
    public CampPanel Camp => _camp;

    /// <summary>The journal. Never null, because it falls back to a code-built layout.</summary>
    public CraftingPanel Crafting => _crafting;

    /// <summary>Opacity of the Vitality caption and bar as drawn.</summary>
    public float VitalityOpacity => _vitalityGroup?.Modulate.A ?? 1f;

    /// <summary>Opacity of the Resolve caption and bar as drawn.</summary>
    public float ResolveOpacity => _resolveGroup?.Modulate.A ?? 1f;

    /// <summary>Which pool is drawn on top: "RESOLVE" or "VITALITY". Reads the caption on screen.</summary>
    public string TopPoolLabel =>
        _poolColumn?.GetChildCount() > 0 && _poolColumn.GetChild(0) is VBoxContainer top &&
        top.GetChildCount() > 0 && top.GetChild(0) is Label caption
            ? caption.Text
            : "";

    public override void _Ready()
    {
        Layer = 10;
        BuildUi();

        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.RoomEntered += OnRoomEntered;
        bus.RealmChanged += OnRealmChanged;
        bus.HoverTargetChanged += OnHoverTargetChanged;
        bus.Notify += OnNotify;
        bus.ItemAcquired += OnItemAcquired;
        bus.PocketEntered += OnPocketEntered;
        bus.PocketLeft += OnPocketLeft;
        bus.MendRequested += OnMendRequested;
        bus.CraftingRequested += OnCraftingRequested;
        bus.FightStarted += OnFightStarted;
        bus.FightEnded += OnFightEnded;

        OnRealmChanged((int)(RealmTransitionManager.Instance?.CurrentRealm ?? GameRealm.Waking));
        RefreshPools();
    }

    public override void _ExitTree()
    {
        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.RoomEntered -= OnRoomEntered;
        bus.RealmChanged -= OnRealmChanged;
        bus.HoverTargetChanged -= OnHoverTargetChanged;
        bus.Notify -= OnNotify;
        bus.ItemAcquired -= OnItemAcquired;
        bus.PocketEntered -= OnPocketEntered;
        bus.PocketLeft -= OnPocketLeft;
        bus.MendRequested -= OnMendRequested;
        bus.CraftingRequested -= OnCraftingRequested;
        bus.FightStarted -= OnFightStarted;
        bus.FightEnded -= OnFightEnded;
    }

    // ---- Construction ----------------------------------------------------

    private void BuildUi()
    {
        var root = new Control
        {
            Name = "HudRoot",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        // -- Top left: location and realm --
        var topLeft = new VBoxContainer { Name = "TopLeft", MouseFilter = Control.MouseFilterEnum.Ignore };
        topLeft.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        topLeft.Position = new Vector2(40, 32);
        root.AddChild(topLeft);

        _roomLabel = MakeLabel("", 30, new Color("#e6dfd2"));
        topLeft.AddChild(_roomLabel);

        _realmLabel = MakeLabel("", 20, new Color("#9aa6b2"));
        topLeft.AddChild(_realmLabel);

        // -- Top right: the two pools. See RefreshPools --
        _poolColumn = new VBoxContainer { Name = "Pools", MouseFilter = Control.MouseFilterEnum.Ignore };
        _poolColumn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _poolColumn.Position = new Vector2(-460, 32);
        _poolColumn.Alignment = BoxContainer.AlignmentMode.End;
        root.AddChild(_poolColumn);

        _resolve = new ResolveMeter { Name = "ResolveMeter" };
        _resolveGroup = MakePoolGroup("ResolveGroup", "RESOLVE", new Color("#9aa6b2"), _resolve);
        _poolColumn.AddChild(_resolveGroup);

        _vitality = new VitalityMeter { Name = "VitalityMeter" };
        _vitalityGroup = MakePoolGroup("VitalityGroup", "VITALITY", new Color("#a89a8c"), _vitality);
        _poolColumn.AddChild(_vitalityGroup);

        RefreshPools();

        // -- Bottom centre: hover target and notifications --
        var bottom = new VBoxContainer { Name = "Bottom", MouseFilter = Control.MouseFilterEnum.Ignore };
        bottom.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        bottom.Position = new Vector2(0, -150);
        bottom.Alignment = BoxContainer.AlignmentMode.Center;
        root.AddChild(bottom);

        _notifyLabel = MakeLabel("", 26, new Color("#e6dfd2"));
        _notifyLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _notifyLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _notifyLabel.CustomMinimumSize = new Vector2(0, 70);
        bottom.AddChild(_notifyLabel);

        _hoverLabel = MakeLabel("", 24, new Color("#f2e4c4"));
        _hoverLabel.HorizontalAlignment = HorizontalAlignment.Center;
        bottom.AddChild(_hoverLabel);

        // -- Controls reminder --
        var hint = MakeLabel(
            "[I] satchel   [C] camp   [F3] debug   [F5] save   [F9] load   "
            + "[F6] learn   [F10] pocket   [F11] verbs",
                             16, new Color(0.62f, 0.62f, 0.66f, 0.65f));
        hint.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        hint.Position = new Vector2(40, -44);
        root.AddChild(hint);

        _debug = new DebugPanel { Name = "DebugPanel", Visible = false };
        root.AddChild(_debug);

        // Added last, so that the panels draw over the rest of the HUD. Each scene load is checked on its
        // own.
        var inventoryScene = ResourceLoader.Load<PackedScene>("res://scenes/ui/InventoryPanel.tscn");
        if (inventoryScene == null)
        {
            GD.PushError("Hud: could not load InventoryPanel.tscn — the satchel will not open.");
        }
        else
        {
            _inventory = inventoryScene.Instantiate<InventoryPanel>();
            root.AddChild(_inventory);
        }

        // Above the satchel.
        var mendScene = ResourceLoader.Load<PackedScene>("res://scenes/ui/MendPanel.tscn");
        if (mendScene == null)
        {
            GD.PushError("Hud: could not load MendPanel.tscn — no blight in the game can be mended.");
        }
        else
        {
            _mend = mendScene.Instantiate<MendPanel>();
            root.AddChild(_mend);
        }

        // The journal, above the satchel and the mending board. Uses its code-built layout when there is no
        // scene.
        const string craftingScenePath = "res://scenes/ui/CraftingPanel.tscn";
        var craftingScene = ResourceLoader.Exists(craftingScenePath)
            ? ResourceLoader.Load<PackedScene>(craftingScenePath)
            : null;

        _crafting = craftingScene != null
            ? craftingScene.Instantiate<CraftingPanel>()
            : CraftingPanel.BuildFallback();
        root.AddChild(_crafting);

        // Above the other panels, because the fight has to stay readable.
        const string fightScenePath = "res://scenes/ui/FightPanel.tscn";
        var fightScene = ResourceLoader.Exists(fightScenePath)
            ? ResourceLoader.Load<PackedScene>(fightScenePath)
            : null;

        // Added before the fight screen, so that the fight draws over it.
        const string campScenePath = "res://scenes/ui/CampPanel.tscn";
        var campScene = ResourceLoader.Exists(campScenePath)
            ? ResourceLoader.Load<PackedScene>(campScenePath)
            : null;

        _camp = campScene != null ? campScene.Instantiate<CampPanel>() : CampPanel.BuildFallback();
        root.AddChild(_camp);

        _fight = fightScene != null ? fightScene.Instantiate<FightPanel>() : FightPanel.BuildFallback();
        root.AddChild(_fight);
    }

    /// <summary>A caption above its bar, grouped so that both can be moved and faded together.</summary>
    private static VBoxContainer MakePoolGroup(string name, string caption, Color colour, Control meter)
    {
        var group = new VBoxContainer { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore };

        var label = MakeLabel(caption, 18, colour);
        label.HorizontalAlignment = HorizontalAlignment.Right;
        group.AddChild(label);
        group.AddChild(meter);

        return group;
    }

    /// <summary>
    /// Puts the pool that can currently change on top and fades the other: Resolve inside the Dream,
    /// Vitality everywhere else.
    /// </summary>
    private void RefreshPools()
    {
        if (_poolColumn == null) return;

        var inDreamRun = PocketManager.InsideTheDream;

        _poolColumn.MoveChild(inDreamRun ? _resolveGroup : _vitalityGroup, 0);

        _vitalityGroup.Modulate = new Color(1f, 1f, 1f, inDreamRun ? InertPoolAlpha : 1f);
        _resolveGroup.Modulate = Colors.White;
    }

    private static Label MakeLabel(string text, int size, Color colour)
    {
        var label = new Label
        {
            Text = text,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", colour);
        label.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.85f));
        label.AddThemeConstantOverride("shadow_offset_x", 2);
        label.AddThemeConstantOverride("shadow_offset_y", 2);
        label.AddThemeConstantOverride("shadow_outline_size", 3);
        return label;
    }

    // ---- Signals ---------------------------------------------------------

    private void OnRoomEntered(string roomId)
    {
        // An earlier subscriber may have navigated again, so check the current room.
        if (NavigationManager.Instance?.CurrentRoomId != roomId) return;

        var room = NavigationManager.Instance?.GetRoom(roomId);
        _roomLabel.Text = room != null && !string.IsNullOrEmpty(room.DisplayName)
            ? room.DisplayName
            : roomId;
    }

    private void OnRealmChanged(int realm)
    {
        var dream = (GameRealm)realm == GameRealm.Dream;
        _realmLabel.Text = dream ? "PIXEL REALM" : "WAKING WORLD";
        _realmLabel.AddThemeColorOverride("font_color",
            dream ? new Color("#c9a2e0") : new Color("#9aa6b2"));
    }

    private void OnHoverTargetChanged(string label, string verb)
    {
        if (string.IsNullOrEmpty(label) && string.IsNullOrEmpty(verb))
        {
            _hoverLabel.Text = "";
            return;
        }

        _hoverLabel.Text = string.IsNullOrEmpty(verb) ? label : $"{verb} — {label}";
    }

    private void OnNotify(string text)
    {
        _notifyLabel.Text = text;
        _notifyLabel.Modulate = Colors.White;
        _notifyTimer = NotifyHoldSeconds;
    }

    private void OnItemAcquired(string itemId, int amount) { /* reserved for an inventory flash */ }

    private void OnHeistStarted(string heistId) => RefreshPools();

    private void OnHeistEnded(string heistId, int outcome) => RefreshPools();

    /// <summary>Shows the pocket's name where the room name goes.</summary>
    private void OnPocketEntered(string pocketId)
    {
        var pocket = PocketManager.Instance?.GetPocket(pocketId);

        _roomLabel.Text = string.IsNullOrEmpty(pocket?.DisplayName) ? pocketId : pocket.DisplayName;
        _hoverLabel.Text = "";

        RefreshPools();
    }

    /// <summary>The room label updates when the room itself is entered.</summary>
    private void OnPocketLeft(string pocketId, bool completed) => RefreshPools();

    /// <summary>Opens the mending board, closing the satchel first.</summary>
    private void OnMendRequested(HotspotData blight)
    {
        if (_inventory != null) _inventory.Visible = false;
        _crafting?.Close();
        _mend?.Open(blight);
    }

    /// <summary>Opens the journal at the bench or station that was clicked.</summary>
    private void OnCraftingRequested(string stationId)
    {
        if (_inventory != null) _inventory.Visible = false;
        _camp?.Close();
        _mend?.Close();
        _crafting?.Open(stationId);
    }

    /// <summary>Opens the fight screen, closing the other panels first.</summary>
    private void OnFightStarted(string instanceId)
    {
        if (_inventory != null) _inventory.Visible = false;
        _camp?.Close();
        _crafting?.Close();
        _fight?.Open(instanceId);
    }

    /// <summary>The fight ended, however it went.</summary>
    private void OnFightEnded(string instanceId) => _fight?.Close();

    // ---- The two panels a key opens -------------------------------------

    /// <summary>
    /// Open or shut the satchel. Closes the camp menu first, and refuses during a fight. Returns whether it
    /// is now open.
    /// </summary>
    public bool ToggleSatchel()
    {
        if (_inventory == null) return false;

        if (_inventory.IsOpen)
        {
            _inventory.Close();
            return false;
        }

        if (EncounterManager.Instance?.InFight == true)
        {
            EventBus.Instance?.EmitNotify("No time to be rummaging. Deal with this first.");
            return false;
        }

        _camp?.Close();
        _crafting?.Close();
        _inventory.Open();
        return true;
    }

    /// <summary>
    /// Open or shut the camp menu, closing the satchel first. Returns whether it is now open.
    /// </summary>
    public bool ToggleCampMenu()
    {
        if (_camp == null) return false;

        if (_camp.IsOpen)
        {
            _camp.Close();
            return false;
        }

        if (_inventory != null) _inventory.Visible = false;
        _crafting?.Close();
        return _camp.Open();
    }

    public override void _Process(double delta)
    {
        if (_notifyTimer <= 0f) return;

        _notifyTimer -= (float)delta;
        if (_notifyTimer < 1f)
            _notifyLabel.Modulate = new Color(1, 1, 1, Mathf.Max(_notifyTimer, 0f));
    }

    // ---- Debug -----------------------------------------------------------

    public void ToggleDebugPanel(RoomView roomView)
    {
        _debug.Visible = !_debug.Visible;
        if (roomView != null) roomView.ShowHotspotOutlines = _debug.Visible;
    }
}
