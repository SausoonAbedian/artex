import { devLogin } from "@/lib/api";
import { SendForm } from "./send-form";

/** Development only: stands in for Arkos until it has users. */
export function DevSignIn() {
  async function signIn(form: FormData) {
    const name = String(form.get("name")).trim();
    // The same name is the same person again, in this browser.
    const key = `artex-dev-user:${name}`;
    const id = localStorage.getItem(key) ?? crypto.randomUUID();
    await devLogin({ id, name });
    localStorage.setItem(key, id);
  }
  return (
    <main className="mx-auto max-w-sm space-y-4 p-6">
      <h1>Artex</h1>
      <SendForm send={signIn}>
        <label>
          Your name <input name="name" required pattern=".*\S.*" title="A name" autoFocus />
        </label>
        <button>Sign in</button>
      </SendForm>
      <p>Test sign-in, for development only.</p>
    </main>
  );
}
