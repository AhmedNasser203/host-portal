import { copyFileSync, mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { federation } from "@module-federation/vite";
import react from "@vitejs/plugin-react";
import { defineConfig, type Plugin } from "vite";

const outDir = resolve(import.meta.dirname, "../../../Host/HostPortal.Host/wwwroot");

/** Ships the bridge client for legacy pages next to the shell, at /portal-bridge/v1.js. */
function copyBridgeClient(): Plugin {
  return {
    name: "copy-portal-bridge",
    apply: "build",
    closeBundle() {
      mkdirSync(resolve(outDir, "portal-bridge"), { recursive: true });
      copyFileSync(resolve(import.meta.dirname, "../../packages/portal-sdk/dist/portal-bridge.js"), resolve(outDir, "portal-bridge/v1.js"));
    },
  };
}

// The shell is the federation host. It declares no remotes at build time: they come from /api/manifest at run time,
// so adding a federated system is a configuration change in the host, never a rebuild of the shell.
export default defineConfig({
  base: "/",
  plugins: [
    react(),
    federation({
      name: "shell",
      remotes: {},
      shared: {
        react: { singleton: true, requiredVersion: "^19.0.0" },
        "react-dom": { singleton: true, requiredVersion: "^19.0.0" },
      },
      dts: false,
    }),
    copyBridgeClient(),
  ],
  build: {
    outDir,
    emptyOutDir: true,
    target: "es2022",
    sourcemap: true,
  },
});
