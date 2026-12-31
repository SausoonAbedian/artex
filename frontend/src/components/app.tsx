"use client";

import Link from "next/link";
import type { ReactNode } from "react";
import { setSession, useSession } from "@/lib/session";
import { DevSignIn } from "./dev-sign-in";

export function App({ children }: { children: ReactNode }) {
  const session = useSession();
  if (session === undefined) return null;
  if (session === null) {
    // A production build leaves the form out.
    return process.env.NODE_ENV === "development" ? <DevSignIn /> : <main className="p-6">You are signed out. Signing in with an Arkos account is not ready yet.</main>;
  }
  return (
    <>
      <header className="flex flex-wrap items-center gap-4 border-b border-gray-300 px-6 py-3">
        <strong>Artex</strong>
        <nav className="flex gap-4">
          <Link href="/">Projects</Link>
          <Link href="/ai-settings">AI settings</Link>
        </nav>
        <span className="ml-auto">{session.user.name}</span>
        <button type="button" onClick={() => setSession(null)}>
          Sign out
        </button>
      </header>
      <main className="mx-auto max-w-5xl space-y-6 p-6">{children}</main>
    </>
  );
}
