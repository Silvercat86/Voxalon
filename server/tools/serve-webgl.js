const http = require("node:http");
const fs = require("node:fs");
const path = require("node:path");

const root = path.resolve(process.argv[2] ?? "D:/Builds/Minecraft");
const port = Number.parseInt(process.argv[3] ?? "8080", 10);

const mimeTypes = new Map([
  [".html", "text/html; charset=utf-8"],
  [".js", "application/javascript; charset=utf-8"],
  [".wasm", "application/wasm"],
  [".json", "application/json; charset=utf-8"],
  [".css", "text/css; charset=utf-8"],
  [".png", "image/png"],
  [".jpg", "image/jpeg"],
  [".jpeg", "image/jpeg"],
  [".svg", "image/svg+xml"],
  [".ico", "image/x-icon"],
  [".data", "application/octet-stream"],
]);

function contentType(filePath) {
  const withoutCompression = filePath.endsWith(".br") ? filePath.slice(0, -3) : filePath;
  return mimeTypes.get(path.extname(withoutCompression).toLowerCase()) ?? "application/octet-stream";
}

const server = http.createServer((request, response) => {
  let requestPath;
  try {
    requestPath = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
  } catch {
    response.writeHead(400).end("Bad request");
    return;
  }

  const relativePath = requestPath === "/" ? "index.html" : requestPath.replace(/^\/+/, "");
  const filePath = path.resolve(root, relativePath);
  const relative = path.relative(root, filePath);
  if (relative.startsWith("..") || path.isAbsolute(relative)) {
    response.writeHead(403).end("Forbidden");
    return;
  }

  fs.stat(filePath, (statError, stat) => {
    if (statError || !stat.isFile()) {
      response.writeHead(404).end("Not found");
      return;
    }

    response.setHeader("Content-Type", contentType(filePath));
    response.setHeader("Cache-Control", "no-cache");
    response.setHeader("Cross-Origin-Opener-Policy", "same-origin");
    response.setHeader("Cross-Origin-Embedder-Policy", "require-corp");
    if (filePath.endsWith(".br")) response.setHeader("Content-Encoding", "br");

    const stream = fs.createReadStream(filePath);
    stream.on("error", () => {
      if (!response.headersSent) response.writeHead(500);
      response.end("Read error");
    });
    stream.pipe(response);
  });
});

server.listen(port, "127.0.0.1", () => {
  console.log(`Unity WebGL: http://localhost:${port}`);
  console.log(`Serving: ${root}`);
});

