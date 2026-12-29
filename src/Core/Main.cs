using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Data;
using Unrendered.Dream;
using Unrendered.Managers;
using Unrendered.Save;
using Unrendered.Tools;
using Unrendered.UI;
using Unrendered.World;

namespace Unrendered.Core;

/// <summary>
/// Root of the running game. Owns the room view and the HUD, starts the first navigation once the autoloads
/// are ready, and hosts the debug keys.
/// </summary>
public partial class Main : Node
{
    private RoomView _roomView;
    private Hud _hud;
    private PocketHost _pockets;

    /// <summary>Hosts the 3D Dream scenes.</summary>
    public PocketHost Pockets => _pockets;

    public override void _Ready()
    {
        _roomView = GetNode<RoomView>("RoomView");
        _hud = GetNode<Hud>("Hud");

        // Sits above the Waking room view and below the HUD.
        _pockets = new PocketHost();
        AddChild(_pockets);
        MoveChild(_pockets, _hud.GetIndex());
        _pockets.Bind(_roomView);

        // Deferred so every autoload's _Ready (notably the room registry scan) has run.
        CallDeferred(nameof(StartGame));
    }

    private void StartGame()
    {
        if (NavigationManager.Instance?.GoToRoom(GameConfig.StartingRoomId) != true)
        {
            GD.PushError($"[Main] Could not enter starting room '{GameConfig.StartingRoomId}'.");

            // Quit with an error code; returning would leave a headless run hanging.
            if (Boot.VerifySlice) GetTree().Quit(1);
            return;
        }

        if (ResolveManager.Instance != null) ResolveManager.Instance.Active = true;

        // Safe ahead of a load, because ImportStacks clears the satchel first.
        InventoryCraftingManager.Instance?.GrantStartingKit();

        if (Boot.VerifySlice)
        {
            GetTree().Quit(SliceVerifier.Run(_roomView, _hud, _pockets));
            return;
        }

        if (Boot.VerifyContent)
        {
            GetTree().Quit(ContentReport.Run());
            return;
        }

        if (Boot.CaptureShots)
        {
            _ = ScreenshotTool.CaptureSlice(this, _hud);
            return;
        }

        EventBus.Instance?.EmitNotify("Cold. The track keeps going.");
    }

    // ---- Debug -----------------------------------------------------------

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event.IsEcho() || !@event.IsPressed()) return;

        // Routed through Hud, which decides which panels may be open together.
        if (@event.IsActionPressed("inventory"))
        {
            _hud?.ToggleSatchel();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("camp"))
        {
            // Return to camp. The HUD shows the reason when the player cannot leave.
            _hud?.ToggleCampMenu();
            GetViewport().SetInputAsHandled();
        }
        // Only swallowed when something is open, so cancel stays available otherwise.
        else if (@event.IsActionPressed("cancel") && _hud?.Inventory?.IsOpen == true)
        {
            _hud.Inventory.Close();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("cancel") && _hud?.Camp?.IsOpen == true)
        {
            _hud.Camp.Close();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("cancel") && _hud?.Crafting?.IsOpen == true)
        {
            _hud.Crafting.Close();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_panel"))
        {
            _hud.ToggleDebugPanel(_roomView);
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_cycle_entity"))
        {
            CycleEntityStates();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_pocket"))
        {
            TogglePocket();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_wound"))
        {
            // Uses Damage instead of setting the value, so it exercises the real path, including collapse
            // at zero.
            VitalityManager.Instance?.Damage(15f);
            EventBus.Instance?.EmitNotify("[debug] took a wound");
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_learn_all"))
        {
            LearnEveryCraftFamily();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_learn_verbs"))
        {
            LearnGrantableDreamVerbs();
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_save"))
        {
            if (SaveService.Save()) EventBus.Instance?.EmitNotify("Saved.");
            GetViewport().SetInputAsHandled();
        }
        else if (@event.IsActionPressed("debug_load"))
        {
            if (SaveService.Load()) EventBus.Instance?.EmitNotify("Loaded.");
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>
    /// Cross into the first registered Dream pocket, or come back out. Bound to F10 because the probe scene
    /// uses F4.
    /// </summary>
    private static void TogglePocket()
    {
        var pockets = PocketManager.Instance;
        if (pockets == null) return;

        if (pockets.InPocket)
        {
            var left = pockets.CurrentPocketId;
            pockets.Leave();
            EventBus.Instance?.EmitNotify($"[debug] left {left} — nothing taken, the way in is still there");
            return;
        }

        var target = DebugPocketToCrossInto(pockets);
        GD.Print($"[debug] pocket target: {(target == "" ? "none with a scene is open" : target)}");
        if (!string.IsNullOrEmpty(target) && pockets.Enter(target)) return;

        EventBus.Instance?.EmitNotify(pockets.Pockets.Count == 0
            ? "[debug] no pockets are registered"
            : "[debug] nothing to cross into — every pocket with a scene is taken, or you are mid-fight");
    }

    /// <summary>
    /// Which pocket <c>F10</c> crosses into, or <c>""</c> for none. Skips pockets with no 3D scene, which
    /// have no exit.
    /// </summary>
    internal static string DebugPocketToCrossInto(PocketManager pockets)
    {
        if (pockets == null) return "";

        foreach (var (id, pocket) in pockets.Pockets)
        {
            if (pocket is not { HasScene: true }) continue;
            if (pockets.InspectEnter(id) != PocketBlock.None) continue;
            return id;
        }

        return "";
    }

    /// <summary>Steps every entity in the current room one place along the state enum.</summary>
    private static void CycleEntityStates()
    {
        var room = NavigationManager.Instance?.CurrentRoom;
        var entities = EntityStateManager.Instance;
        if (room == null || entities == null) return;

        foreach (var placement in room.Entities)
        {
            if (placement?.Entity == null) continue;

            var next = entities.GetState(placement.InstanceId) switch
            {
                EntityState.Corrupted => EntityState.Severed,
                EntityState.Severed => EntityState.Purified,
                _ => EntityState.Corrupted,
            };
            entities.SetState(placement.InstanceId, next);
        }

        EventBus.Instance?.EmitNotify("[debug] cycled entity states");
    }

    /// <summary>
    /// Learns every blueprint any recipe asks for, so gated recipes can be tested before their pockets
    /// exist.
    /// </summary>
    private static void LearnEveryCraftFamily()
    {
        var inv = InventoryCraftingManager.Instance;
        if (inv == null) return;

        var learned = 0;
        foreach (var recipe in inv.Recipes.Values)
        {
            if (recipe == null || !recipe.NeedsBlueprint) continue;
            if (inv.Discover(recipe.RequiredBlueprintId)) learned++;
        }

        EventBus.Instance?.EmitNotify(learned == 0
            ? "[debug] every craft family was already known"
            : $"[debug] learned {learned} craft " + (learned == 1 ? "family" : "families"));
    }

    /// <summary>
    /// Grants every Dream verb a pocket can teach, so <c>PocketGate</c>s can be tested before any boss
    /// pocket exists.
    /// </summary>
    private void LearnGrantableDreamVerbs()
    {
        var world = WorldStateManager.Instance;
        if (world == null) return;

        var learned = 0;
        foreach (DreamVerb verb in System.Enum.GetValues<DreamVerb>())
        {
            if (verb == DreamVerb.None) continue;
            if (PocketManager.Holds(verb)) continue;

            world.SetFlag(Flags.VerbLearned(verb), true);
            learned++;
        }

        // Gates read their verb on entering the tree, so re-check them when one is granted mid-pocket.
        var reopened = learned == 0 ? 0 : PocketGate.ReapplyAll(GetTree()?.Root);

        EventBus.Instance?.EmitNotify(learned == 0
            ? "[debug] every Dream verb was already held"
            : $"[debug] learned {learned} Dream " + (learned == 1 ? "verb" : "verbs")
                + (reopened > 0 ? $", re-read {reopened} gate(s)" : ""));
    }
}
