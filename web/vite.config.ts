import path from "node:path";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import { VitePWA } from "vite-plugin-pwa";

const backend = process.env.FINWELL_API ?? "http://localhost:5180";

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    VitePWA({
      registerType: "prompt",
      injectRegister: false,
      includeAssets: ["favicon.svg", "favicon.ico", "apple-touch-icon-180x180.png"],
      manifest: {
        name: "FinWell",
        short_name: "FinWell",
        description: "Finanças pessoais: caixa real, cartões, planejamento e projeção.",
        lang: "pt-BR",
        start_url: "/",
        scope: "/",
        display: "standalone",
        background_color: "#0b0d12",
        theme_color: "#4f46e5",
        icons: [
          { src: "/pwa-64x64.png", sizes: "64x64", type: "image/png" },
          { src: "/pwa-192x192.png", sizes: "192x192", type: "image/png" },
          { src: "/pwa-512x512.png", sizes: "512x512", type: "image/png" },
          { src: "/maskable-icon-512x512.png", sizes: "512x512", type: "image/png", purpose: "maskable" },
        ],
      },
      workbox: {
        // Only the static shell is precached. Financial data is never cached by the service worker.
        globPatterns: ["**/*.{js,css,html,svg,png,woff2}"],
        navigateFallback: "/index.html",
        // Cloudflare Access (/cdn-cgi/access/*) and OAuth/MCP discovery (/.well-known/*) must always reach
        // the network: serving the SPA shell there breaks the Access login redirect.
        navigateFallbackDenylist: [/^\/api\//, /^\/mcp/, /^\/webhooks\//, /^\/healthz/, /^\/openapi\//, /^\/cdn-cgi\//, /^\/\.well-known\//],
        runtimeCaching: [],
        cleanupOutdatedCaches: true,
        // A fixed service worker takes over existing installations right away (no stuck old worker);
        // the in-app banner still lets the user choose when to reload the page itself.
        skipWaiting: true,
        clientsClaim: true,
      },
    }),
  ],
  resolve: { alias: { "@": path.resolve(__dirname, "./src") } },
  server: {
    port: 5173,
    proxy: {
      "/api": { target: backend, changeOrigin: false },
      "/mcp": { target: backend, changeOrigin: false },
    },
  },
  build: {
    outDir: "../src/FinWell.Host/wwwroot",
    emptyOutDir: true,
    sourcemap: false,
  },
});
