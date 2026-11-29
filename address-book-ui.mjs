import { addressBookKey, remove, upsert } from "./address-book.mjs";

const form = document.querySelector("#connection");
const connectionId = document.querySelector("#connection-id");
const name = document.querySelector("#computer-name");
const list = document.querySelector("#computers");
const status = document.querySelector("#status");
const legacyKey = "angrydesk.connectionId";

function readEntries() {
  const stored = localStorage.getItem(addressBookKey);
  if (stored !== null) return JSON.parse(stored);
  const previous = localStorage.getItem(legacyKey);
  return previous ? upsert([], previous, "") : [];
}

function render() {
  list.replaceChildren();
  for (const entry of readEntries()) {
    const row = document.createElement("li");
    const label = document.createElement("span");
    label.textContent = entry.name ? `${entry.name} (${entry.id})` : entry.id;
    const edit = document.createElement("button");
    edit.type = "button";
    edit.textContent = "Bewerken";
    edit.addEventListener("click", () => {
      connectionId.value = entry.id;
      name.value = entry.name;
      name.focus();
    });
    const deleteButton = document.createElement("button");
    deleteButton.type = "button";
    deleteButton.textContent = "Verwijderen";
    deleteButton.addEventListener("click", () => change((entries) => remove(entries, entry.id), "Computer verwijderd."));
    row.append(label, edit, deleteButton);
    list.append(row);
  }
}

async function change(update, message) {
  try {
    await navigator.locks.request(addressBookKey, () => {
      const entries = update(readEntries());
      localStorage.setItem(addressBookKey, JSON.stringify(entries));
      render();
    });
    status.textContent = message;
  } catch (error) {
    status.textContent = error instanceof Error ? error.message : "Het adresboek kon niet worden aangepast.";
  }
}

try {
  connectionId.value = localStorage.getItem(legacyKey) ?? "";
  render();
} catch {
  status.textContent = "Het adresboek kon niet worden geopend.";
}

form.addEventListener("submit", (event) => {
  event.preventDefault();
  const id = connectionId.value;
  const computerName = name.value;
  change((entries) => upsert(entries, id, computerName), "Computer opgeslagen.");
});

window.addEventListener("storage", (event) => {
  if (event.key === addressBookKey || event.key === null) render();
});
