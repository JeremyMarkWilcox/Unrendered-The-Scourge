using System.Collections.Generic;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// Owns being inside a Dream pocket: which one, what it grants, and where the player returns to.
/// <c>PocketHost</c> loads the actual scene.
/// </summary>
public partial class PocketManager : Node
{
    public static PocketManager Instance { get; private set; }

    private readonly Dictionary<string, PocketData> _pockets = new();

    /// <summary>The pocket the player is inside, or null.</summary>
    public PocketData Current { get; private set; }

    /// <summary>Whether the player is inside a pocket right now.</summary>
    public bool InPocket => Current != null;

    /// <summary>Id of the current pocket, or "".</summary>
    public string CurrentPocketId => Current?.Id ?? "";

    /// <summary>The Waking screen to return the player to. Remembered on entry.</summary>
    public string ReturnRoomId { get; private set; } = "";

    /// <summary>
    /// Whether the player is inside the Dream. Every system that behaves differently there asks this.
    /// </summary>
    public static bool InsideTheDream =>
        Instance is { InPocket: true };

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready() => LoadPocketRegistry();

    // ---- Registry --------------------------------------------------------

    private void LoadPocketRegistry()
    {
        _pockets.Clear();

        using var dir = DirAccess.Open(GameConfig.PocketDataDir);
        if (dir == null)
        {
            // Not an error: a project with no pockets authored yet is valid.
            GD.Print($"[Pockets] No pocket directory at {GameConfig.PocketDataDir}");
            return;
        }

        dir.ListDirBegin();
        for (var file = dir.GetNext(); file != ""; file = dir.GetNext())
        {
            if (dir.CurrentIsDir()) continue;

            var name = file.EndsWith(".remap") ? file[..^6] : file;
            if (!name.EndsWith(".tres")) continue;

            var pocket = GD.Load<PocketData>($"{GameConfig.PocketDataDir}/{name}");
            if (pocket == null)
            {
                GD.PushWarning($"[Pockets] Failed to load pocket resource: {name}");
                continue;
            }

            if (string.IsNullOrEmpty(pocket.Id))
            {
                GD.PushWarning($"[Pockets] Pocket resource {name} has a blank Id; skipping.");
                continue;
            }

            if (_pockets.ContainsKey(pocket.Id))
            {
                GD.PushWarning($"[Pockets] Duplicate pocket Id '{pocket.Id}' in {name}.");
                continue;
            }

            _pockets[pocket.Id] = pocket;
        }
        dir.ListDirEnd();

        GD.Print($"[Pockets] Registered {_pockets.Count} pocket(s): {string.Join(", ", _pockets.Keys)}");
    }

    public PocketData GetPocket(string pocketId)
    {
        if (string.IsNullOrEmpty(pocketId)) return null;
        return _pockets.TryGetValue(pocketId, out var p) ? p : null;
    }

    public IReadOnlyDictionary<string, PocketData> Pockets => _pockets;

    /// <summary>Register a pocket built in code. For the verifier only.</summary>
    public void DebugRegisterPocket(PocketData pocket)
    {
        if (pocket == null || string.IsNullOrEmpty(pocket.Id)) return;
        _pockets[pocket.Id] = pocket;
    }

    // ---- Entry checks ----------------------------------------------------

    /// <summary>
    /// Why <see cref="Enter"/> would refuse. Refused during a fight, because entering does not navigate and
    /// the fight would carry on.
    /// </summary>
    public PocketBlock InspectEnter(string pocketId)
    {
        if (InPocket) return PocketBlock.AlreadyInside;
        if (EncounterManager.Instance?.InFight == true) return PocketBlock.InFight;

        var pocket = GetPocket(pocketId);
        if (pocket == null) return PocketBlock.NoSuchPocket;

        if (WorldStateManager.Instance?.GetFlag(Flags.PocketCleared(pocket.Id)) == true)
            return PocketBlock.AlreadyTaken;

        // No HasScene check: a pocket with no scene can still be entered. Only InspectTakeFromWaking tests
        // for one.
        return PocketBlock.None;
    }

    /// <summary>Whether the way in is open.</summary>
    public bool CanEnter(string pocketId) => InspectEnter(pocketId) == PocketBlock.None;

    /// <summary>
    /// Why <see cref="TakeFromWaking"/> would refuse. The same as <see cref="InspectEnter"/>, and it also
    /// refuses a pocket that has a scene, which must be walked.
    /// </summary>
    public PocketBlock InspectTakeFromWaking(string pocketId)
    {
        if (InPocket) return PocketBlock.AlreadyInside;
        if (EncounterManager.Instance?.InFight == true) return PocketBlock.InFight;

        var pocket = GetPocket(pocketId);
        if (pocket == null) return PocketBlock.NoSuchPocket;

        if (WorldStateManager.Instance?.GetFlag(Flags.PocketCleared(pocket.Id)) == true)
            return PocketBlock.AlreadyTaken;

        // The one extra refusal on this path.
        if (pocket.HasScene) return PocketBlock.MustBeWalked;

        return PocketBlock.None;
    }

    // ---- Going in and coming out -----------------------------------------

    /// <summary>
    /// Cross into a pocket. Returns whether the player went. <c>PocketHost</c> loads the geometry when the
    /// signal fires.
    /// </summary>
    public bool Enter(string pocketId)
    {
        switch (InspectEnter(pocketId))
        {
            case PocketBlock.NoSuchPocket:
                // Silent. The verifier reports mistyped ids.
                return false;
            case PocketBlock.AlreadyInside:
                return false;
            case PocketBlock.AlreadyTaken:
                // Authored entrances hide themselves, so this covers a reload, a debug key or a second
                // entrance.
                return false;
            case PocketBlock.InFight:
                EventBus.Instance?.EmitNotify("Not with this in front of you.");
                return false;
        }

        Current = GetPocket(pocketId);
        ReturnRoomId = NavigationManager.Instance?.CurrentRoomId ?? "";

        var realm = RealmTransitionManager.Instance;
        if (realm != null)
        {
            realm.SetRealm(GameRealm.Dream, force: true);
            realm.TransitionsLocked = true;
        }

        EventBus.Instance?.EmitPocketEntered(Current.Id);
        return true;
    }

    /// <summary>
    /// The pocket was finished: grant its contents, set the flag and return the player. Returns whether
    /// anything happened.
    /// </summary>
    public bool Complete()
    {
        if (!InPocket) return false;

        var pocket = Current;
        GrantOnce(pocket);
        Return(pocket, completed: true);
        return true;
    }

    /// <summary>
    /// Take what a pocket holds without entering it, for pockets whose 3D scene does not exist yet. Returns
    /// whether anything was granted.
    /// </summary>
    public bool TakeFromWaking(string pocketId)
    {
        switch (InspectTakeFromWaking(pocketId))
        {
            case PocketBlock.InFight:
                // Announced, unlike the other refusals. Granting mid-fight could sever the creature being
                // fought.
                EventBus.Instance?.EmitNotify("Not with this in front of you.");
                return false;
            case PocketBlock.None:
                break;
            default:
                // Silent, as in Enter.
                return false;
        }

        var pocket = GetPocket(pocketId);
        GrantOnce(pocket);

        // There is no scene to show what happened, so say it.
        EventBus.Instance?.EmitNotify($"[Dream, unbuilt] {pocket.DisplayName} — {Describe(pocket)}");
        return true;
    }

    /// <summary>
    /// Grant a pocket's contents exactly once. The flag is checked first, so a second call does nothing.
    /// </summary>
    private static void GrantOnce(PocketData pocket)
    {
        if (pocket == null) return;

        var world = WorldStateManager.Instance;
        var flag = Flags.PocketCleared(pocket.Id);
        if (world?.GetFlag(flag) == true) return;

        Grant(pocket);
        world?.SetFlag(flag);
    }

    /// <summary>What this pocket gives the player, in words, built from its data.</summary>
    public static string Describe(PocketData pocket)
    {
        if (pocket == null) return "nothing";

        var parts = new List<string>();

        if (!string.IsNullOrEmpty(pocket.GrantsBlueprintId))
        {
            var page = InventoryCraftingManager.Instance?.GetItem(pocket.GrantsBlueprintId);
            parts.Add(page != null ? page.DisplayName : pocket.GrantsBlueprintId);
        }

        if (pocket.GrantsMaxResolve > 0) parts.Add($"+{pocket.GrantsMaxResolve} max Resolve");
        if (pocket.GrantsAbility != DreamVerb.None) parts.Add($"he can {Words(pocket.GrantsAbility)}");
        if (pocket.Kind == PocketKind.Knot) parts.Add("a knot cut");
        if (!string.IsNullOrEmpty(pocket.TargetEntityId)) parts.Add($"{pocket.TargetEntityId} severed");

        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    /// <summary>
    /// The player left without finishing. Writes nothing, so the entrance stays open and leaving early
    /// loses nothing.
    /// </summary>
    public bool Leave()
    {
        if (!InPocket) return false;

        Return(Current, completed: false);
        return true;
    }

    /// <summary>
    /// Whether the player has learned a Dream verb. <see cref="DreamVerb.Suppress"/> is always available.
    /// </summary>
    public static bool Holds(DreamVerb verb) => verb switch
    {
        DreamVerb.None => true,
        DreamVerb.Suppress => true,
        _ => WorldStateManager.Instance?.GetFlag(Flags.VerbLearned(verb)) == true,
    };

    /// <summary>Player-facing words for a verb.</summary>
    public static string Words(DreamVerb verb) => verb switch
    {
        DreamVerb.Suppress => "put the light out",
        DreamVerb.Float => "leave the ground",
        DreamVerb.Flare => "push the light out",
        _ => "do nothing new",
    };

    /// <summary>What the pocket pays out.</summary>
    private static void Grant(PocketData pocket)
    {
        switch (pocket.Kind)
        {
            case PocketKind.Knowledge:
                if (!string.IsNullOrEmpty(pocket.GrantsBlueprintId))
                {
                    InventoryCraftingManager.Instance?.Discover(pocket.GrantsBlueprintId);
                    GrantPage(pocket.GrantsBlueprintId);
                }

                if (pocket.GrantsMaxResolve > 0)
                    ResolveManager.Instance?.RaiseMax(pocket.GrantsMaxResolve);
                break;

            case PocketKind.Knot:
                // The Snarl's door checks this flag.
                WorldStateManager.Instance?.SetFlag(Flags.KnotCut(pocket.Id));
                break;

            case PocketKind.Boss:
                // The only way a tether is ever cut.
                if (!string.IsNullOrEmpty(pocket.TargetEntityId))
                    EntityStateManager.Instance?.Sever(pocket.TargetEntityId);

                // The first two bosses teach a verb. The third leaves this as None.
                if (pocket.GrantsAbility != DreamVerb.None)
                {
                    WorldStateManager.Instance?.SetFlag(Flags.VerbLearned(pocket.GrantsAbility));
                    EventBus.Instance?.EmitNotify(
                        $"Something of his own comes back to him. He knows how to {Words(pocket.GrantsAbility)}.");
                }
                break;
        }
    }

    /// <summary>
    /// Hand over the page for a blueprint just learned. The page and the blueprint share an id.
    /// </summary>
    private static void GrantPage(string blueprintId)
    {
        var inv = InventoryCraftingManager.Instance;
        if (inv == null) return;

        if (inv.GetItem(blueprintId) == null)
        {
            GD.PushWarning($"[Pocket] Learned '{blueprintId}' with no page authored for it; nothing to hand over.");
            return;
        }

        // Skipped if already held, so that a repeat grant cannot duplicate the page.
        if (!inv.Has(blueprintId)) inv.AddItem(blueprintId);
    }

    /// <summary>Put the player back on the screen they left.</summary>
    private void Return(PocketData pocket, bool completed, bool navigate = true)
    {
        var destination = navigate ? ReturnRoomId : "";

        Current = null;
        ReturnRoomId = "";

        // Every exit drops all held verbs.
        DreamVerbs.ReleaseAll();

        var realm = RealmTransitionManager.Instance;
        if (realm != null)
        {
            realm.TransitionsLocked = false;
            realm.SetRealm(GameRealm.Waking, force: true);
        }

        // Clear this before navigating and before the signal, because subscribers ask InsideTheDream.
        if (!string.IsNullOrEmpty(destination)) NavigationManager.Instance?.GoToRoom(destination);

        // No Resolve refill here; camps are the refill point.
        EventBus.Instance?.EmitPocketLeft(pocket.Id, completed);
    }

    /// <summary>
    /// Throw the player out. Ends the pocket and writes nothing; the caller decides where they land.
    /// Returns whether they were in one.
    /// </summary>
    public bool Eject()
    {
        if (!InPocket) return false;

        Return(Current, completed: false, navigate: false);
        return true;
    }

    /// <summary>Abandon a pocket, granting nothing and navigating nowhere. For loading a save.</summary>
    public void ForceClear()
    {
        Current = null;
        ReturnRoomId = "";

        if (RealmTransitionManager.Instance != null)
            RealmTransitionManager.Instance.TransitionsLocked = false;
    }

    /// <summary>For a new game, and for the verifier.</summary>
    public void ResetAll() => ForceClear();
}
