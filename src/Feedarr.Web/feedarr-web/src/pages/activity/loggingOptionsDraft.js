export function configurableGroups(catalog, policy) {
  const policies = new Map((policy?.events ?? []).map(event => [event.id, event]));
  const byFamily = new Map();
  for (const event of catalog.events) {
    if (!event.collectableInLogs) continue;
    if (!byFamily.has(event.family)) byFamily.set(event.family, []);
    byFamily.get(event.family).push({ ...event, lockReason: policies.get(event.id)?.lockReason });
  }
  return catalog.families.filter(family => byFamily.has(family.id))
    .map(family => ({ ...family, items: byFamily.get(family.id) }));
}

function familyDefault(draft, event) {
  return draft.families[event.family] ?? (event.defaultActivation !== "opt-in");
}

export function eventEnabled(draft, event) {
  return event.required || (draft.events[event.id] ?? familyDefault(draft, event));
}

export function replayLoggingEdits(base, groups, edits) {
  let draft = { minimumLevel: base.minimumLevel, families: { ...base.families }, events: { ...base.events } };
  for (const edit of edits) {
    if (edit.type === "reset") {
      draft = { minimumLevel: "Information", families: {}, events: {} };
    } else if (edit.type === "level") {
      draft.minimumLevel = edit.value;
    } else if (edit.type === "event") {
      const { item, value } = edit;
      if (item.required) continue;
      if (value === familyDefault(draft, item)) delete draft.events[item.id];
      else draft.events[item.id] = value;
    } else {
      for (const group of groups) {
        if (edit.type === "family" && group.id !== edit.id) continue;
        const configurable = group.items.filter(item => !item.required);
        if (!configurable.length) continue;
        if (edit.value && !configurable.some(item => item.defaultActivation === "opt-in")) delete draft.families[group.id];
        else draft.families[group.id] = edit.value;
        for (const item of configurable) delete draft.events[item.id];
      }
    }
  }
  return draft;
}

export function loggingDraftChanged(base, draft) {
  const same = (left = {}, right) => Object.keys(left ?? {}).length === Object.keys(right).length &&
    Object.keys(right).every(key => left?.[key] === right[key]);
  return draft.minimumLevel !== base.minimumLevel ||
    !same(base.families, draft.families) || !same(base.events, draft.events);
}
