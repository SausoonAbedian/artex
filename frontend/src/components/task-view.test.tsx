import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { TaskView } from "./task-view";

const ani = { id: "u1", name: "Ani" };
const project = { id: "p", name: "Shop", estimateOn: true, deadlineOn: false, priorityOn: false, timeSpentOn: false, difficultyOn: false };
const row = { id: "t", parentId: null, title: "Login", assignedTo: ani, status: "New", cancelReason: null, accepted: false, estimateHours: 2, deadline: null, priority: null, difficulty: null };
const other = { ...row, id: "o", title: "Pay", superseded: false };
const task = {
  ...row, projectId: "p", description: "One\r\nTwo", supersededReason: null, supersededBy: null, createdBy: ani, createdAt: "2026-12-31T10:00:00Z", totalHours: null,
  links: { items: [], total: 0 },
};
const page = (...items: unknown[]) => ({ items, total: items.length });
const history = [
  { id: "h2", user: ani, time: "2026-12-31T11:00:00Z", action: "moved", oldValue: { parentId: "o" }, newValue: { parentId: null } },
  { id: "h1", user: ani, time: "2026-12-31T10:00:00Z", action: "created", oldValue: null, newValue: { title: "Login" } },
];

const sent: { path: string; method?: string; body: unknown }[] = [];

beforeEach(() => {
  sent.length = 0;
  vi.stubGlobal("fetch", async (url: string, init: RequestInit) => {
    const path = url.replace(/^\/api|\?.*/g, "");
    if (init.method !== "GET") {
      sent.push({ path, method: init.method, body: JSON.parse(String(init.body)) });
      return Response.json({});
    }
    return Response.json({ "/tasks/t": task, "/projects/p": project, "/projects/p/tasks": page({ ...row, superseded: false }, other), "/tasks/t/time": page(), "/tasks/t/history": page(...history) }[path]);
  });
});
afterEach(cleanup);

test("saving sends only what the user changed", async () => {
  render(<TaskView id="t" />);
  fireEvent.change(await screen.findByLabelText("Title"), { target: { value: "Log in" } });
  fireEvent.change(screen.getByLabelText("Estimate in hours"), { target: { value: "" } });
  fireEvent.click(screen.getByRole("button", { name: "Save" }));
  await waitFor(() => expect(sent).toEqual([{ path: "/tasks/t", method: "PATCH", body: { title: "Log in", estimateHours: null } }]));
});

test("a field that is off is not shown", async () => {
  render(<TaskView id="t" />);
  await screen.findByLabelText("Title");
  expect(screen.queryByLabelText("Deadline")).toBeNull();
  expect(screen.queryByText("Time spent")).toBeNull();
});

test("cancelling asks for the reason, and other statuses send none", async () => {
  render(<TaskView id="t" />);
  const status = await screen.findByLabelText("Status");
  fireEvent.change(status, { target: { value: "Cancelled" } });
  fireEvent.change(screen.getByLabelText("Because"), { target: { value: "scope change" } });
  fireEvent.click(screen.getByRole("button", { name: "Change status" }));
  await waitFor(() => expect(sent.at(-1)?.body).toEqual({ status: "Cancelled", cancelReason: "scope change" }));
  fireEvent.change(status, { target: { value: "Closed" } });
  fireEvent.click(screen.getByRole("button", { name: "Change status" }));
  await waitFor(() => expect(sent.at(-1)?.body).toEqual({ status: "Closed" }));
});

test("the history names tasks instead of their IDs", async () => {
  render(<TaskView id="t" />);
  expect(await screen.findByText("parent: Pay → nothing")).toBeTruthy();
});

test("a task cannot be picked as its own parent or link", async () => {
  render(<TaskView id="t" />);
  for (const name of ["Under", "Other task"]) {
    const list = within(await screen.findByLabelText(name));
    expect(list.getByRole<HTMLOptionElement>("option", { name: "Login" }).disabled).toBe(true);
    expect(list.getByRole<HTMLOptionElement>("option", { name: "Pay" }).disabled).toBe(false);
  }
});
