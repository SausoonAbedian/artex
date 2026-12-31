import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { JobStatus } from "./documents";

const fetchMock = vi.fn<typeof fetch>();
const job = (fields: object) => async () => Response.json({ error: null, hasRequirements: null, ...fields });
const settle = (ms = 0) => act(() => vi.advanceTimersByTimeAsync(ms));

beforeEach(() => {
  vi.useFakeTimers();
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

test("says Drafting… until the job is done, also through a lost connection, and then stops asking", async () => {
  fetchMock
    .mockImplementationOnce(job({ status: "Waiting" }))
    .mockRejectedValueOnce(new TypeError("fetch failed"))
    .mockImplementationOnce(job({ status: "Running" }))
    .mockImplementation(job({ status: "Done", hasRequirements: true }));
  render(<JobStatus id="j" />);
  await settle();
  expect(screen.getByRole("status").textContent).toBe("Drafting…");
  await settle(3000);
  expect(screen.getByRole("alert").textContent).toContain("isn't answering");
  await settle(3000);
  expect(screen.getByRole("status").textContent).toBe("Drafting…");
  await settle(3000);
  expect(screen.getByRole("status").textContent).toBe("The drafts are ready.");
  await settle(30_000);
  expect(fetchMock).toHaveBeenCalledTimes(4);
});

test("a document without requirements says so", async () => {
  fetchMock.mockImplementation(job({ status: "Done", hasRequirements: false }));
  render(<JobStatus id="j" />);
  await settle();
  expect(screen.getByRole("status").textContent).toBe("I found no requirements here.");
});

test("Try again starts a failed job again", async () => {
  fetchMock
    .mockImplementationOnce(job({ status: "Failed", error: "There is no key." }))
    .mockImplementationOnce(job({ status: "Waiting" }))
    .mockImplementation(job({ status: "Waiting" }));
  render(<JobStatus id="j" />);
  await settle();
  expect(screen.getByRole("status").textContent).toBe("Drafting failed: There is no key.");
  fireEvent.click(screen.getByRole("button", { name: "Try again" }));
  await settle();
  expect(fetchMock.mock.calls[1]).toMatchObject(["/api/jobs/j/retry", { method: "POST" }]);
  expect(screen.getByRole("status").textContent).toBe("Drafting…");
});

test("a finished redo, which has no answer about requirements, leads to the drafts", async () => {
  fetchMock.mockImplementation(job({ status: "Done", draftBatchId: "b" }));
  render(<JobStatus id="j" />);
  await settle();
  expect(screen.getByRole("status").textContent).toBe("The drafts are ready.");
  expect(screen.getByRole("link").getAttribute("href")).toBe("/batches/b");
});
