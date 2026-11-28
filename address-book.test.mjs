import assert from "node:assert/strict";
import test from "node:test";
import { maximumEntries, normalizeId, remove, upsert } from "./address-book.mjs";

test("accepts legacy IDs and canonical relay IDs", () => {
  const relayId = "a".repeat(42) + "A";
  assert.equal(normalizeId(relayId), relayId);
  assert.equal(normalizeId("12 34"), "1234");
  assert.throws(() => normalizeId("a".repeat(43)));
});

test("edits existing entries and enforces the 500-device limit", () => {
  let entries = [];
  for (let index = 1; index <= maximumEntries; index++) {
    entries = upsert(entries, String(index), "");
  }
  assert.throws(() => upsert(entries, "501", ""), /500/);
  entries = upsert(entries, " 1 ", " Werk ");
  assert.deepEqual(entries[0], { id: "1", name: "Werk" });
  assert.equal(entries.length, 500);
  entries = upsert(remove(entries, "1"), "501", "Laptop");
  assert.equal(entries.length, 500);
  assert.equal(entries.at(-1).name, "Laptop");
});
