// Remove sample records written by older Emdad panel builds. These were local-only
// fixtures and must never be shown as real payments or fund allocations.
const legacyCollections = [
  {
    key: "mah.fundProjectPaymentRequests.v1",
    eventName: "moon:fund-project-payments-changed",
  },
  {
    key: "mah.fundSynergyRequests.v2",
    eventName: "moon:fund-synergy-requests-changed",
  },
];

function removeLegacySamples() {
  if (typeof window === "undefined") return;

  for (const collection of legacyCollections) {
    try {
      const raw = window.localStorage.getItem(collection.key);
      if (!raw) continue;

      const parsed: unknown = JSON.parse(raw);
      if (!Array.isArray(parsed)) continue;

      const realRecords = parsed.filter((record) => {
        if (!record || typeof record !== "object") return true;
        const id = (record as { id?: unknown }).id;
        return typeof id !== "string" || !id.startsWith("demo-");
      });

      if (realRecords.length !== parsed.length) {
        window.localStorage.setItem(collection.key, JSON.stringify(realRecords));
        window.dispatchEvent(new CustomEvent(collection.eventName));
      }
    } catch {
      // Keep user data intact when storage is unavailable or malformed.
    }
  }
}

removeLegacySamples();
