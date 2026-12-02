import { useState } from "react";
import { getValidSession } from "../auth/oidc";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
type Props = { projectId: string; versionId: string; digest: string; panel: "startup" | "aineh" };

export function ProjectPrivateDocumentDownload({ projectId, versionId, digest, panel }: Props) {
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);

  async function download() {
    setBusy(true);
    setFailed(false);
    try {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const route = panel === "startup" ? "/api/v1/startup-panel/projects/" : "/api/v1/creative-house/project-organization-review/";
      const response = await fetch(base + route + encodeURIComponent(projectId) + "/private-document/" + encodeURIComponent(versionId), {
        cache: "no-store",
        headers: { Authorization: "Bearer " + session.accessToken, Accept: "application/pdf" },
      });
      if (!response.ok || response.headers.get("content-type")?.split(";")[0] !== "application/pdf")
        throw new Error("document_unavailable");
      const blob = await response.blob();
      const hash = await crypto.subtle.digest("SHA-256", await blob.arrayBuffer());
      const actual = Array.from(new Uint8Array(hash), value => value.toString(16).padStart(2, "0")).join("");
      if (actual !== digest) throw new Error("document_digest_mismatch");

      const url = URL.createObjectURL(blob);
      const link = document.createElement("a");
      link.href = url;
      link.download = "project-document.pdf";
      link.click();
      window.setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch {
      setFailed(true);
    } finally {
      setBusy(false);
    }
  }

  return <>
    <button type="button" className="aineh-action" disabled={busy} onClick={() => void download()}>
      {busy ? "در حال دریافت…" : "دریافت مدرک PDF"}
    </button>
    {failed && <p role="alert">دریافت یا صحت‌سنجی مدرک تأیید نشد.</p>}
  </>;
}
