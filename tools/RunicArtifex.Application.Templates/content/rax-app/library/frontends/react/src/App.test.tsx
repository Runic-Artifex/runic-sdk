// @vitest-environment happy-dom
// Runs the page against the generated typed mocks, without .NET: `dotnet build` writes
// src/generated, including the *.mock.ts files, so build once before `test`.
import { createRoot, type Root } from "react-dom/client";
import { afterEach, expect, test, vi } from "vitest";
import { createMockBridge, installMockBridge } from "@runic-artifex/views/mock";
import { mockAbout } from "rax-library-starter/generated/mocks";
import App from "./App";
import { mockCounter } from "./generated/counter.mock.js";
import { mockWelcome } from "./generated/welcome.mock.js";
import { mockWorkspace } from "./generated/workspace.mock.js";

let root: Root | undefined;
afterEach(() => { root?.unmount(); document.body.replaceChildren(); });

const text = () => document.body.textContent ?? "";
const button = (name: string): HTMLButtonElement => [...document.querySelectorAll("button")].find(element => element.textContent?.trim() === name)!;

test("the page connects, increments the Counter and reports a reconnect and a close", async () => {
  // Each test installs a new Bridge; generated clients then start from a new page runtime.
  const bridge = installMockBridge(createMockBridge());
  const welcome = mockWelcome(bridge, { id: "1", state: { greeting: "Your first Runic Artifex View is ready." } });
  const counter = mockCounter(bridge, {
    id: "2",
    state: { count: 0, step: 1, label: "Clicks" },
    commands: { increment: state => ({ count: state.count + state.step }) },
  });
  const about = mockAbout(bridge, {
    id: "3",
    state: { library: "RaxCoreLibrary", version: "1.0.0", expanded: false },
    commands: { toggleDetails: state => ({ expanded: !state.expanded }) },
  });
  mockWorkspace(bridge, {
    state: { main: welcome.reference, about: about.reference },
    commands: { showWelcome: () => ({ main: welcome.reference }), showCounter: () => ({ main: counter.reference }) },
  });

  root = createRoot(document.body.appendChild(document.createElement("div")));
  root.render(<App />);
  await vi.waitFor(() => expect(text()).toContain("Your first Runic Artifex View is ready."));
  await vi.waitFor(() => expect(text()).toContain("Connected to the .NET Window."));

  // The library's about panel connects with the client from the library's package.
  await vi.waitFor(() => expect(text()).toContain("RaxCoreLibrary 1.0.0"));
  await vi.waitFor(() => expect(button("Show details").disabled).toBe(false));
  button("Show details").click();
  await vi.waitFor(() => expect(text()).toContain("Shared ViewModels and Views"));

  button("Counter").click();
  // Increment is enabled once the Counter client has connected.
  await vi.waitFor(() => expect(button("Increment").disabled).toBe(false));
  button("Increment").click();
  await vi.waitFor(() => expect(document.querySelector(".count")?.textContent?.trim()).toBe("1"));

  // While the Bridge reconnects, the page keeps the last state and says so.
  bridge.disconnect();
  await vi.waitFor(() => expect(text()).toContain("Reconnecting to the .NET Window…"));
  expect(document.querySelector(".count")?.textContent?.trim()).toBe("1");
  bridge.reconnect();
  await vi.waitFor(() => expect(text()).toContain("Connected to the .NET Window."));
  expect(text()).not.toContain("Reconnecting");

  // The application closes the Window: the page says so, also after the connection drops.
  expect(await bridge.closeWindow(1_000)).toBe(true);
  await vi.waitFor(() => expect(text()).toContain("The application closed this window."));
  bridge.disconnect();
  await vi.waitFor(() => expect(text()).toContain("The application closed this window."));
  expect(text()).not.toContain("Reconnecting");
});
