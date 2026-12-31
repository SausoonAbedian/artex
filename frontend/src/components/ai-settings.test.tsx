import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, test, vi } from "vitest";
import { AiSettings } from "./ai-settings";

afterEach(cleanup);

test("each job shows its model, a change is sent, and a model in use cannot be removed", async () => {
  const fetchMock = vi.fn(async (url: string, init: RequestInit) => {
    if (init.method === "PUT") return new Response(null, { status: 204 });
    return Response.json(
      url.includes("models")
        ? [{ id: "h", name: "claude-haiku" }, { id: "s", name: "claude-sonnet" }, { id: "o", name: "claude-opus" }]
        : [{ job: "Drafting", modelId: "s" }, { job: "RequirementsCheck", modelId: "h" }],
    );
  });
  vi.stubGlobal("fetch", fetchMock);
  render(<AiSettings />);
  const drafting = await screen.findByLabelText<HTMLSelectElement>("Draft the task tree");
  expect(drafting.value).toBe("s");
  expect(screen.getAllByRole("button", { name: /^Remove/ }).map((button) => button.getAttribute("aria-label"))).toEqual(["Remove claude-opus"]);
  fireEvent.change(drafting, { target: { value: "o" } });
  fireEvent.click(screen.getByRole("button", { name: "Save: Draft the task tree" }));
  await waitFor(() => expect(fetchMock).toHaveBeenCalledWith("/api/ai-settings/Drafting", expect.objectContaining({ method: "PUT", body: '{"modelId":"o"}' })));
});
