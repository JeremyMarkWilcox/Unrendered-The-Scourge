using Godot;
using Unrendered.Core;

namespace Unrendered.Managers;

/// <summary>
/// Owns which realm the player is in. <see cref="PocketManager"/> changes it on entering and leaving a
/// pocket.
/// </summary>
public partial class RealmTransitionManager : Node
{
    public static RealmTransitionManager Instance { get; private set; }

    public GameRealm CurrentRealm { get; private set; } = GameRealm.Waking;

    /// <summary>Set while a fight, menu or cutscene owns the view.</summary>
    public bool TransitionsLocked { get; set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public void SetRealm(GameRealm realm, bool force = false)
    {
        if (TransitionsLocked && !force) return;
        if (realm == CurrentRealm) return;

        CurrentRealm = realm;
        EventBus.Instance?.EmitRealmChanged(realm);
    }

    public bool IsDream => CurrentRealm == GameRealm.Dream;
}
