import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vitest/config";

export default defineConfig({
  // The Vue plugin lets tests import .vue components.
  plugins: [vue()],
  test: {
    environment: "jsdom",
    include: ["packages/*/test/**/*.test.ts", "apps/*/test/**/*.test.ts"],
  },
});
