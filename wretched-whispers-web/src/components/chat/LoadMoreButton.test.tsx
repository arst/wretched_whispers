// @vitest-environment jsdom

import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { expect, it, vi } from "vitest";
import LoadMoreButton from "./LoadMoreButton";
import { useSessionStore } from "@/stores/sessionStore";
import { apiFetch } from "@/lib/api";
import type { ChatMessageDto } from "@/types/api";

vi.mock("@/lib/api", () => ({ apiFetch: vi.fn() }));

const page = (count: number): ChatMessageDto[] =>
  Array.from({ length: count }, () => ({
    role: "assistant",
    content: "…",
    authorName: null,
  }));

it("walks back one page at a time from the page before the loaded messages", async () => {
  // 45 told, the last 20 loaded: 25 older ones, so page 2 and then page 1.
  useSessionStore.getState().setSession("s", "in-progress", page(20), 45);
  vi.mocked(apiFetch).mockImplementation(async () =>
    Response.json({ messages: page(10), totalMessages: 45 }),
  );
  render(
    <LoadMoreButton
      sessionId="s"
      onBeforeLoad={() => {}}
      onLoadComplete={() => {}}
    />,
  );

  fireEvent.click(screen.getByRole("button"));
  await waitFor(() => expect(apiFetch).toHaveBeenCalledTimes(1));
  await waitFor(() =>
    expect(screen.getByRole("button").hasAttribute("disabled")).toBe(false),
  );
  fireEvent.click(screen.getByRole("button"));
  await waitFor(() => expect(apiFetch).toHaveBeenCalledTimes(2));

  expect(vi.mocked(apiFetch).mock.calls.map(([url]) => url)).toEqual([
    "/sessions/s/messages?page=2&pageSize=20",
    "/sessions/s/messages?page=1&pageSize=20",
  ]);
});
