// https://docs.expo.dev/guides/using-eslint/
const { defineConfig } = require("eslint/config");
const expoConfig = require("eslint-config-expo/flat");

module.exports = defineConfig([
  expoConfig,
  {
    ignores: ["dist/*", "src/api/generated/*", ".expo/*"],
  },
  {
    files: ["tests/**/*.{ts,tsx,js}", "jest.config.js"],
    languageOptions: { globals: { jest: "readonly", describe: "readonly", it: "readonly", test: "readonly", expect: "readonly", beforeEach: "readonly", afterEach: "readonly" } },
  },
]);
