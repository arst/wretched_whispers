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

it("walks back in pages of the size the session was loaded with", async () => {
  // 120 told, loaded as the last page of 50: the newest 20. Two pages of 50 are older.
  useSessionStore.getState().setSession("s", "in-progress", page(20), 120);
  vi.mocked(apiFetch).mockImplementation(async () =>
    Response.json({ messages: page(50), totalMessages: 120 }),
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

  // A page of another size would overlap the loaded messages and show them twice.
  expect(vi.mocked(apiFetch).mock.calls.map(([url]) => url)).toEqual([
    "/sessions/s/messages?page=2&pageSize=50",
    "/sessions/s/messages?page=1&pageSize=50",
  ]);
  await waitFor(() =>
    expect(useSessionStore.getState().messages).toHaveLength(120),
  );
});
