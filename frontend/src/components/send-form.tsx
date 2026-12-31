import { useState, type FormEvent, type ReactNode } from "react";

type Props = {
  send: (form: FormData) => Promise<unknown>;
  /** After it worked, such as loading the page's data again. */
  onSent?: () => void;
  /** Empties the form after it worked. */
  clear?: boolean;
  className?: string;
  children: ReactNode;
};

/** Every change goes through one of these. When it fails, it says why and keeps what was typed. */
export function SendForm({ send, onSent, clear, className = "flex flex-wrap items-center gap-3", children }: Props) {
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const form = event.currentTarget;
    setBusy(true);
    setError(undefined);
    try {
      await send(new FormData(form));
      if (clear) form.reset();
      onSent?.();
    } catch (reason) {
      setError((reason as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <form onSubmit={submit} aria-busy={busy} className={className}>
      {children}
      <p role="alert" className="text-red-700 empty:hidden">
        {error}
      </p>
    </form>
  );
}
