import { posterKeepAliveProxy } from "./tools/posterProxy.mjs";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { fileURLToPath } from "node:url";
import path from "node:path";

const srcDir = fileURLToPath(new URL("./src", import.meta.url));

export default defineConfig({
  define: { __FEEDARR_BUILD__: JSON.stringify(Date.now().toString(36)) },
  plugins: [react(), posterKeepAliveProxy(), {
    name: "feedarr-public-pwa-assets",
    generateBundle(_options, bundle) {
      const assets = Object.keys(bundle).filter((name) => /^assets\/.*\.(js|css|woff2?|png|svg)$/.test(name));
      this.emitFile({ type: "asset", fileName: "pwa-assets.json", source: JSON.stringify(assets) });
    },
  }],
  build: {
    // Keep the browser support floor from Vite 7.
    target: ["chrome107", "edge107", "firefox104", "safari16"],
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            { name: "vendor-icons", test: /[/\\]node_modules[/\\]lucide-react[/\\]/ },
            { name: "vendor-router", test: /[/\\]node_modules[/\\]react-router(?:-dom)?[/\\]/ },
            { name: "vendor-react", test: /[/\\]node_modules[/\\](?:react|react-dom|scheduler)[/\\]/, priority: 1 },
          ],
        },
      },
    },
  },
  resolve: {
    alias: {
      "@": srcDir,
      "@api": path.resolve(srcDir, "api"),
      "@utils": path.resolve(srcDir, "utils"),
      "@pages": path.resolve(srcDir, "pages"),
      "@ui": path.resolve(srcDir, "ui"),
      "@hooks": path.resolve(srcDir, "hooks"),
      "@layout": path.resolve(srcDir, "layout"),
    },
  },
  server: {
    proxy: {
      "/api": {
        target: "http://localhost:5003",
        changeOrigin: true,
      },
    },
  },
});
