import Link from "next/link";
import { api, download, getAll, type Document, type Job } from "@/lib/api";
import { useLoad } from "@/lib/use-load";
import { Alert } from "./alert";
import { SendForm } from "./send-form";

/** The same limit as in the API. Checked here too, because a much larger file ends in a broken connection instead of a message. */
const MAX_MB = 50;

export function Documents({ projectId }: { projectId: string }) {
  const { data: documents, error, reload } = useLoad(() => getAll<Document>(`/projects/${projectId}/documents`));
  return (
    <>
      <h2>Documents</h2>
      <Alert>{error}</Alert>
      <ul className="space-y-4">
        {documents?.map((document) => (
          <li key={document.id}>
            {document.name}
            <ul className="space-y-1 pl-6">
              {document.versions.map((version) => (
                <li key={version.id} className="space-y-1">
                  <SendForm send={() => download(`/document-versions/${version.id}/file`, version.fileName)}>
                    <span>
                      Version {version.number}: {version.fileName}{" "}
                      <small>
                        {version.uploadedBy.name}, {new Date(version.uploadedAt).toLocaleString()}
                      </small>
                    </span>
                    <button aria-label={`Download version ${version.number} of ${document.name}`}>Download</button>
                  </SendForm>
                  {version.jobId && <JobStatus id={version.jobId} />}
                </li>
              ))}
            </ul>
            <Upload label="New version" path={`/documents/${document.id}/versions`} onSent={reload} />
          </li>
        ))}
      </ul>
      <Upload label="New document" path={`/projects/${projectId}/documents`} onSent={reload} />
      <p>Word (.docx) or PDF, up to {MAX_MB} MB. The AI drafts tasks from it.</p>
    </>
  );
}

function Upload({ label, path, onSent }: { label: string; path: string; onSent: () => void }) {
  async function upload(form: FormData) {
    if ((form.get("file") as File).size > MAX_MB * 1024 * 1024) throw new Error(`The file is larger than ${MAX_MB} MB.`);
    await api(path, { method: "POST", form });
  }
  return (
    <SendForm clear send={upload} onSent={onSent}>
      <label>
        {label} <input name="file" type="file" accept=".docx,.pdf" required />
      </label>
      <button>Upload</button>
    </SendForm>
  );
}

const isWorking = (job: Job) => job.status === "Waiting" || job.status === "Running";

/** What the AI is doing with one uploaded file. Asks again every few seconds until it is done. */
export function JobStatus({ id, onDone }: { id: string; onDone?: () => void }) {
  const { data: job, error, reload } = useLoad(async () => {
    const next = await api<Job>(`/jobs/${id}`);
    if (!isWorking(next)) onDone?.();
    return next;
  }, isWorking);
  return (
    <>
      <p role="status">
        {job && isWorking(job) && "Drafting…"}
        {job?.status === "Failed" && `Drafting failed: ${job.error}`}
        {job?.status === "Done" && (job.hasRequirements === false ? "I found no requirements here." : "The drafts are ready.")}
      </p>
      <Alert>{error}</Alert>
      {/* Only the page of the drafts waits for the end, and it needs no link to itself. */}
      {job?.draftBatchId && !onDone && <Link href={`/batches/${job.draftBatchId}`}>Open the drafts</Link>}
      {job?.status === "Failed" && (
        <SendForm send={() => api(`/jobs/${id}/retry`, { method: "POST" })} onSent={reload}>
          <button>Try again</button>
        </SendForm>
      )}
    </>
  );
}
