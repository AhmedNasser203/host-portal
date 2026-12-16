import { defineConfig } from "vite";

// Builds the bridge client as one classic script (dist/portal-bridge.js) for legacy pages that have no build step.
// The shell copies it to /portal-bridge/v1.js on the portal's origin.
export default defineConfig({
  build: {
    outDir: "dist",
    emptyOutDir: true,
    sourcemap: true,
    lib: {
      entry: "src/legacy.ts",
      name: "PortalBridge",
      formats: ["iife"],
      fileName: () => "portal-bridge.js",
    },
  },
});
