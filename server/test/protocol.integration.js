const WebSocket = require("ws");
const serverUrl = process.env.SERVER_URL ?? "ws://localhost:3000";
const testBlockId = Number.parseInt(process.env.TEST_BLOCK_ID ?? "2", 10);
const testDropItemId = Number.parseInt(process.env.TEST_DROP_ITEM_ID ?? "8", 10);
const testBreakWaitMs = Number.parseInt(process.env.TEST_BREAK_WAIT_MS ?? "7100", 10);

function join(name, credentials) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(serverUrl);
    let welcome;
    let uiManifest;
    let regionRules;
    socket.on("error", () => {});
    const timeout = setTimeout(() => {
      cleanup();
      socket.close();
      reject(new Error("Welcome timeout"));
    }, 3000);

    function cleanup() {
      clearTimeout(timeout);
      socket.off("error", onError);
      socket.off("message", onMessage);
    }

    function onError(error) {
      cleanup();
      reject(error);
    }

    function onMessage(data, isBinary) {
      if (isBinary) return;
      const message = JSON.parse(data.toString());
      if (message.type === "error") {
        cleanup();
        reject(new Error(message.payload?.message ?? "Join rejected"));
        return;
      }
      if (message.type === "welcome") welcome = message;
      else if (message.type === "region_rules") regionRules = message;
      else if (message.type === "ui_manifest") uiManifest = message;
      else return;
      if (welcome === undefined || regionRules === undefined || uiManifest === undefined) return;
      cleanup();
      resolve({
        socket,
        entityId: welcome.payload.entityId,
        credentials: { playerId: welcome.payload.playerId, guestToken: welcome.payload.guestToken },
        uiManifest,
        regionRules,
      });
    }

    socket.once("error", onError);
    socket.on("message", onMessage);
    socket.once("open", () => {
      socket.send(JSON.stringify({
        v: 1,
        type: "join",
        payload: {
          ...(credentials === undefined ? {} : { guestPlayerId: credentials.playerId, guestToken: credentials.guestToken }),
          capabilities: ["world-actions-v1", "inventory-actions-v1", "chunk-streaming-v1", "combat-v1", "crafting-v1", "furnace-v1", "authoritative-position-v1", "authoritative-health-v1", "food-saturation-v1", "doors-v1", "dynamite-v1", "server-ui-v1", "primitive-ui-v1", "primitive-ui-v2", "primitive-ui-v3", "primitive-ui-v4", "primitive-ui-v5", "primitive-ui-v6"],
        },
      }));
    });
  });
}

function waitForClose(socket, context = "socket") {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error(`${context}: close timeout`)), 3000);
    socket.once("close", (code) => {
      clearTimeout(timeout);
      if (code !== 4001) reject(new Error(`${context}: expected duplicate-login close, got ${code}`));
      else resolve();
    });
  });
}

function waitForPlayerState(socket, expectedEntityId, expectedClientTick) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => { socket.off("message", onMessage); reject(new Error("PlayerState timeout")); }, 3000);
    function onMessage(data, isBinary) {
      if (!isBinary || data[0] !== 0xb7 || data[2] !== 13) return;
      const count = data.readUInt16LE(8);
      let includesExpectedEntity = false;
      for (let index = 0; index < count; index++)
        if (data.readUInt32LE(10 + index * 41) === expectedEntityId &&
            (expectedClientTick === undefined || data.readUInt32LE(14 + index * 41) === expectedClientTick))
          includesExpectedEntity = true;
      if (!includesExpectedEntity) return;
      clearTimeout(timeout);
      socket.off("message", onMessage);
      resolve(data);
    }
    socket.on("message", onMessage);
  });
}

function createTransform(x = 10, y = 20, z = 30) {
  const packet = Buffer.alloc(45);
  packet[0] = 0xb7;
  packet[1] = 1;
  packet[2] = 10;
  packet.writeUInt32LE(42, 4);
  packet.writeUInt32LE(7, 8);
  packet.writeFloatLE(x, 12);
  packet.writeFloatLE(y, 16);
  packet.writeFloatLE(z, 20);
  packet.writeFloatLE(1, 24);
  packet.writeFloatLE(2, 28);
  packet.writeFloatLE(3, 32);
  packet.writeFloatLE(90, 36);
  packet.writeFloatLE(15, 40);
  packet[44] = 2;
  return packet;
}

function createBlockCommand(opcode, sequence, x, y, z) {
  const packet = Buffer.alloc(20);
  packet[0] = 0xb7;
  packet[1] = 1;
  packet[2] = opcode;
  packet.writeUInt32LE(sequence, 4);
  packet.writeInt32LE(x, 8);
  packet.writeInt32LE(y, 12);
  packet.writeInt32LE(z, 16);
  return packet;
}

function createPlaceBlock(sequence, x, y, z, voxel) {
  const packet = Buffer.alloc(22);
  packet[0] = 0xb7;
  packet[1] = 1;
  packet[2] = 25;
  packet.writeUInt32LE(sequence, 4);
  packet.writeInt32LE(x, 8);
  packet.writeInt32LE(y, 12);
  packet.writeInt32LE(z, 16);
  packet.writeUInt16LE(voxel, 20);
  return packet;
}

function createAttack(sequence, entityId) {
  const packet = Buffer.alloc(12);
  packet[0] = 0xb7; packet[1] = 1; packet[2] = 33;
  packet.writeUInt32LE(sequence, 4); packet.writeUInt32LE(entityId, 8);
  return packet;
}

function createContainerMove(sequence, sourceKind, sourceSlot, destinationKind, destinationSlot, sourceId = 0, destinationId = 0,
  sourceRevision = 0xffffffff, destinationRevision = 0xffffffff) {
  const packet = Buffer.alloc(33, 0xff);
  packet[0] = 0xb7; packet[1] = 1; packet[2] = 31;
  packet.writeUInt32LE(sequence, 4);
  packet[8] = sourceKind; packet.writeUInt32LE(sourceId, 9); packet.writeUInt16LE(sourceSlot, 13);
  packet[15] = destinationKind; packet.writeUInt32LE(destinationId, 16); packet.writeUInt16LE(destinationSlot, 20);
  packet.writeUInt32LE(sourceRevision, 22); packet.writeUInt32LE(destinationRevision, 26);
  packet[32] = 0;
  return packet;
}

function createSelectHotbar(sequence, slot) {
  const packet = Buffer.alloc(9);
  packet[0] = 0xb7; packet[1] = 1; packet[2] = 29;
  packet.writeUInt32LE(sequence, 4); packet[8] = slot;
  return packet;
}

function createChunkRequest(sequence, chunkX, chunkZ, generation = 1) {
  const packet = Buffer.alloc(20);
  packet[0] = 0xb7;
  packet[1] = 1;
  packet[2] = 26;
  packet.writeUInt32LE(sequence, 4);
  packet.writeInt32LE(chunkX, 8);
  packet.writeInt32LE(chunkZ, 12);
  packet.writeUInt32LE(generation, 16);
  return packet;
}

function snapshotContains(packet, worldX, y, worldZ, voxel) {
  const chunkX = packet.readInt32LE(8);
  const chunkZ = packet.readInt32LE(12);
  const count = packet.readUInt32LE(24);
  if (packet[3] === 1) {
    let flatIndex = 0;
    for (let index = 0; index < count; index++) {
      const offset = 28 + index * 4;
      const runLength = packet.readUInt16LE(offset);
      const runVoxel = packet.readUInt16LE(offset + 2);
      for (let n = 0; n < runLength; n++, flatIndex++) {
        const localY = Math.floor(flatIndex / 256);
        const remainder = flatIndex % 256;
        const localX = Math.floor(remainder / 16);
        const localZ = remainder % 16;
        if (chunkX * 16 + localX === worldX && localY === y && chunkZ * 16 + localZ === worldZ) {
          return runVoxel === voxel;
        }
      }
    }
    return false;
  }
  for (let index = 0; index < count; index++) {
    const offset = 24 + index * 6;
    const x = chunkX * 16 + packet.readUInt8(offset);
    const entryY = packet.readUInt8(offset + 1);
    const z = chunkZ * 16 + packet.readUInt8(offset + 2);
    if (x === worldX && entryY === y && z === worldZ && packet.readUInt16LE(offset + 4) === voxel) return true;
  }
  return false;
}

function findBlockChange(packet, worldX, y, worldZ) {
  if (packet[2] === 20) {
    return packet.readInt32LE(8) === worldX && packet.readInt32LE(12) === y && packet.readInt32LE(16) === worldZ
      ? packet.readUInt16LE(20) : undefined;
  }
  if (packet[2] !== 28) return undefined;
  const count = packet.readUInt16LE(8);
  for (let index = 0; index < count; index++) {
    const offset = 10 + index * 14;
    if (packet.readInt32LE(offset) === worldX && packet.readInt32LE(offset + 4) === y && packet.readInt32LE(offset + 8) === worldZ)
      return packet.readUInt16LE(offset + 12);
  }
  return undefined;
}

function waitForOpcode(socket, opcode, context = "request", timeoutMs = 3000, rejectOnServerError = true) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      socket.off("message", onMessage);
      reject(new Error(`${context}: opcode ${opcode} timeout`));
    }, timeoutMs);
    function onMessage(data, isBinary) {
      if (!isBinary) {
        const message = JSON.parse(data.toString());
        if (message.type !== "error" || !rejectOnServerError) return;
        clearTimeout(timeout);
        socket.off("message", onMessage);
        reject(new Error(`${context}: server rejected request while waiting for opcode ${opcode}: ${message.payload?.message ?? "unknown error"}`));
        return;
      }
      if (data[0] !== 0xb7 || data[2] !== opcode) return;
      clearTimeout(timeout);
      socket.off("message", onMessage);
      resolve(data);
    }
    socket.on("message", onMessage);
  });
}

function waitForOpcodeCount(socket, opcode, count, context = "request") {
  return new Promise((resolve, reject) => {
    const packets = [];
    const timeout = setTimeout(() => { socket.off("message", onMessage); reject(new Error(`${context}: opcode ${opcode} timeout`)); }, 3000);
    function onMessage(data, isBinary) {
      if (!isBinary || data[0] !== 0xb7 || data[2] !== opcode) return;
      packets.push(data);
      if (packets.length < count) return;
      clearTimeout(timeout); socket.off("message", onMessage); resolve(packets);
    }
    socket.on("message", onMessage);
  });
}

function waitForJsonType(socket, type, context = "request") {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      socket.off("message", onMessage);
      reject(new Error(`${context}: JSON ${type} timeout`));
    }, 3000);
    function onMessage(data, isBinary) {
      if (isBinary) return;
      const message = JSON.parse(data.toString());
      if (message.type === "error") {
        clearTimeout(timeout); socket.off("message", onMessage);
        reject(new Error(`${context}: ${message.payload?.message ?? "server error"}`)); return;
      }
      if (message.type !== type) return;
      clearTimeout(timeout); socket.off("message", onMessage); resolve(message);
    }
    socket.on("message", onMessage);
  });
}

function waitForJsonMessage(socket, predicate, context = "request") {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      socket.off("message", onMessage);
      reject(new Error(`${context}: matching JSON message timeout`));
    }, 3000);
    function onMessage(data, isBinary) {
      if (isBinary) return;
      const message = JSON.parse(data.toString());
      if (message.type === "error") {
        clearTimeout(timeout); socket.off("message", onMessage);
        reject(new Error(`${context}: ${message.payload?.message ?? "server error"}`)); return;
      }
      if (!predicate(message)) return;
      clearTimeout(timeout); socket.off("message", onMessage); resolve(message);
    }
    socket.on("message", onMessage);
  });
}

function waitForErrorCode(socket, code, context = "request") {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => {
      socket.off("message", onMessage);
      reject(new Error(`${context}: error ${code} timeout`));
    }, 3000);
    function onMessage(data, isBinary) {
      if (isBinary) return;
      const message = JSON.parse(data.toString());
      if (message.type !== "error") return;
      clearTimeout(timeout);
      socket.off("message", onMessage);
      if (message.payload?.code !== code) {
        reject(new Error(`${context}: expected error ${code}, got ${message.payload?.code ?? "unknown"}`));
        return;
      }
      resolve(message);
    }
    socket.on("message", onMessage);
  });
}

function waitForContainerSnapshot(socket, kind, id, context, timeoutMs = 3000) {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => { socket.off("message", onMessage); reject(new Error(`${context}: container snapshot timeout`)); }, timeoutMs);
    function onMessage(data, isBinary) {
      if (!isBinary) {
        const message = JSON.parse(data.toString());
        if (message.type !== "error") return;
        clearTimeout(timeout); socket.off("message", onMessage); reject(new Error(`${context}: ${message.payload?.message ?? "server error"}`)); return;
      }
      if (data[0] !== 0xb7 || data[2] !== 32 || data.readUInt8(8) !== kind || data.readUInt32LE(9) !== id) return;
      clearTimeout(timeout); socket.off("message", onMessage); resolve(data);
    }
    socket.on("message", onMessage);
  });
}

function containerSlot(packet, slot) {
  const slotCount = packet.readUInt16LE(18);
  if (slot < 0 || slot >= slotCount) return { itemId: 0, count: 0 };
  let offset = 20;
  for (let index = 0; index < slot; index++) offset += 8 + packet.readUInt32LE(offset + 4);
  return { itemId: packet.readUInt16LE(offset), count: packet.readUInt16LE(offset + 2) };
}

function hasOccupiedContainerSlot(packet, firstSlot, lastSlotExclusive) {
  for (let slot = firstSlot; slot < Math.min(lastSlotExclusive, packet.readUInt16LE(18)); slot++) {
    const value = containerSlot(packet, slot);
    if (value.itemId !== 0 && value.count > 0) return true;
  }
  return false;
}

function expectNoOpcode(socket, opcode, durationMs) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => { socket.off("message", onMessage); resolve(); }, durationMs);
    function onMessage(data, isBinary) {
      if (!isBinary || data[0] !== 0xb7 || data[2] !== opcode) return;
      clearTimeout(timer);
      socket.off("message", onMessage);
      reject(new Error(`Unexpected opcode ${opcode}`));
    }
    socket.on("message", onMessage);
  });
}

(async () => {
  let first = await join("first");
  const second = await join("second");
  if (first.regionRules.payload?.goldRadius !== 4 || first.regionRules.payload?.diamondRadius !== 7 ||
      first.regionRules.payload?.netheriteRadius !== 10)
    throw new Error(`Server Region Core radii: ${JSON.stringify(first.regionRules.payload)}`);
  if (first.uiManifest.payload?.windows?.map(value => value.id).join(",") !==
      "shop.buy,shop.sell,commerce.donate,server.regions,server.region.details,server.region.add")
    throw new Error(`Server UI manifest windows: ${first.uiManifest.payload?.windows?.map(value => value.id).join(",")}`);
  const entryPointTargets = first.uiManifest.payload?.entryPoints?.map(value => value.targetWindowId) ?? [];
  if (!["shop.buy", "shop.sell", "commerce.donate", "server.regions"]
      .every(target => entryPointTargets.includes(target)))
    throw new Error(`Server UI manifest entry points: ${entryPointTargets.join(",")}`);
  const buyerEntryPoint = first.uiManifest.payload.entryPoints.find(value => value.id === "buyer.open");
  const donationEntryPoint = first.uiManifest.payload.entryPoints.find(value => value.id === "donation.open");
  if (buyerEntryPoint?.recommendedHotkey !== "B" || donationEntryPoint?.recommendedHotkey !== "")
    throw new Error("Server UI manifest did not provide the expected catalog hotkeys");
  const donationWindow = first.uiManifest.payload.windows.find(value => value.id === "commerce.donate");
  if (!Array.isArray(donationWindow?.items))
    throw new Error("Server UI manifest did not provide the commerce storefront");
  const shopWindow = first.uiManifest.payload.windows.find(value => value.id === "shop.buy");
  if (shopWindow?.template !== "primitive_canvas" || shopWindow.primitives.length > 128 ||
      !shopWindow.primitives.some(value => value.id === "shop.icon.diamond_pickaxe" && value.componentsNbt))
    throw new Error("Shop was not delivered as a V6 primitive window with item components");
  const rejectedUiAction = waitForErrorCode(first.socket, "invalid_state", "forged server UI action");
  first.socket.send(JSON.stringify({ v: 1, type: "ui_action", payload: {
    windowId: "shop.buy", revision: first.uiManifest.payload.uiRevision,
    actionId: "forged", selection: "coal",
  } }));
  await rejectedUiAction;
  const selectedShopState = waitForJsonMessage(first.socket,
    message => message.type === "ui_state" &&
      message.payload?.uiRevision > first.uiManifest.payload.uiRevision,
    "server shop item selection");
  first.socket.send(JSON.stringify({ v: 1, type: "ui_action", payload: {
    windowId: "shop.buy", revision: first.uiManifest.payload.uiRevision,
    actionId: "shop.select.diamond_pickaxe", selection: "diamond_pickaxe",
  } }));
  const selectedShop = await selectedShopState;
  if (selectedShop.payload.openWindowId)
    throw new Error("Shop selection must not reopen the current window");
  const selectedShopWindow = selectedShop.payload.windows.find(value => value.id === "shop.buy");
  if (!selectedShopWindow?.primitives?.some(value => value.id === "shop.buy" &&
      value.selection === "diamond_pickaxe") ||
      selectedShopWindow.primitives.find(value => value.id === "shop.selected.title")?.textI18n?.ru !==
        "Кирка ангела")
    throw new Error("Server did not update selected shop item details");
  const buyerWindow = selectedShop.payload.windows.find(value => value.id === "shop.sell");
  if (buyerWindow?.template !== "primitive_canvas" || buyerWindow.items.length !== 0 ||
      !buyerWindow.primitives.some(value => value.id === "buyer.sell.all"))
    throw new Error("Buyer was not delivered as a server primitive window");
  const selectedBuyerState = waitForJsonMessage(first.socket,
    message => message.type === "ui_state" &&
      message.payload?.uiRevision > selectedShop.payload.uiRevision,
    "server buyer item selection");
  first.socket.send(JSON.stringify({ v: 1, type: "ui_action", payload: {
    windowId: "shop.sell", revision: selectedShop.payload.uiRevision,
    actionId: "buyer.select.coal", selection: "coal",
  } }));
  const selectedBuyer = await selectedBuyerState;
  if (selectedBuyer.payload.openWindowId)
    throw new Error("Buyer selection must not reopen the current window");
  const selectedBuyerWindow = selectedBuyer.payload.windows.find(value => value.id === "shop.sell");
  if (!selectedBuyerWindow?.primitives?.some(value => value.id === "buyer.sell.one" &&
      value.selection === "coal") ||
      selectedBuyerWindow.primitives.find(value => value.id === "buyer.selected.icon")?.itemId !== 1802)
    throw new Error("Server did not update the selected buyer item details");
  // Network-soak can raise the number of real connected sessions without
  // changing the deterministic two-player assertions below. Extra sessions
  // still complete handshake, receive replication, and are closed at cleanup.
  const soakClients = Math.max(2, Number.parseInt(process.env.FURNACE_SOAK_CLIENTS ?? "2", 10) || 2);
  const soakExtras = [];
  for (let index = 2; index < soakClients; index++) soakExtras.push(await join(`soak-${index}`));
  const testX = Number.parseInt(process.env.TEST_X ?? String(64 + (Date.now() % 1400)), 10);
  const activeChunkX = Math.floor(testX / 16);
  const activeChunkZ = Math.floor(31 / 16);
  const firstSnapshot = waitForOpcode(first.socket, 21);
  const secondSnapshot = waitForOpcode(second.socket, 21);
  first.socket.send(createChunkRequest(41, activeChunkX, activeChunkZ, 7));
  second.socket.send(createChunkRequest(42, activeChunkX, activeChunkZ, 9));
  const [firstChunkPacket, secondChunkPacket] = await Promise.all([firstSnapshot, secondSnapshot]);
  if (firstChunkPacket.readUInt32LE(20) !== 7 || secondChunkPacket.readUInt32LE(20) !== 9) {
    throw new Error("Chunk snapshot did not preserve request generation");
  }

  const firstState = waitForPlayerState(first.socket, second.entityId, 7);
  const secondState = waitForPlayerState(second.socket, first.entityId, 7);

  await new Promise(resolve => setTimeout(resolve, 1000));
  second.socket.send(createTransform(testX));
  first.socket.send(createTransform(testX));
  const soakFurnaces = Math.max(1, Number.parseInt(process.env.FURNACE_SOAK_FURNACES ?? "1", 10) || 1);
  for (let index = 0; index < Math.min(soakExtras.length, soakFurnaces - 1); index++) {
    soakExtras[index].socket.send(createTransform(testX + (index + 1) * 3));
    soakExtras[index].socket.send(JSON.stringify({ v: 1, type: "open_container",
      payload: { x: testX + (index + 1) * 3, y: 20, z: 27 } }));
  }
  const [forFirst, forSecond] = await Promise.all([firstState, secondState]);

  for (const packet of [forFirst, forSecond]) {
    const expectedEntity = packet === forFirst ? second.entityId : first.entityId;
    const count = packet.readUInt16LE(8);
    let offset = -1;
    for (let index = 0; index < count; index++) {
      const candidateOffset = 10 + index * 41;
      if (packet.readUInt32LE(candidateOffset) === expectedEntity) offset = candidateOffset;
    }
    if (offset < 0) throw new Error("Wrong entity ID");
    if (packet.readUInt32LE(offset + 4) !== 7) throw new Error("Wrong client tick");
    if (packet.readFloatLE(offset + 8) !== testX || packet.readFloatLE(offset + 12) !== 20 || packet.readFloatLE(offset + 16) !== 30) {
      throw new Error("Wrong position");
    }
  }

  await expectNoOpcode(second.socket, 13, 150);

  const chatReceived = waitForJsonType(second.socket, "chat_message", "chat broadcast");
  first.socket.send(JSON.stringify({ v: 1, type: "chat", requestId: 47, payload: { text: "hello anarchy" } }));
  const chat = await chatReceived;
  if (chat.payload?.text !== "hello anarchy" || chat.payload?.playerId !== first.credentials.playerId || "guestToken" in chat.payload)
    throw new Error("Chat broadcast leaked credentials or lost identity");

  const playerListReceived = waitForJsonType(first.socket, "player_list", "player list");
  first.socket.send(JSON.stringify({ v: 1, type: "player_list", requestId: 48, payload: {} }));
  const playerList = await playerListReceived;
  const players = playerList.payload?.players;
  if (!Array.isArray(players) || !players.some(player => player.playerId === first.credentials.playerId) ||
      !players.some(player => player.playerId === second.credentials.playerId) || JSON.stringify(playerList).includes("guestToken"))
    throw new Error("Player list is incomplete or leaked credentials");

  const chatRateLimited = waitForErrorCode(first.socket, "rate_limited", "chat rate limit");
  first.socket.send(JSON.stringify({ v: 1, type: "chat", requestId: 49, payload: { text: "too soon" } }));
  await chatRateLimited;

  const moderationUnauthorized = waitForErrorCode(first.socket, "unauthorized", "moderation authorization");
  first.socket.send(JSON.stringify({ v: 1, type: "moderate", requestId: 50,
    payload: { playerId: second.credentials.playerId, action: "mute" } }));
  await moderationUnauthorized;

  const tableFreeCraft = waitForJsonType(first.socket, "craft_applied", "table-free crafting");
  first.socket.send(JSON.stringify({
    v: 1, type: "craft", requestId: 51,
    payload: { recipeId: "minecraft:wooden_sword", count: 1, station: "crafting_table" },
  }));
  await tableFreeCraft;
  first.socket.send(createSelectHotbar(54, 5));

  // A held mining button can select a block beyond reach while movement packets
  // are still in flight. The rejection must not reset the player's movement.
  const breakOutOfRange = waitForErrorCode(first.socket, "out_of_range", "distant start breaking");
  const noBreakCorrection = expectNoOpcode(first.socket, 40, 200);
  first.socket.send(createBlockCommand(22, 42, testX + 10, 20, 31));
  await Promise.all([breakOutOfRange, noBreakCorrection]);

  const initialPlaced = waitForOpcode(first.socket, 28, "initial placement/local");
  const initialPlacedRemote = waitForOpcode(second.socket, 28, "initial placement/remote");
  first.socket.send(createPlaceBlock(43, testX, 20, 31, testBlockId));
  await Promise.all([initialPlaced, initialPlacedRemote]);

  // Equip a wooden pickaxe from the authoritative inventory, then start mining stone.
  const inventoryMoveApplied = waitForJsonType(first.socket, "container_move_applied", "inventory move acknowledgement");
  first.socket.send(createContainerMove(55, 1, 9, 1, 1));
  if ((await inventoryMoveApplied).requestId !== 55)
    throw new Error("Inventory move acknowledgement lost its request ID");
  first.socket.send(createSelectHotbar(56, 1));
  first.socket.send(createBlockCommand(22, 44, testX, 20, 31));
  // The server allows half of the shared mining duration for ordinary jitter;
  // this deliberately short wait still represents an obvious tool-swap exploit.
  await new Promise((resolve) => setTimeout(resolve, Math.min(testBreakWaitMs, 1000)));
  // Completion must use the item selected at completion, not the item held at StartBreaking.
  first.socket.send(createSelectHotbar(57, 0));
  const switchedToolRejected = waitForErrorCode(first.socket, "too_fast", "mining tool swap");
  first.socket.send(createBlockCommand(24, 45, testX, 20, 31));
  if ((await switchedToolRejected).requestId !== 45)
    throw new Error("Mining completion rejection lost its request ID");

  first.socket.send(createSelectHotbar(58, 1));
  await new Promise((resolve) => setTimeout(resolve, Math.max(testBreakWaitMs - 1000, 0)));
  const firstBlockChanged = waitForOpcode(first.socket, 28, "breaking/local");
  const secondBlockChanged = waitForOpcode(second.socket, 28, "breaking/remote");
  const firstDropSpawned = waitForOpcode(first.socket, 37, "block drop/local");
  const secondDropSpawned = waitForOpcode(second.socket, 37, "block drop/remote");
  first.socket.send(createBlockCommand(24, 46, testX, 20, 31));
  const blockPackets = await Promise.all([firstBlockChanged, secondBlockChanged]);
  const dropPackets = await Promise.all([firstDropSpawned, secondDropSpawned]);

  for (const packet of blockPackets) {
    if (findBlockChange(packet, testX, 20, 31) !== 0) throw new Error("Expected removed voxel");
  }
  for (const packet of dropPackets)
    if (packet.readUInt16LE(12) !== testDropItemId || packet.readUInt16LE(14) !== 1)
      throw new Error("Broken block did not spawn the expected drop");
  const dropId = dropPackets[0].readUInt32LE(8);
  const dropX = dropPackets[0].readFloatLE(16);
  const dropY = dropPackets[0].readFloatLE(20);
  const dropZ = dropPackets[0].readFloatLE(24);
  const localDropRemoved = waitForOpcode(first.socket, 38, "drop pickup/local");
  const remoteDropRemoved = waitForOpcode(second.socket, 38, "drop pickup/remote");
  await new Promise((resolve) => setTimeout(resolve, 750));
  first.socket.send(createTransform(dropX, dropY, dropZ));
  for (const packet of await Promise.all([localDropRemoved, remoteDropRemoved]))
    if (packet.readUInt32LE(8) !== dropId) throw new Error("Wrong picked-up drop ID");

  await new Promise((resolve) => setTimeout(resolve, 120));
  first.socket.send(createTransform(testX));
  await new Promise((resolve) => setTimeout(resolve, 50));

  const firstPlaced = waitForOpcode(first.socket, 28, "replacement/local");
  const secondPlaced = waitForOpcode(second.socket, 28, "replacement/remote");
  first.socket.send(createSelectHotbar(59, 5));
  first.socket.send(createPlaceBlock(47, testX, 20, 31, testBlockId));
  const placedPackets = await Promise.all([firstPlaced, secondPlaced]);
  for (const packet of placedPackets) {
    if (findBlockChange(packet, testX, 20, 31) !== testBlockId) throw new Error("Expected placed voxel");
  }

  const lateClient = await join("late-client");
  const snapshotPacket = waitForOpcode(lateClient.socket, 21);
  lateClient.socket.send(createChunkRequest(48, Math.floor(testX / 16), Math.floor(31 / 16)));
  const snapshot = await snapshotPacket;
  if (!snapshotContains(snapshot, testX, 20, 31, testBlockId)) {
    throw new Error("Late client did not receive the placed block in its chunk snapshot");
  }

  // Two real sessions operate the same preplaced furnace. This covers both
  // viewer replication and the single-winner output extraction invariant.
  second.socket.send(createTransform(testX));
  await new Promise(resolve => setTimeout(resolve, 100));
  const furnaceA = waitForOpcode(first.socket, 32, "open furnace A");
  const furnaceB = waitForOpcode(second.socket, 32, "open furnace B");
  const furnaceUiA = waitForJsonMessage(first.socket,
    message => message.type === "ui_state" && message.payload?.openWindowId === "server.furnace", "server furnace window A");
  const furnaceUiB = waitForJsonMessage(second.socket,
    message => message.type === "ui_state" && message.payload?.openWindowId === "server.furnace", "server furnace window B");
  first.socket.send(JSON.stringify({ v: 1, type: "open_container", requestId: 54, payload: { x: testX, y: 20, z: 27 } }));
  second.socket.send(JSON.stringify({ v: 1, type: "open_container", requestId: 55, payload: { x: testX, y: 20, z: 27 } }));
  const [furnacePacketA, furnacePacketB] = await Promise.all([furnaceA, furnaceB]);
  const [furnaceStateA, furnaceStateB] = await Promise.all([furnaceUiA, furnaceUiB]);
  for (const state of [furnaceStateA, furnaceStateB]) {
    const window = state.payload.windows.find(value => value.id === "server.furnace");
    if (window === undefined || window.primitives.filter(value => value.kind === "item_slot" &&
        value.containerKind === "furnace").length !== 3)
      throw new Error("Server furnace window did not include its three bound slots");
  }
  const furnaceId = furnacePacketA.readUInt32LE(9);
  if (furnacePacketA.readUInt8(8) !== 4 || furnacePacketB.readUInt32LE(9) !== furnaceId)
    throw new Error("Both players did not open the same furnace handle");
  const oreIntoFurnace = waitForContainerSnapshot(second.socket, 4, furnaceId, "A ore replicated to B");
  first.socket.send(createContainerMove(70, 1, 10, 4, 0, 0, furnaceId));
  await oreIntoFurnace;
  const fuelIntoFurnace = waitForContainerSnapshot(first.socket, 4, furnaceId, "B fuel replicated to A");
  second.socket.send(createContainerMove(71, 1, 11, 4, 1, 0, furnaceId));
  await fuelIntoFurnace;
  // The first tick consumes one coal (a legitimate slot/revision update).
  // Let that semantic update drain before checking that later progress-only
  // ticks are JSON-only and do not spam ContainerSnapshot.
  await new Promise(resolve => setTimeout(resolve, 450));
  // Progress is JSON-only. A short running period must not spam snapshots.
  const runningState = waitForJsonType(first.socket, "furnace_state", "furnace progress state");
  const noProgressSnapshot = expectNoOpcode(first.socket, 32, 600);
  await Promise.all([runningState, noProgressSnapshot]);
  const outputSnapshotPromise = waitForContainerSnapshot(first.socket, 4, furnaceId, "smelt output", 13_000);
  await new Promise(resolve => setTimeout(resolve, 10_200));
  const outputSnapshot = await outputSnapshotPromise;
  if (containerSlot(outputSnapshot, 2).itemId !== 1803 || containerSlot(outputSnapshot, 2).count !== 1)
    throw new Error("Furnace did not produce exactly one iron ingot");
  const playerAOutput = waitForContainerSnapshot(first.socket, 1, 0, "A concurrent output result").then(() => "moved", () => "none");
  const playerBOutput = waitForContainerSnapshot(second.socket, 1, 0, "B concurrent output result").then(() => "moved", () => "none");
  const emptyOutputPromise = waitForContainerSnapshot(first.socket, 4, furnaceId, "concurrent output result snapshot");
  const rejectionA = waitForErrorCode(first.socket, "conflict", "A concurrent output rejection").then(() => "rejected", () => "none");
  const rejectionB = waitForErrorCode(second.socket, "conflict", "B concurrent output rejection").then(() => "rejected", () => "none");
  first.socket.send(createContainerMove(72, 4, 2, 1, 20, furnaceId, 0));
  second.socket.send(createContainerMove(73, 4, 2, 1, 20, furnaceId, 0));
  const outcomes = await Promise.all([playerAOutput, playerBOutput, rejectionA, rejectionB]);
  if (outcomes.filter(value => value === "moved").length !== 1 || outcomes.filter(value => value === "rejected").length !== 1)
    throw new Error(`Concurrent furnace extraction was not exactly-one: ${outcomes.join(",")}`);
  const emptyOutput = await emptyOutputPromise;
  if (containerSlot(emptyOutput, 2).itemId !== 0) throw new Error("Concurrent extraction left a duplicated furnace output");

  const chestSnapshot = waitForOpcode(first.socket, 32, "open chest");
  const secondChestSnapshot = waitForOpcode(second.socket, 32, "second open chest");
  first.socket.send(JSON.stringify({ v: 1, type: "open_container", requestId: 55, payload: { x: testX, y: 20, z: 29 } }));
  second.socket.send(JSON.stringify({ v: 1, type: "open_container", requestId: 56, payload: { x: testX, y: 20, z: 29 } }));
  const [chestPacket, secondChestPacket] = await Promise.all([chestSnapshot, secondChestSnapshot]);
  const chestId = chestPacket.readUInt32LE(9);
  if (chestPacket.readUInt8(8) !== 3 || chestId === 0 || chestPacket.readUInt16LE(18) !== 18 || secondChestPacket.readUInt32LE(9) !== chestId) {
    throw new Error("Chest session did not return its 18-slot container snapshot");
  }
  const updatedChest = waitForContainerSnapshot(first.socket, 3, chestId, "move into chest");
  const updatedPlayer = waitForContainerSnapshot(first.socket, 1, 0, "move from player");
  const chestMoveApplied = waitForJsonType(first.socket, "container_move_applied", "chest move acknowledgement");
  first.socket.send(createContainerMove(57, 1, 0, 3, 0, 0, chestId));
  const [chestAfterMove, , chestMoveReply] = await Promise.all([updatedChest, updatedPlayer, chestMoveApplied]);
  if (chestMoveReply.requestId !== 57) throw new Error("Chest move acknowledgement lost its request ID");
  if (chestAfterMove.readUInt16LE(20) === 0) throw new Error("Chest did not receive the moved player item");
  const staleConflict = waitForErrorCode(second.socket, "revision_conflict", "stale chest move");
  second.socket.send(createContainerMove(58, 1, 0, 3, 1, 0, chestId, 0xffffffff, 0));
  if ((await staleConflict).requestId !== 58) throw new Error("Chest move rejection lost its request ID");
  await new Promise(resolve => setTimeout(resolve, 1_000));
  second.socket.send(createTransform(testX + 10));
  await new Promise(resolve => setTimeout(resolve, 50));
  const outOfRangeChest = waitForErrorCode(second.socket, "invalid_state", "out-of-range chest move");
  second.socket.send(createContainerMove(59, 1, 0, 3, 1, 0, chestId));
  if ((await outOfRangeChest).requestId !== 59) throw new Error("Out-of-range move rejection lost its request ID");
  await new Promise(resolve => {
    first.socket.once("close", resolve);
    first.socket.close();
  });
  await new Promise(resolve => setTimeout(resolve, 100));
  first = await join("first-container-reconnect", first.credentials);
  const reconnectChunk = waitForOpcode(first.socket, 21, "reconnect chunk resync");
  first.socket.send(createChunkRequest(60, activeChunkX, activeChunkZ, 10));
  await reconnectChunk;
  const reconnectStaleContainer = waitForErrorCode(first.socket, "invalid_state", "reconnect stale chest ID");
  first.socket.send(createContainerMove(60, 1, 0, 3, 0, 0, chestId));
  await reconnectStaleContainer;

  first.socket.send(createSelectHotbar(61, 1));
  first.socket.send(createBlockCommand(22, 61, testX, 20, 29));
  await new Promise(resolve => setTimeout(resolve, 2600));
  const chestRemoved = waitForOpcode(first.socket, 28, "break chest");
  const chestDrops = waitForOpcodeCount(first.socket, 37, 2, "chest drops");
  first.socket.send(createBlockCommand(24, 62, testX, 20, 29));
  const [contentDropPacket, chestBlockDropPacket] = await chestDrops;
  await chestRemoved;
  const droppedItems = [contentDropPacket.readUInt16LE(12), chestBlockDropPacket.readUInt16LE(12)].sort((a, b) => a - b);
  if (droppedItems[0] !== 17 || droppedItems[1] !== 504)
    throw new Error(`Chest destruction dropped unexpected items: ${droppedItems.join(",")}`);
  const staleContainerRejected = waitForErrorCode(second.socket, "invalid_state", "destroyed chest stale ID");
  second.socket.send(createContainerMove(63, 1, 0, 3, 0, 0, chestId));
  await staleContainerRejected;



  let invalidGuestRejected = false;
  try {
    await join("invalid-guest", { playerId: first.credentials.playerId, guestToken: `${first.credentials.guestToken}x` });
  } catch {
    invalidGuestRejected = true;
  }
  if (!invalidGuestRejected) throw new Error("Invalid guest credential was accepted");

  // A diamond sword kills the nearby player in three authoritative attacks.
  await new Promise(resolve => setTimeout(resolve, 750));
  second.socket.send(createTransform(testX + 2));
  first.socket.send(createTransform(testX));
  second.socket.send(createSelectHotbar(61, 0));
  for (let sequence = 62; sequence <= 63; sequence++) {
    const damaged = waitForOpcode(second.socket, 34, "combat damage");
    second.socket.send(createAttack(sequence, first.entityId));
    await damaged;
    await new Promise(resolve => setTimeout(resolve, 550));
  }
  const fatalDamage = waitForOpcode(second.socket, 34, "fatal combat damage");
  const deathDrop = waitForOpcode(second.socket, 37, "death drop");
  const deathInventory = waitForContainerSnapshot(first.socket, 1, 0, "death inventory snapshot");
  const deathEquipment = waitForContainerSnapshot(first.socket, 2, 0, "death equipment snapshot");
  second.socket.send(createAttack(64, first.entityId));
  const [, , deathInventorySnapshot] = await Promise.all([
    fatalDamage, deathDrop, deathInventory, deathEquipment,
  ]);
  if (!hasOccupiedContainerSlot(deathInventorySnapshot, 0, 3))
    throw new Error("Death did not preserve the protected first three hotbar slots");

  const deadActionRejected = waitForErrorCode(first.socket, "dead", "dead player action");
  first.socket.send(createPlaceBlock(65, testX, 20, 31, testBlockId));
  await deadActionRejected;

  const firstClosed = waitForClose(first.socket, "duplicate login");
  const replacement = await join("replacement", first.credentials);
  await firstClosed;
  if (replacement.credentials.playerId !== first.credentials.playerId)
    throw new Error("Authenticated reconnect changed player identity");
  const respawnPacket = await waitForOpcode(replacement.socket, 35, "reconnected death respawn", 4500);
  if (respawnPacket.readUInt32LE(8) !== replacement.entityId || respawnPacket.readUInt16LE(24) !== 20)
    throw new Error("Reconnected dead player did not receive authoritative respawn");

  const correction = waitForOpcode(second.socket, 40, "rejected movement correction", 3000, false);
  second.socket.send(createTransform(testX + 1000));
  const correctionPacket = await correction;
  if (correctionPacket.readUInt32LE(8) !== second.entityId || correctionPacket.readFloatLE(12) !== testX + 2 ||
      correctionPacket.readFloatLE(16) !== 20 || correctionPacket.readFloatLE(20) !== 30)
    throw new Error("Server did not return the last authoritative player position");

  // Frames produced over 500 ms may reach the server as one WebSocket burst.
  // They must advance the authoritative position before the next action uses it.
  await new Promise(resolve => setTimeout(resolve, 500));
  let movementRejections = 0;
  const countMovementRejection = (data, isBinary) => {
    if (isBinary) return;
    const message = JSON.parse(data.toString());
    if (message.type === "error" && message.payload?.opcode === 10) movementRejections++;
  };
  second.socket.on("message", countMovementRejection);
  for (let frame = 1; frame <= 10; frame++)
    second.socket.send(createTransform(testX + 2 + frame * 0.5));
  const burstCorrection = waitForOpcode(second.socket, 40, "post-burst authoritative position", 3000, false);
  second.socket.send(createTransform(testX + 1000));
  const burstPosition = await burstCorrection;
  second.socket.off("message", countMovementRejection);
  if (burstPosition.readFloatLE(12) !== testX + 7 || movementRejections !== 1)
    throw new Error(`Delayed movement burst rejected or failed to advance: position=${burstPosition.readFloatLE(12)}, errors=${movementRejections}`);

  first.socket.close();
  second.socket.close();
  lateClient.socket.close();
  replacement.socket.close();
  for (const extra of soakExtras) extra.socket.close();
  console.log("Identity, movement visibility, world sync and container session lifecycle: OK");
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
