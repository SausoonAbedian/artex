import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, expect, test, vi } from "vitest";
import { SendForm } from "./send-form";

afterEach(cleanup);

function show(send: (form: FormData) => Promise<unknown>) {
  const onSent = vi.fn();
  render(
    <SendForm clear send={send} onSent={onSent}>
      <input aria-label="Title" name="title" />
      <button>Add</button>
    </SendForm>,
  );
  const input = screen.getByLabelText<HTMLInputElement>("Title");
  fireEvent.change(input, { target: { value: "Login" } });
  return { input, onSent, submit: () => fireEvent.click(screen.getByRole("button")) };
}

test("when it fails, it says why and keeps what was typed", async () => {
  const { input, onSent, submit } = show(async () => {
    throw new Error("Title is too long.");
  });
  submit();
  await waitFor(() => expect(screen.getByRole("alert").textContent).toBe("Title is too long."));
  expect(input.value).toBe("Login");
  expect(onSent).not.toHaveBeenCalled();
});

test("a second click while it is sending does nothing", async () => {
  let finish = () => {};
  const send = vi.fn(() => new Promise<void>((resolve) => (finish = resolve)));
  const { input, onSent, submit } = show(send);
  submit();
  submit();
  expect(send).toHaveBeenCalledTimes(1);
  finish();
  await waitFor(() => expect(onSent).toHaveBeenCalledTimes(1));
  expect(input.value).toBe("");
});
