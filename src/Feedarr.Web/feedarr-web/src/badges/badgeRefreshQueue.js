// A refresh already in flight satisfies polling. An invalidation may describe
// changes made after that request's snapshot and needs one trailing refresh.
export function createBadgeRefreshQueue(run) {
  let inFlight;
  let pending = false;
  return function refresh(invalidated = true) {
    if (inFlight) {
      pending ||= invalidated;
      return inFlight;
    }
    inFlight = Promise.resolve().then(async () => {
      do {
        pending = false;
        try {
          await run(() => !pending);
        } catch {
          // Keep the last known badges on network failures.
        }
      } while (pending);
      inFlight = undefined;
    });
    return inFlight;
  };
}
