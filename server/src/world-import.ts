import { copyFileSync, mkdirSync, renameSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { loadAndValidateWorldPackage } from "./world-package";

const source = process.argv[2];
if (!source) throw new Error("Usage: world:import -- <world-package.json> [destination]");
const destination = resolve(process.argv[3] ?? process.env.WORLD_BASE_PATH ?? "data/base-world.json");
const packageData = loadAndValidateWorldPackage(resolve(source));
mkdirSync(dirname(destination), { recursive: true });
const temporary = `${destination}.tmp`;
copyFileSync(resolve(source), temporary);
renameSync(temporary, destination);
console.log(
  `Imported world '${packageData.worldName}' (${packageData.worldId}), ` +
  `${packageData.chunks.length} chunks -> ${destination}`,
);
