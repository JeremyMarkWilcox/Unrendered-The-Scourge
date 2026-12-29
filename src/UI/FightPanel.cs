using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.UI;

/// <summary>
/// The fight screen. Opened and closed by <c>Hud</c> on the fight signals. It makes no decisions: every
/// button is one call into <see cref="EncounterManager"/>.
/// </summary>
public partial class FightPanel : Control
{
    private Label _title;
    private Label _condition;
    private Label _reading;
    private Label _rigStrip;
    private Container _verbContainer;
    private Button _verbTemplate;
    private Label _log;
    private Button _closeButton;

    /// <summary>
    /// The tint over the room behind the fight. Built by <see cref="BuildDim"/> when the scene has none.
    /// </summary>
    private ColorRect _dim;

    private string _instanceId = "";

    /// <summary>The verb buttons currently drawn, not counting the template.</summary>
    private readonly List<Button> _verbs = new();

    private readonly List<string> _verbLabels = new();

    /// <summary>The last few notify lines, newest last.</summary>
    private readonly List<string> _lines = new();

    private const int LogLines = 6;

    // ---- Readouts --------------------------------------------------------

    /// <summary>Whether the fight screen is up.</summary>
    public bool IsOpen => Visible;

    /// <summary>Which placement is being fought, as the panel has it, or "".</summary>
    public string OpponentId => _instanceId;

    /// <summary>The name across the top, as drawn.</summary>
    public string TitleText => _title?.Text ?? "";

    /// <summary>The condition word, as drawn.</summary>
    public string ConditionText => _condition?.Text ?? "";

    /// <summary>The weakness and damage line, as drawn.</summary>
    public string ReadingText => _reading?.Text ?? "";

    /// <summary>What is on the creature's sites, as drawn.</summary>
    public string RigText => _rigStrip?.Text ?? "";

    /// <summary>How many verb buttons are drawn, not counting the template.</summary>
    public int VerbCount => _verbs.Count;

    /// <summary>The transcript, as drawn.</summary>
    public string LogText => _log?.Text ?? "";

    /// <summary>The label on a drawn verb, or "" out of range.</summary>
    public string VerbLabelAt(int index) =>
        index >= 0 && index < _verbs.Count ? _verbs[index].Text : "";

    /// <summary>
    /// Whether the room behind the fight is tinted. Checks anchors and offsets, because <c>Size</c> is zero
    /// in a headless run.
    /// </summary>
    public bool DimsTheRoom =>
        _dim is { Visible: true } &&
        _dim.Color.A >= 0.4f &&
        Mathf.IsEqualApprox(_dim.AnchorRight, 1f) &&
        Mathf.IsEqualApprox(_dim.AnchorBottom, 1f) &&
        Mathf.IsZeroApprox(_dim.OffsetLeft) && Mathf.IsZeroApprox(_dim.OffsetTop) &&
        Mathf.IsZeroApprox(_dim.OffsetRight) && Mathf.IsZeroApprox(_dim.OffsetBottom);

    /// <summary>Whether the tint draws behind the fight. In front, it would grey out every verb.</summary>
    public bool DimDrawsBehindTheVerbs
    {
        get
        {
            if (_dim == null || _verbContainer == null) return false;

            Node branch = _verbContainer;
            while (branch.GetParent() != null && branch.GetParent() != this) branch = branch.GetParent();

            return branch.GetParent() == this && _dim.GetIndex() < branch.GetIndex();
        }
    }

    /// <summary>Whether the panel's theme gives it an opaque background.</summary>
    public bool DrawsOnSomethingOpaque =>
        Theme != null &&
        Theme.HasStylebox("panel", "PanelContainer") &&
        Theme.GetStylebox("panel", "PanelContainer") is StyleBoxFlat box &&
        box.BgColor.A >= 0.85f;

    public override void _Ready()
    {
        _title = Bind<Label>("Title");
        _condition = Bind<Label>("Condition");
        _reading = Bind<Label>("Reading");
        _rigStrip = Bind<Label>("RigStrip");
        _verbContainer = Bind<Container>("VerbContainer");
        _verbTemplate = Bind<Button>("VerbTemplate");
        _log = Bind<Label>("Log");
        _closeButton = Bind<Button>("CloseButton");

        // Optional in the scene; built here when it is missing.
        _dim = Bind<ColorRect>("Dim", optional: true) ?? BuildDim();

        if (_verbTemplate != null) _verbTemplate.Visible = false;
        if (_closeButton != null) _closeButton.Pressed += OnClosePressed;

        Visible = false;

        var bus = EventBus.Instance;
        if (bus != null)
        {
            bus.Notify += OnNotify;

            // The verb strip depends on the satchel: the strike names the equipped weapon, and each salve
            // is its own verb.
            bus.InventoryChanged += OnInventoryChanged;
        }
    }

    public override void _ExitTree()
    {
        if (_closeButton != null) _closeButton.Pressed -= OnClosePressed;

        var bus = EventBus.Instance;
        if (bus != null)
        {
            bus.Notify -= OnNotify;
            bus.InventoryChanged -= OnInventoryChanged;
        }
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

        if (!optional) GD.PushError($"[FightPanel] contract node '{name}' is missing.");
        return null;
    }

    // ---- Opening and closing ---------------------------------------------

    /// <summary>
    /// Open the screen for a fight. Refuses when the manager is not in a fight with that placement. Returns
    /// whether it opened.
    /// </summary>
    public bool Open(string instanceId)
    {
        var encounters = EncounterManager.Instance;
        if (encounters == null || !encounters.InFight || encounters.OpponentId != instanceId) return false;

        _instanceId = instanceId;
        _lines.Clear();

        Refresh();
        Visible = true;
        return true;
    }

    /// <summary>Hide the screen. This does not end the fight; only <c>Flee</c> does.</summary>
    public void Close()
    {
        Visible = false;
        _instanceId = "";
        _lines.Clear();
    }

    /// <summary>The close button flees. Hiding the screen instead would be a free escape.</summary>
    private void OnClosePressed() => EncounterManager.Instance?.Flee();

    // ---- Painting --------------------------------------------------------

    private void Refresh()
    {
        var encounters = EncounterManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        if (encounters == null || !encounters.InFight) return;

        var placement = NavigationManager.Instance?.FindPlacement(_instanceId);
        var data = placement?.Entity;
        var state = EntityStateManager.Instance?.GetState(_instanceId) ?? EntityState.Corrupted;

        if (_title != null)
            _title.Text = (data?.NameFor(state) ?? _instanceId).ToUpperInvariant();

        if (_condition != null && data != null)
            _condition.Text = CombatManager.Instance?.DescribeCondition(_instanceId, data) ?? "";

        if (_reading != null)
            _reading.Text = encounters.DescribeOpponent(_instanceId);

        if (_rigStrip != null)
        {
            var rig = encounters.RiggedAgainst(_instanceId);
            _rigStrip.Text = rig.Count == 0
                ? "Nothing set."
                : "Set: " + string.Join(", ", rig.Select(id => inv?.DisplayNameOf(id) ?? id));
        }

        RebuildVerbs();
        RefreshLog();
    }

    /// <summary>
    /// Rebuild the verb strip: the strike, each rigged trap that still needs a turn, each salve while the
    /// allowance holds, and flight.
    /// </summary>
    private void RebuildVerbs()
    {
        foreach (var button in _verbs)
        {
            _verbContainer?.RemoveChild(button);
            button.QueueFree();
        }
        _verbs.Clear();
        _verbLabels.Clear();

        var encounters = EncounterManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        if (encounters == null || _verbContainer == null || _verbTemplate == null) return;

        // Show the damage type on the button, so that the player can compare it with the creature's
        // weakness.
        var weapon = inv?.EquippedWeapon;
        var strikeType = weapon?.Deals ?? GameConfig.BareHandedType;
        var strikeWith = weapon != null ? inv.DisplayNameOf(weapon.Id) : "bare hands";
        AddVerb($"Strike — {strikeWith} ({EncounterManager.Words(strikeType)})", () => encounters.Strike());

        // Only traps that wait for a turn. The others fired when the fight started.
        foreach (var trapId in encounters.RiggedAgainst(_instanceId))
        {
            var trap = inv?.GetItem(trapId);
            if (trap == null || trap.TriggersItself) continue;

            var id = trapId;
            AddVerb($"Set off — {inv.DisplayNameOf(id)}", () => encounters.Trigger(id));
        }

        if (inv != null && encounters.SalvesUsed < GameConfig.SalveSlotsPerFight)
        {
            foreach (var pair in inv.Stacks.OrderBy(p => inv.DisplayNameOf(p.Key)))
            {
                if (pair.Value <= 0) continue;
                if (inv.GetItem(pair.Key)?.Category != ItemCategory.Salve) continue;

                var id = pair.Key;
                AddVerb($"Treat — {inv.DisplayNameOf(id)}", () => encounters.Treat(id));
            }
        }

        AddVerb("Break off", () => encounters.Flee());
    }

    private void AddVerb(string label, System.Action action)
    {
        var button = (Button)_verbTemplate.Duplicate();
        button.Name = $"Verb_{_verbs.Count}";
        button.Visible = true;
        button.Text = label;

        // Repaint after acting, because one press can change the condition, the rig, the bars and the
        // transcript.
        button.Pressed += () =>
        {
            action();
            if (Visible) Refresh();
        };

        _verbContainer.AddChild(button);
        _verbs.Add(button);
        _verbLabels.Add(label);
    }

    private void RefreshLog()
    {
        if (_log == null) return;
        _log.Text = string.Join("\n", _lines);
    }

    /// <summary>The fight's transcript, taken from the same <c>Notify</c> line the HUD shows.</summary>
    private void OnNotify(string text)
    {
        if (!Visible || string.IsNullOrEmpty(text)) return;

        _lines.Add(text);
        while (_lines.Count > LogLines) _lines.RemoveAt(0);

        RefreshLog();

        // Deferred, because these lines arrive inside a button's own handler and a repaint frees that
        // button.
        Callable.From(RepaintIfLive).CallDeferred();
    }

    /// <summary>
    /// The satchel changed, so the verb strip is stale. Deferred for the same reason as
    /// <see cref="OnNotify"/>.
    /// </summary>
    private void OnInventoryChanged()
    {
        SatchelSignalsSeen++;
        Callable.From(RepaintIfLive).CallDeferred();
    }

    private void RepaintIfLive()
    {
        if (!Visible || string.IsNullOrEmpty(_instanceId)) return;
        if (EncounterManager.Instance?.InFight != true) return;

        Refresh();
    }

    // ---- For the verifier ------------------------------------------------

    /// <summary>Press a verb by index, through the same handler a click uses.</summary>
    public bool DebugPressVerb(int index)
    {
        if (index < 0 || index >= _verbs.Count) return false;

        _verbs[index].EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    /// <summary>
    /// How many times the satchel has told this panel it changed. Lets the verifier prove that the
    /// subscription exists.
    /// </summary>
    public int SatchelSignalsSeen { get; private set; }

    /// <summary>
    /// Repaint now, because the normal repaint is deferred and the verifier never yields a frame.
    /// </summary>
    public void DebugRepaintNow() => RepaintIfLive();

    /// <summary>
    /// Press the first verb whose label contains <paramref name="fragment"/>, case-insensitively.
    /// </summary>
    public bool DebugPressVerbNamed(string fragment)
    {
        if (string.IsNullOrEmpty(fragment)) return false;

        for (var i = 0; i < _verbs.Count; i++)
            if (_verbs[i].Text.Contains(fragment, System.StringComparison.OrdinalIgnoreCase))
                return DebugPressVerb(i);

        return false;
    }

    /// <summary>
    /// Strike until the fight ends and return how many turns it took, or 0 if it did not end within
    /// <paramref name="cap"/>.
    /// </summary>
    public int DebugStrikeUntilDone(int cap = 40)
    {
        var encounters = EncounterManager.Instance;
        if (encounters == null || !encounters.InFight) return 0;

        for (var i = 0; i < cap; i++)
        {
            var turns = encounters.TurnNumber;
            if (!DebugPressVerbNamed("Strike")) return 0;
            if (!encounters.InFight) return turns + 1;
        }

        return 0;
    }

    // ---- Fallback layout -------------------------------------------------

    /// <summary>
    /// Builds the layout in code while <c>scenes/ui/FightPanel.tscn</c> does not exist. That scene must use
    /// the same node names.
    /// </summary>
    public static FightPanel BuildFallback()
    {
        var panel = new FightPanel
        {
            Name = "FightPanel",
            MouseFilter = MouseFilterEnum.Stop,
        };
        panel.SetAnchorsPreset(LayoutPreset.FullRect);

        // The shared theme, so that this panel matches the authored ones.
        panel.Theme = ResourceLoader.Load<Theme>(PanelThemePath);

        var backing = new PanelContainer { Name = "Backing" };

        // Centred with symmetric offsets, because the fight is what the player should be looking at.
        backing.SetAnchorsPreset(LayoutPreset.Center);
        backing.OffsetLeft = -300f;
        backing.OffsetTop = -260f;
        backing.OffsetRight = 300f;
        backing.OffsetBottom = 260f;

        panel.AddChild(backing);

        var column = new VBoxContainer { Name = "Column" };
        backing.AddChild(column);

        column.AddChild(new Label { Name = "Title", Text = "" });
        column.AddChild(new Label { Name = "Condition", Text = "" });
        column.AddChild(new Label
        {
            Name = "Reading",
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(440f, 0f),
        });
        column.AddChild(new Label { Name = "RigStrip", Text = "" });

        var verbs = new VBoxContainer { Name = "VerbContainer" };
        column.AddChild(verbs);

        // The template sits inside the container it fills, so duplicates land beside it.
        verbs.AddChild(new Button { Name = "VerbTemplate", Text = "" });

        column.AddChild(new Label
        {
            Name = "Log",
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(440f, 0f),
        });
        // Shown as a ✕, because the verb strip already has a button for this action.
        column.AddChild(new Button { Name = "CloseButton", Text = "✕" });

        return panel;
    }

    /// <summary>The theme the authored panels use.</summary>
    private const string PanelThemePath = "res://scenes/ui/PanelTheme.tres";

    /// <summary>Put a tint over the room when the scene has no <c>Dim</c> of its own.</summary>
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

        // First, so that everything already in the tree draws over it.
        MoveChild(dim, 0);

        return dim;
    }
}
