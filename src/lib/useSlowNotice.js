import { useEffect, useState } from "react";

export const SLOW_NOTICE_MS = 3000;
export const WAKING_UP_MESSAGE = "Waking up the server. This can take about a minute.";

// Seconds since `active` became true, updated every second, and whether that is long enough to
// explain the wait. A new `phase` starts the count again.
export function useSlowNotice(active, phase = null) {
  const [state, setState] = useState({ phase: null, seconds: 0 });

  useEffect(() => {
    if (!active) return;
    const startedAt = Date.now();
    const timer = setInterval(
      () => setState({ phase, seconds: Math.floor((Date.now() - startedAt) / 1000) }),
      1000
    );
    return () => {
      clearInterval(timer);
      setState({ phase: null, seconds: 0 });
    };
  }, [active, phase]);

  const seconds = active && state.phase === phase ? state.seconds : 0;
  return { seconds, isSlow: seconds * 1000 >= SLOW_NOTICE_MS };
}
