"use strict";

const passwordForm = document.querySelector("#password-form");
const password = document.querySelector("#password");
const status = document.querySelector("#status");

function openVault() {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open("angrydesk", 1);
    request.onupgradeneeded = () => request.result.createObjectStore("credentials");
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

function saveCredential(db, credential) {
  return new Promise((resolve, reject) => {
    const transaction = db.transaction("credentials", "readwrite");
    transaction.objectStore("credentials").put(credential, "connection");
    transaction.oncomplete = resolve;
    transaction.onabort = () => reject(transaction.error);
  });
}

passwordForm.addEventListener("submit", async (event) => {
  event.preventDefault();
  const button = passwordForm.querySelector("button");
  button.disabled = true;
  let db;
  try {
    const key = await crypto.subtle.generateKey({ name: "AES-GCM", length: 256 }, false, ["encrypt", "decrypt"]);
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const ciphertext = await crypto.subtle.encrypt({ name: "AES-GCM", iv }, key, new TextEncoder().encode(password.value));
    db = await openVault();
    await saveCredential(db, { key, iv, ciphertext });
    password.value = "";
    status.textContent = "Verbindingswachtwoord aangepast en opgeslagen.";
  } catch {
    status.textContent = "Opslaan is mislukt. Open de client via HTTPS en controleer de browseropslag.";
  } finally {
    db?.close();
    button.disabled = false;
  }
});
