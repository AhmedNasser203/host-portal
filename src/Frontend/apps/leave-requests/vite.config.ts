import { resolve } from "node:path";
import { federation } from "@module-federation/vite";
import react from "@vitejs/plugin-react";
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
    react(),
    federation({
      name: "leave_requests",
      filename: "remoteEntry.js",
      exposes: { "./mount": "./src/mount.tsx" },
      shared: {
        react: { singleton: true, requiredVersion: "^19.0.0" },
        "react-dom": { singleton: true, requiredVersion: "^19.0.0" },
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
