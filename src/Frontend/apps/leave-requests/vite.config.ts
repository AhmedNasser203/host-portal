import { resolve } from "node:path";
import { federation } from "@module-federation/vite";
import vue from "@vitejs/plugin-vue";
import { defineConfig } from "vite";

// A federated remote. The shell loads remoteEntry.js from /systems/leave-requests/remoteEntry.js (through the
// gateway) and calls the exposed mount function. index.html is the same UI as a page of its own, for opening the
// system outside the shell or when the module cannot be loaded.
//
// base "./" keeps every URL relative to remoteEntry.js, so the same build works at /systems/leave-requests/ behind
// the gateway and at the system's own address.
export default defineConfig({
  base: "./",
  plugins: [
    vue(),
    federation({
      name: "leave_requests",
      filename: "remoteEntry.js",
      exposes: { "./mount": "./src/mount.ts" },
      shared: {
        // Inside the shell this uses the shell's Vue; on its own page it loads its own copy.
        vue: { singleton: true, requiredVersion: "^3.5.0" },
      },
      dts: false,
    }),
  ],
  build: {
    outDir: resolve(import.meta.dirname, "../../../Systems/LeaveRequests.Api/wwwroot"),
    emptyOutDir: true,
    target: "es2022",
    sourcemap: true,
  },
});
