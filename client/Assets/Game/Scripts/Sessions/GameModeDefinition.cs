using System;
using UnityEngine;

/// <summary>A Voxalon gameplay mode layered on top of the shared world/session runtime.</summary>
public abstract class GameModeDefinition : GameProductDefinition
{
    // Local saves for each game use separate keys. The online game retains legacy keys.
    // Games with their own loop can omit the shared survival, inventory and crafting presentation.
    public virtual bool UsesSharedSurvivalGameplay => true;
    public abstract GameModeRuntime CreateRuntime();
}

/// <summary>One instance per run. Override only the extension points a mode needs.</summary>
public abstract class GameModeRuntime : IDisposable
{
    public virtual void ConfigureLocalServices(LocalGameServicesBuilder services) { }
    // Called before World.InitializeRuntime. A custom generator can configure the world here.
    public virtual void PrepareWorld(World world) { }
    public virtual void Start(GameModeContext context) { }
    public virtual void Tick(float deltaSeconds) { }
    public virtual void Dispose() { }
}

public sealed class VoxalonGameModeRuntime : GameModeRuntime { }

/// <summary>Run-scoped references; never keep these in a shared ScriptableObject.</summary>
public sealed class GameModeContext
{
    public World World { get; }
    public Player Player { get; }
    public Inventory Inventory { get; }
    public UIController Ui { get; }
    public IGameSession Session { get; }

    public GameModeContext(World world, Player player, Inventory inventory, UIController ui, IGameSession session)
    {
        World = world;
        Player = player;
        Inventory = inventory;
        Ui = ui;
        Session = session ?? throw new ArgumentNullException(nameof(session));
    }
}
