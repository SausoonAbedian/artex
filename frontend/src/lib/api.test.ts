import { beforeEach, expect, test, vi } from "vitest";
import { api, changes, getAll } from "./api";
import { getSession, setSession } from "./session";

const fetchMock = vi.fn<typeof fetch>();
const answer = (body: unknown, status = 200) => Response.json(body, { status });

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  setSession({ token: "secret", user: { id: "1", name: "Ani" } });
});

test("sends the token in the header and never in the address", async () => {
  fetchMock.mockResolvedValue(answer({}));
  await api("/projects/1");
  const [url, init] = fetchMock.mock.calls[0];
  expect(url).toBe("/api/projects/1");
  expect(new Headers(init?.headers).get("Authorization")).toBe("Bearer secret");
});

test("loads every page of a list", async () => {
  fetchMock.mockResolvedValueOnce(answer({ items: [1, 2], total: 3 })).mockResolvedValueOnce(answer({ items: [3], total: 3 }));
  expect(await getAll("/projects")).toEqual([1, 2, 3]);
  expect(fetchMock.mock.calls.map(([url]) => url)).toEqual(["/api/projects?pageSize=100&page=1", "/api/projects?pageSize=100&page=2"]);
});

test("stops when a page is empty, also when the total says there is more", async () => {
  fetchMock.mockImplementation(async () => answer({ items: [], total: 3 }));
  expect(await getAll("/projects")).toEqual([]);
});

test("an error says what the API said", async () => {
  fetchMock.mockResolvedValueOnce(answer({ errors: { Name: ["Too long."], Title: ["Empty."] } }, 400));
  await expect(api("/projects")).rejects.toThrow("Too long. Empty.");
  fetchMock.mockResolvedValueOnce(answer({ detail: "Only a failed job can be tried again." }, 409));
  await expect(api("/projects")).rejects.toThrow("Only a failed job can be tried again.");
  fetchMock.mockResolvedValueOnce(new Response("Internal Server Error", { status: 500 }));
  await expect(api("/projects")).rejects.toThrow("Something went wrong (500)");
  fetchMock.mockRejectedValueOnce(new TypeError("fetch failed"));
  await expect(api("/projects")).rejects.toThrow("isn't answering");
});

test("a refused token signs out", async () => {
  fetchMock.mockResolvedValue(new Response(null, { status: 401 }));
  await expect(api("/projects")).rejects.toThrow();
  expect(getSession()).toBeNull();
  expect(sessionStorage).toHaveLength(0);
});

test("a late refusal of an old token leaves a newer session alone", async () => {
  fetchMock.mockImplementation(async () => {
    setSession({ token: "newer", user: { id: "1", name: "Ani" } });
    return new Response(null, { status: 401 });
  });
  await expect(api("/projects")).rejects.toThrow();
  expect(getSession()?.token).toBe("newer");
});

test("changes keeps only what differs", () => {
  expect(changes({ name: "A", estimateOn: true, id: "1" }, { name: "B", estimateOn: true })).toEqual({ name: "B" });
});
