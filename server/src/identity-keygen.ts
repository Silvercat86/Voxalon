import { generateKeyPairSync } from "node:crypto";
import { existsSync, mkdirSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";

const privatePath = resolve(process.argv[2] ?? "secrets/identity-private.pem");
const publicPath = resolve(process.argv[3] ?? "secrets/identity-public.pem");
if (existsSync(privatePath) || existsSync(publicPath)) throw new Error("Refusing to overwrite an existing identity key");
const pair = generateKeyPairSync("ed25519", {
  privateKeyEncoding: { type: "pkcs8", format: "pem" },
  publicKeyEncoding: { type: "spki", format: "pem" },
});
mkdirSync(dirname(privatePath), { recursive: true });
mkdirSync(dirname(publicPath), { recursive: true });
writeFileSync(privatePath, pair.privateKey, { mode: 0o600 });
writeFileSync(publicPath, pair.publicKey, { mode: 0o644 });
console.log(`Created identity key pair:\nprivate: ${privatePath}\npublic:  ${publicPath}`);
