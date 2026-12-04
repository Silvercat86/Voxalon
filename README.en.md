# Voxalon

[Русский](README.md) | **English**

Voxalon is my experimental project with a Unity and C# client and a Node.js and TypeScript server. The client talks to the server over WebSocket. I used the project to figure out how to generate a world in chunks, update its meshes when blocks change, and keep the world in sync across players. Two modes share those systems.

## Game modes

**Voxalon Anarchy** is a multiplayer sandbox where players can sell mined blocks, spend the proceeds on a Region Core, and build a base. A Region Core protects the base's territory. The mode has PvP, and explosives can damage the core during a raid. During a Meteor event, players can run into each other at the same loot chests. The Unity editor calls this mode **VoxalonOnline**. You can play it locally through **Offline**.

**Dig Through** is a separate game built on the same voxel systems. You mine your way through three walls, earn coins when blocks break, and spend them on upgrades. Progress is saved locally.

<!--
### Screenshots and GIFs

- **Voxalon Anarchy** - space for a screenshot and a GIF.
- **Dig Through** - space for a screenshot and a GIF.
-->

## Run it locally

1. Install Unity **6000.4.6f1** and Git. Check `git --version` in a new terminal before starting Unity Hub.
2. Open [client/](client/) in Unity Hub, wait for the import to finish, and open [Game.unity](client/Assets/Game/Scenes/Game.unity).
3. Before entering Play Mode, select **Tools > Voxalon > Play Mode > Profile > Development Menu**. Under **Tools > Voxalon > Games**, select **VoxalonOnline** for **Offline** or **Dig Through** for **Play**.

I launched both local modes by hand. Multiplayer needs the game server and a service that issues signed session tickets. The commands are in the [local development guide](docs/LOCAL_DEVELOPMENT.md), written in Russian.

## What's implemented

- **Client.** Chunk-based world generation, partial mesh rebuilds, mining and block placement, inventory, crafting, and local saves. Offline and online play share a game session interface.
- **Server.** Signed session tickets, world and player synchronization over JSON messages and binary packets, trading, land claims, and world events. The server saves world and player state and uses a journal to recover item operations after a crash.

## Where to start reading

- [Architecture](docs/ARCHITECTURE.md) covers the shared scene, product loading, and the offline and online session paths.
- [Game rules](docs/GAME_DESIGN.md) explains how players earn money in Anarchy and how walls and upgrades work in Dig Through.
- [Implementation notes](docs/ENGINEERING.md) cover chunk mesh updates, compact saves, and item recovery after a crash.
- [Performance](docs/PERFORMANCE.md), [test results](docs/VERIFICATION.md), and [third-party notices](docs/THIRD_PARTY.md).

Voxalon development is currently on hold. This is a separate copy of the project prepared for public access. It uses simplified replacements for some art, sounds, and models. Multiplayer is configured for local use.

<!-- When captures are available, replace the visible placeholders with these embeds.
![Voxalon Anarchy screenshot](docs/media/voxalon-anarchy.png)
![Voxalon Anarchy gameplay](docs/media/voxalon-anarchy.gif)
![Dig Through screenshot](docs/media/dig-through.png)
![Mining and upgrades in Dig Through](docs/media/dig-through.gif)
-->
