import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { BatchView } from "./batch-view";

const project = { id: "p", name: "Shop", estimateOn: true, deadlineOn: false, priorityOn: false, timeSpentOn: false, difficultyOn: false };
const draft = (id: string, fields: object = {}) => ({
  id, parentId: null as string | null, title: id, description: "", sourceLine: 1, estimateHours: null, deadline: null, priority: null, difficulty: null, looksLike: null as object | null, links: [], ...fields,
});
const mark = { task: { id: "t", title: "Old login" }, certainty: "SameTask", reason: "Same words", choice: null };
const page = (...items: unknown[]) => ({ items, total: items.length });

let batch: Record<string, unknown>;
let drafts: ReturnType<typeof draft>[];
let jobs: Record<string, object>;
let refusal: string | undefined;
const sent: { path: string; method?: string; body: unknown }[] = [];
const settle = (ms = 0) => act(() => vi.advanceTimersByTimeAsync(ms));

beforeEach(() => {
  vi.useFakeTimers();
  batch = { projectId: "p", documentVersionId: "v", duplicatesChecked: true, approvedBy: null, approvedAt: null };
  drafts = [draft("Login", { looksLike: mark }), draft("qa", { parentId: "Login", title: "<b>QA</b>" })];
  jobs = { first: { status: "Done", error: null, hasRequirements: true, draftBatchId: "b" } };
  refusal = undefined;
  sent.length = 0;
  vi.stubGlobal("confirm", vi.fn(() => true));
  vi.stubGlobal("fetch", async (url: string, init: RequestInit) => {
    const { pathname, searchParams } = new URL(url, "http://localhost");
    const path = pathname.replace("/api", "");
    if (init.method !== "GET") {
      sent.push({ path, method: init.method, body: init.body && JSON.parse(String(init.body)) });
      return refusal ? Response.json({ detail: refusal }, { status: 409 }) : Response.json({});
    }
    const from = (Number(searchParams.get("page") ?? 1) - 1) * 100;
    return Response.json({
      "/batches/b": { ...batch, drafts: { items: drafts.slice(from, from + 100), total: drafts.length } },
      "/projects/p": project,
      "/projects/p/documents": page({ id: "d", name: "Spec", versions: [{ id: "v", number: 2, fileName: "spec.docx", jobId: Object.keys(jobs).at(-1) }] }),
      ...Object.fromEntries(Object.entries(jobs).map(([id, job]) => [`/jobs/${id}`, job])),
    }[path]);
  });
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

async function show() {
  render(<BatchView id="b" />);
  await settle();
}

async function openDraft(name: string) {
  const details = screen.getByLabelText(`Edit, redo or remove ${name}`).closest("details")!;
  details.open = true;
  fireEvent(details, new Event("toggle"));
  await settle();
  return within(details);
}

test("shows the whole tree, also past the first page, with AI text as text", async () => {
  drafts.push(...Array.from({ length: 120 }, (_, i) => draft(`Draft ${i}`)));
  await show();
  const items = screen.getAllByRole("listitem");
  expect(items).toHaveLength(122);
  expect(items[0].contains(items[1])).toBe(true);
  expect(items[1].textContent).toContain("<b>QA</b> Line 1");
});

test("a choice for a duplicate is sent, and can be taken back", async () => {
  await show();
  expect(screen.getByRole("link", { name: "Old login" }).getAttribute("href")).toBe("/tasks/t");
  for (const value of ["DropDraft", ""]) {
    fireEvent.change(screen.getByLabelText("What to do with Login"), { target: { value } });
    fireEvent.click(screen.getByRole("button", { name: "Save choice" }));
    await settle();
    expect(sent.at(-1)).toEqual({ path: "/drafts/Login", method: "PATCH", body: { duplicateChoice: value || null } });
  }
});

test("moving a draft sends only its new parent", async () => {
  await show();
  const form = await openDraft("<b>QA</b>");
  expect(form.queryByLabelText("Assigned to")).toBeNull();
  fireEvent.change(form.getByLabelText("Under"), { target: { value: "" } });
  fireEvent.click(form.getByRole("button", { name: "Save" }));
  await settle();
  expect(sent).toEqual([{ path: "/drafts/qa", method: "PATCH", body: { parentId: null } }]);
});

test("after a redo it follows the job, and shows the new drafts when the job is done", async () => {
  await show();
  const form = await openDraft("Login");
  jobs.redo = { ...jobs.first, status: "Running", hasRequirements: null };
  fireEvent.change(form.getByLabelText(/What should change/), { target: { value: "split" } });
  fireEvent.click(form.getByRole("button", { name: "Redo" }));
  await settle();
  expect(sent).toEqual([{ path: "/drafts/Login/redo", method: "POST", body: { note: "split" } }]);
  expect(screen.getByRole("status").textContent).toBe("Drafting…");
  drafts = [draft("Login"), draft("Form", { parentId: "Login" })];
  jobs.redo = { ...jobs.redo, status: "Done" };
  await settle(3000);
  expect(screen.getByRole("status").textContent).toBe("The drafts are ready.");
  expect(screen.getByText("Form")).toBeTruthy();
});

test("approving asks first, and a refusal shows the API's own message", async () => {
  await show();
  const approve = screen.getByRole("button", { name: "Approve the drafts" });
  vi.mocked(confirm).mockReturnValueOnce(false);
  fireEvent.click(approve);
  await settle();
  expect(sent).toEqual([]);
  refusal = "Drafts that look like an existing task and still need a choice: 1.";
  fireEvent.click(approve);
  await settle();
  expect(sent).toMatchObject([{ path: "/batches/b/approve", method: "POST" }]);
  expect(screen.getByText(refusal).getAttribute("role")).toBe("alert");
});

test("an approved batch can only be read", async () => {
  Object.assign(batch, { approvedBy: { id: "u", name: "Ani" }, approvedAt: "2026-12-31T10:00:00Z" });
  drafts[0].looksLike = { ...mark, choice: "KeepBoth" };
  await show();
  expect(screen.getByText(/Approved by Ani/)).toBeTruthy();
  expect(screen.getByText(/Keep both/)).toBeTruthy();
  expect(screen.queryAllByRole("button")).toEqual([]);
});
