export const addressBookKey = "angrydesk.addressBook";
export const maximumEntries = 500;

export function normalizeId(input) {
  const id = input.trim();
  const legacyId = id.replaceAll(" ", "");
  if (/^[0-9]{1,40}$/.test(legacyId)) return legacyId;
  if (/^[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]$/.test(id)) return id;
  throw new Error("Vul een geldig AngryDesk-ID in.");
}

export function upsert(entries, input, name) {
  const id = normalizeId(input);
  const existing = entries.find((entry) => entry.id === id);
  if (!existing && entries.length >= maximumEntries) {
    throw new Error("Het adresboek bevat al 500 computers.");
  }
  const entry = { id, name: name.trim().slice(0, 80) };
  return existing
    ? entries.map((saved) => saved.id === id ? entry : saved)
    : [...entries, entry];
}

export function remove(entries, id) {
  return entries.filter((entry) => entry.id !== id);
}
