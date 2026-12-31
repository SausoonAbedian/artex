import { useEffect, useEffectEvent, useState } from "react";

/**
 * Loads what a page shows, and again after each reload(). What was loaded stays in view until then.
 * While isWaiting says so, and after an error, it also asks again every three seconds. Without isWaiting it never does.
 */
export function useLoad<T>(load: () => Promise<T>, isWaiting?: (data: T) => boolean) {
  const [state, setState] = useState<{ data?: T; error?: string }>({});
  const [turn, setTurn] = useState(0);
  const start = useEffectEvent(load);
  const goesOn = useEffectEvent((data?: T) => !!isWaiting && (data === undefined || isWaiting(data)));
  useEffect(() => {
    let stale = false;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const again = () => (timer = setTimeout(() => setTurn((n) => n + 1), 3000));
    start().then(
      (data) => {
        if (stale) return;
        setState({ data });
        if (goesOn(data)) again();
      },
      (error: Error) => {
        if (stale) return;
        setState((old) => ({ ...old, error: error.message }));
        if (goesOn()) again();
      },
    );
    return () => {
      stale = true;
      clearTimeout(timer);
    };
  }, [turn]);
  return { ...state, reload: () => setTurn((n) => n + 1) };
}
