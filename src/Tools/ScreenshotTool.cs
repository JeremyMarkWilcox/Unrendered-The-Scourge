using System.Linq;
using System.Threading.Tasks;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;
using Unrendered.UI;
using Unrendered.World;

namespace Unrendered.Tools;

/// <summary>
/// Walks part of the game and captures a frame at each step, so that visual changes can be checked quickly.
/// Needs a real window. Run with <c>godot --path . -- --shots</c>.
/// </summary>
public static class ScreenshotTool
{
    public const string OutputDir = "res://.shots";

    /// <summary>
    /// The screen for the first three shots, and the creature on it. The Hunter takes full damage from bare
    /// hands and dies before the player does.
    /// </summary>
    private const string FightRoom = "ch1_deadfall";
    private const string Quarry = "ch1.hunter_01";

    public static async Task CaptureSlice(Node host, Hud hud)
    {
        DirAccess.MakeDirRecursiveAbsolute(OutputDir);

        // One screen, before and after a fight.
        ClearCaption();
        NavigationManager.Instance.GoToRoom(FightRoom);

        await Settle(host, 20);
        await Shot(host, "01_waking_corrupted");

        // -- The fight screen --
        ClearCaption();
        InteractionService.ActivateEntity(Quarry);
        await Settle(host, 30);
        await Shot(host, "02_fight_screen");

        if (EncounterManager.Instance?.InFight != true)
            GD.PushWarning($"[ScreenshotTool] clicking {Quarry} opened no fight — beat 02 is the room");

        // Finish the body; the screen cleanses with it.
        var blows = 0;
        while (EncounterManager.Instance is { InFight: true } fight && blows++ < 40) fight.Strike();

        if (EncounterManager.Instance?.InFight == true)
            GD.PushWarning($"[ScreenshotTool] {Quarry} outlasted {blows} bare-handed blows — beat 03 is a "
                + "fight in progress, not a purified screen");
        else if (NavigationManager.Instance.CurrentRoomId != FightRoom)
            GD.PushWarning("[ScreenshotTool] finishing the body cost the fight — beat 03 is shooting "
                + $"'{NavigationManager.Instance.CurrentRoomId}', which is wherever the respawn landed");
        else if (EntityStateManager.Instance?.GetState(Quarry) != EntityState.Purified)
            GD.PushWarning($"[ScreenshotTool] the fight ended but {Quarry} is "
                + $"{EntityStateManager.Instance?.GetState(Quarry)} — beat 03 is misnamed");

        await Settle(host, 60);
        await Shot(host, "03_purified");

        // -- The satchel --
        ClearCaption();
        Activate("ch1_deadfall_pitch");

        var inv = InventoryCraftingManager.Instance;
        inv?.AddItem("mat_cairnstone", 12);
        inv?.AddItem("mat_tallow", 3);
        inv?.AddItem("herb_bitterroot", 7);
        inv?.AddItem("brew_corrosive_draught", 2);
        inv?.AddItem("salve_deepmend");
        inv?.AddItem("catalyst_ashincense");
        inv?.AddItem("tool_pry_bar");
        inv?.AddItem("trap_snare", 2);
        inv?.AddItem("armour_tanners_coat");

        if (hud?.Inventory == null) GD.PushWarning("[ScreenshotTool] no satchel to open — beat 04 is the room");
        else
        {
            hud.Inventory.Open();
            await Settle(host, 10);
            hud.Inventory.DebugSelect("mat_tallow");
        }

        await Settle(host, 30);
        await Shot(host, "04_satchel");

        hud?.Inventory?.Close();
        await Settle(host, 10);

        // -- The mend cue on corrupted and cleansed ground --
        ClearCaption();
        NavigationManager.Instance.GoToRoom("ch1_fern_gully");
        await Settle(host, 20);
        await Shot(host, "05_blight_on_corrupted_ground");

        ClearCaption();
        var blight = NavigationManager.Instance.CurrentRoom?.Hotspots
            .FirstOrDefault(h => h is { Kind: HotspotKind.Mend });

        if (blight == null) GD.PushWarning("[ScreenshotTool] no blight on ch1_fern_gully");
        else MendManager.Mend(blight);

        // Cleansing is per screen and this one also holds a creature, so mending alone leaves it grey.
        var room = NavigationManager.Instance.CurrentRoom;
        foreach (var placement in room?.Entities ?? new Godot.Collections.Array<EntityPlacement>())
            if (!string.IsNullOrEmpty(placement?.InstanceId))
                EntityStateManager.Instance.Purify(placement.InstanceId);

        MendManager.Reevaluate(room);
        await Settle(host, 60);
        await Shot(host, "06_blight_on_cleansed_ground");

        // -- The station cue on corrupted and cleansed ground --
        ClearCaption();
        NavigationManager.Instance.GoToRoom("ch2_smithy");
        await Settle(host, 20);
        await Shot(host, "07_station_on_corrupted_ground");

        // Purify the bodies and mend the blights, because a screen needs both to be cleansed.
        ClearCaption();
        var smithy = NavigationManager.Instance.CurrentRoom;
        foreach (var placement in smithy?.Entities ?? new Godot.Collections.Array<EntityPlacement>())
            if (!string.IsNullOrEmpty(placement?.InstanceId))
                EntityStateManager.Instance.Purify(placement.InstanceId);

        foreach (var h in smithy?.Hotspots ?? new Godot.Collections.Array<HotspotData>())
            if (h is { Kind: HotspotKind.Mend })
                MendManager.Mend(h);

        MendManager.Reevaluate(smithy);
        await Settle(host, 60);
        await Shot(host, "08_station_on_cleansed_ground");

        GD.Print("[ScreenshotTool] done");
        host.GetTree().Quit();
    }

    // ---- Helpers ---------------------------------------------------------

    private static HotspotData Find(string hotspotId) =>
        NavigationManager.Instance.CurrentRoom?.Hotspots
            .FirstOrDefault(h => h != null && h.Id == hotspotId);

    private static void Activate(string hotspotId)
    {
        var data = Find(hotspotId);
        if (data == null) GD.PushWarning($"[ScreenshotTool] no hotspot '{hotspotId}'");
        else InteractionService.ActivateHotspot(data);
    }

    private static void Walk(string targetRoomId)
    {
        var door = NavigationManager.Instance.CurrentRoom?.Hotspots.FirstOrDefault(
            h => h != null && h.Kind == HotspotKind.Navigate && h.TargetRoomId == targetRoomId);

        if (door == null) GD.PushWarning($"[ScreenshotTool] no door to '{targetRoomId}'");
        else InteractionService.ActivateHotspot(door);
    }

    private static async Task Settle(Node host, int frames)
    {
        for (var i = 0; i < frames; i++)
            await host.ToSignal(host.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>Clear the caption, so that a shot only shows text its own actions produced.</summary>
    private static void ClearCaption() => EventBus.Instance?.EmitNotify("");

    private static async Task Shot(Node host, string name)
    {
        await host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

        var image = host.GetViewport().GetTexture().GetImage();
        var path = $"{OutputDir}/{name}.png";

        var err = image.SavePng(path);
        GD.Print(err == Error.Ok
            ? $"[ScreenshotTool] {path}"
            : $"[ScreenshotTool] FAILED {path}: {err}");
    }
}
