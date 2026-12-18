// Browser services for TEdit5.Browser: persistent files, downloads and page state.
const DATABASE = "tedit", STORE = "files";
let database;

function open() {
  return database ??= new Promise((resolve, reject) => {
    const request = indexedDB.open(DATABASE, 1);
    request.onupgradeneeded = () => request.result.createObjectStore(STORE);
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
    request.onblocked = () => reject(new Error("Browser storage is blocked."));
  });
}

async function transact(mode, action) {
  const db = await open();
  return new Promise((resolve, reject) => {
    const transaction = db.transaction(STORE, mode);
    const request = action(transaction.objectStore(STORE));
    // Resolve writes on commit. A quota error can arrive after the request itself succeeds.
    transaction.oncomplete = () => resolve(request?.result);
    transaction.onerror = transaction.onabort = () => reject(transaction.error ?? new Error("Browser storage failed."));
  });
}

export async function listFiles() {
  return (await transact("readonly", store => store.getAllKeys())).map(String);
}

const loaded = new Map();
// Two steps, because an async interop call cannot return a byte array.
export async function loadFile(path) {
  const entry = await transact("readonly", store => store.get(path));
  if (!entry) return -1;
  loaded.set(path, entry.bytes);
  return entry.modified;
}
export async function fetchFile(url, timeoutMs = 0) {
  const response = await fetch(
    new URL(url, import.meta.url),
    timeoutMs > 0 ? { signal: AbortSignal.timeout(timeoutMs) } : undefined);
  if (!response.ok) throw new Error(`${url}: ${response.status}`);
  loaded.set(url, new Uint8Array(await response.arrayBuffer()));
}
export function takeFile(path) {
  const bytes = loaded.get(path);
  loaded.delete(path);
  return bytes;
}

// The view points into WebAssembly memory, which the caller reuses. Copy before the first await.
export function storeFile(path, view, modified) {
  const bytes = view.slice();
  return transact("readwrite", store => store.put({ bytes, modified }, path)).then(() => {});
}
export function deleteFile(path) {
  return transact("readwrite", store => store.delete(path)).then(() => {});
}

export function download(name, view) {
  const url = URL.createObjectURL(new Blob([view.slice()], { type: "application/octet-stream" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 60000);
}

export function openUrl(url) { window.open(url, "_blank", "noopener"); }
export function setTitle(title) { document.title = title; }
export function reload() { unsaved = false; location.reload(); }
export function setLanguage(code) {
  try { localStorage.setItem("tedit.language", code); } catch { /* Storage can be disabled. */ }
}
// Ask the browser not to evict saved worlds under storage pressure.
export async function keepStorage() { return await navigator.storage?.persist?.() ?? false; }

// Which desktop system the page runs on: "windows", "mac", "linux", or "" for phones, tablets and anything else.
export function system() {
  // A tablet can ask for desktop pages and then reports Linux or macOS. Its main pointer is still a finger.
  if (navigator.userAgentData?.mobile || matchMedia("(pointer: coarse)").matches
      || /android|iphone|ipad/i.test(navigator.userAgent)) return "";
  const name = (navigator.userAgentData?.platform ?? navigator.platform ?? "").toLowerCase();
  return name.startsWith("win") ? "windows" : name.startsWith("mac") ? "mac" : name.includes("linux") ? "linux" : "";
}

// Avalonia opens the file picker without an id, so the browser has no folder to return to for each kind of file.
// With an id it reopens the folder used last for that kind, and starts in Documents the first time.
// This runs before Avalonia loads its storage script, which keeps the function it finds then.
const picker = globalThis.showOpenFilePicker;
if (picker) globalThis.showOpenFilePicker = options => {
  const kind = Object.values(options?.types?.[0]?.accept ?? {})[0]?.[0]?.replace(/[^a-z0-9]/gi, "");
  return picker.call(globalThis, { ...options, id: (kind || "files").slice(0, 32), startIn: options?.startIn ?? "documents" });
};

let unsaved = false;
export function setUnsaved(value) { unsaved = value; }
window.addEventListener("beforeunload", event => { if (unsaved) event.preventDefault(); });

export function ready() { document.getElementById("splash")?.remove(); }
export function fail(message) {
  const splash = document.getElementById("splash");
  if (!splash) return;
  splash.classList.add("failed");
  splash.querySelector("p").textContent = message;
}
