import { useSyncExternalStore } from "react";
import type { UserRef } from "./api";

export type Session = { token: string; user: UserRef };

const KEY = "artex-session";
const listeners = new Set<() => void>();
let session: Session | null | undefined;

/** Kept for this browser tab only, so that a reload does not sign out. */
export function getSession(): Session | null {
  return (session ??= JSON.parse(sessionStorage.getItem(KEY) ?? "null") as Session | null);
}

export function setSession(next: Session | null) {
  session = next;
  if (next) sessionStorage.setItem(KEY, JSON.stringify(next));
  else sessionStorage.removeItem(KEY);
  listeners.forEach((listener) => listener());
}

const subscribe = (listener: () => void) => {
  listeners.add(listener);
  return () => void listeners.delete(listener);
};

/** undefined: not known yet, because the server cannot see it; null: signed out. */
export const useSession = () => useSyncExternalStore(subscribe, getSession, () => undefined);
