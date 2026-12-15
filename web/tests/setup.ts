import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterAll, afterEach, beforeAll } from "vitest";
import { resetMockScenario } from "@/mocks/scenario";
import { server } from "@/mocks/node";
import { resetMockSigning } from "@/mocks/handlers-signing";
import { resetMockAdminState } from "@/mocks/admin-case-state";
import { resetT47State } from "@/mocks/t47-state";

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  cleanup();
  server.resetHandlers();
  resetMockScenario();
  resetMockSigning();
  resetMockAdminState();
  resetT47State();
});
afterAll(() => server.close());
