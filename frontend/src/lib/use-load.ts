import { useEffect, useEffectEvent, useState } from "react";

/** Loads what a page shows, and again after each reload(). What was loaded stays in view until then. */
export function useLoad<T>(load: () => Promise<T>) {
  const [state, setState] = useState<{ data?: T; error?: string }>({});
  const [turn, setTurn] = useState(0);
  const start = useEffectEvent(load);
  useEffect(() => {
    let stale = false;
    start().then(
      (data) => !stale && setState({ data }),
      (error: Error) => !stale && setState((old) => ({ ...old, error: error.message })),
    );
    return () => {
      stale = true;
    };
  }, [turn]);
  return { ...state, reload: () => setTurn((n) => n + 1) };
}
