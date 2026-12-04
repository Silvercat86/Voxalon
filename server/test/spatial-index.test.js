const { SpatialIndex } = require("../dist/spatial-index.js");

const index = new SpatialIndex(160);
const center = { id: "center" };
const neighbor = { id: "neighbor" };
const negativeNeighbor = { id: "negative" };
const distant = { id: "distant" };
index.update(center, 10, 10);
index.update(neighbor, 170, 10);
index.update(negativeNeighbor, -1, 10);
index.update(distant, 330, 10);

function nearby() {
  const result = new Set();
  index.forEachNearby(10, 10, item => result.add(item.id));
  return result;
}

let result = nearby();
if (!result.has("center") || !result.has("neighbor") || !result.has("negative") || result.has("distant")) {
  throw new Error("Spatial index returned incorrect neighboring cells");
}

index.update(neighbor, 500, 10);
index.remove(negativeNeighbor);
result = nearby();
if (result.has("neighbor") || result.has("negative")) {
  throw new Error("Spatial membership was not updated");
}

console.log("Spatial region membership and 3x3 lookup: OK");

