import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterAll, afterEach, beforeAll } from "vitest";
import { resetMockScenario } from "@/mocks/scenario";
import { server } from "@/mocks/node";
import { resetMockSigning } from "@/mocks/handlers-signing";

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  cleanup();
  server.resetHandlers();
  resetMockScenario();
  resetMockSigning();
});
afterAll(() => server.close());
