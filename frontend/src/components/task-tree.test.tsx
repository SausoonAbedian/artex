import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, test } from "vitest";
import type { TaskRow } from "@/lib/api";
import { TaskOptions, TaskTree } from "./task-tree";

afterEach(cleanup);

const task = (fields: Partial<TaskRow>): TaskRow => ({
  id: "a", parentId: null, title: "Login", assignedTo: null, status: "New", cancelReason: null, accepted: false, superseded: false,
  estimateHours: null, deadline: null, priority: null, difficulty: null, ...fields,
});

test("shows a child inside its parent, with the reason next to the status", () => {
  render(<TaskTree tasks={[task({}), task({ id: "b", parentId: "a", title: "<b>QA</b>", status: "Cancelled", cancelReason: "scope change", estimateHours: 0 })]} />);
  const [parent, child] = screen.getAllByRole("listitem");
  expect(parent.contains(child)).toBe(true);
  // The title is text, never HTML.
  expect(child.textContent).toBe("<b>QA</b> Cancelled: scope change · Estimate 0 h");
});

test("offers the tasks in the order of the tree", () => {
  render(<select><TaskOptions tasks={[task({}), task({ id: "b", title: "Pay" }), task({ id: "c", parentId: "a", title: "QA" })]} /></select>);
  expect(screen.getAllByRole("option").map((option) => option.textContent)).toEqual(["Login", "– QA", "Pay"]);
});
