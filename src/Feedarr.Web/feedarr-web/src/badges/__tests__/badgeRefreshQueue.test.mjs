import test from "node:test";
import assert from "node:assert/strict";
import { createBadgeRefreshQueue } from "../badgeRefreshQueue.js";

test("polling shares a request and a burst of invalidations runs one fresh request after it", async () => {
  const requests = [];
  const refresh = createBadgeRefreshQueue(isCurrent => new Promise(resolve => requests.push({ resolve, isCurrent })));
  const first = refresh(false);
  await Promise.resolve();
  assert.equal(requests.length, 1);
  assert.equal(refresh(false), first);
  assert.equal(requests[0].isCurrent(), true);
  for (let i = 0; i < 50; i++) assert.equal(refresh(), first);
  assert.equal(requests[0].isCurrent(), false);
  requests[0].resolve();
  await Promise.resolve();
  assert.equal(requests.length, 2);
  assert.equal(requests[1].isCurrent(), true);
  requests[1].resolve();
  await first;
  assert.equal(requests.length, 2);
});

test("an invalidation after a failed request still refreshes", async () => {
  let attempts = 0;
  let rejectFirst;
  const refresh = createBadgeRefreshQueue(() => {
    attempts++;
    if (attempts === 1) return new Promise((_, reject) => { rejectFirst = reject; });
  });
  const result = refresh();
  await Promise.resolve();
  refresh();
  rejectFirst(new Error("network"));
  await result;
  assert.equal(attempts, 2);
});
