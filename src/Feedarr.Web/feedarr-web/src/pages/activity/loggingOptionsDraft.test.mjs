import test from "node:test";
import assert from "node:assert/strict";
import { configurableGroups, eventEnabled, replayLoggingEdits } from "./loggingOptionsDraft.js";

const catalogue = {
  families: [{ id: "sources" }, { id: "posters" }, { id: "console" }],
  events: [
    { id: "start", family: "sources", collectableInLogs: true },
    { id: "finish", family: "sources", collectableInLogs: true },
    { id: "audit", family: "sources", collectableInLogs: true, required: true },
    { id: "poster", family: "posters", collectableInLogs: true },
    { id: "candidate", family: "console", collectableInLogs: false },
  ],
};
const groups = configurableGroups(catalogue, { events: [{ id: "audit", lockReason: "transactional_audit" }] });
const [start, finish, audit] = groups[0].items;

test("family edits normalize their own overrides and leave protected events and other families alone", () => {
  const base = { minimumLevel: "Error", families: { sources: false }, events: { start: true, poster: false } };
  assert.deepEqual(groups.map(group => group.id), ["sources", "posters"]);
  assert.equal(audit.lockReason, "transactional_audit");
  let draft = replayLoggingEdits(base, groups, [{ type: "family", id: "sources", value: false }]);
  assert.deepEqual(draft.events, { poster: false });
  assert.equal(eventEnabled(draft, start), false);
  assert.equal(eventEnabled(draft, audit), true);
  draft = replayLoggingEdits(base, groups, [{ type: "family", id: "sources", value: true }]);
  assert.deepEqual(draft.families, {});
  assert.deepEqual(draft.events, { poster: false });
});

test("replaying an individual edit on a newer policy preserves unrelated changes", () => {
  const edit = { type: "event", item: start, value: true };
  const draft = replayLoggingEdits({ minimumLevel: "Warning", families: { sources: false }, events: { poster: false } }, groups, [edit]);
  assert.equal(draft.minimumLevel, "Warning");
  assert.deepEqual(draft.events, { start: true, poster: false });
  assert.equal(eventEnabled(draft, start), true);
  assert.equal(eventEnabled(draft, finish), false);
});

test("opt-in events start unchecked, respect migrated overrides and can be selected in bulk", () => {
  const item = { id: "opt-in", family: "sources", collectableInLogs: true, defaultActivation: "opt-in" };
  const expandedGroups = configurableGroups({ ...catalogue, events: [...catalogue.events, item] });
  const base = { minimumLevel: "Information", families: { sources: true }, events: { [item.id]: false } };
  assert.equal(eventEnabled(base, item), false);
  assert.equal(eventEnabled(base, start), true);
  let draft = replayLoggingEdits(base, expandedGroups, [{ type: "event", item, value: true }]);
  assert.equal(eventEnabled(draft, item), true);
  draft = replayLoggingEdits(base, expandedGroups, [{ type: "family", id: "sources", value: true }]);
  assert.equal(draft.families.sources, true);
  assert.equal(item.id in draft.events, false);
  assert.equal(eventEnabled(draft, item), true);
  draft = replayLoggingEdits(base, expandedGroups, [{ type: "reset" }]);
  assert.equal(eventEnabled(draft, item), false);
  assert.equal(eventEnabled(draft, start), true);
  draft = replayLoggingEdits(draft, expandedGroups, [{ type: "global", value: true }]);
  assert.equal(eventEnabled(draft, item), true);
  draft = replayLoggingEdits(draft, expandedGroups, [{ type: "global", value: false }]);
  assert.equal(eventEnabled(draft, item), false);
  assert.equal(eventEnabled(draft, audit), true);
});
