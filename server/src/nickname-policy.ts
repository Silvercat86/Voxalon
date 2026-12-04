import { randomBytes } from "node:crypto";

export class InvalidNicknameError extends Error { constructor() { super("Invalid nickname"); } }
export class NicknameTakenError extends Error { constructor() { super("Nickname is already taken"); } }

export function normalizeNickname(value: unknown): { nickname: string; key: string } {
  if (typeof value !== "string") throw new InvalidNicknameError();
  const nickname = value.trim().normalize("NFC");
  if (!/^[A-Za-zА-Яа-яЁё0-9_]{3,16}$/u.test(nickname)) throw new InvalidNicknameError();
  return { nickname, key: nickname.toLowerCase() };
}

export function randomNickname(): string {
  return `Player_${randomBytes(4).toString("hex")}`;
}
