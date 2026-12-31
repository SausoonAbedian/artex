import { expect, test } from "vitest";
import type { TaskRow } from "./api";
import { byParent } from "./tree";

const task = (id: string, parentId: string | null) => ({ id, parentId }) as TaskRow;

test("groups the tasks under their parents, in the list's order", () => {
  const tree = byParent([task("a", null), task("b", "a"), task("c", null), task("d", "a")]);
  expect(tree.get(null)?.map((t) => t.id)).toEqual(["a", "c"]);
  expect(tree.get("a")?.map((t) => t.id)).toEqual(["b", "d"]);
});

test("a task whose parent is not in the list is shown at the top, not lost", () => {
  expect(byParent([task("b", "gone")]).get(null)?.map((t) => t.id)).toEqual(["b"]);
});
