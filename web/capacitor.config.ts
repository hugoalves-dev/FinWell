import type { CapacitorConfig } from "@capacitor/cli";

// The Android app is a shell around the deployed PWA: Cloudflare Access (login, JWT cookie) and the
// same-origin API/CSRF checks only work when the WebView is on the production origin.
const origin = process.env.FINWELL_ORIGIN ?? "https://finwell.hugojava.dev";

const config: CapacitorConfig = {
  appId: "dev.hugojava.finwell",
  appName: "FinWell",
  webDir: "capacitor-shell",
  server: {
    url: origin,
    // Access login redirects through the team domain; keep it inside the WebView so the cookie lands there.
    allowNavigation: ["finwell.hugojava.dev", "*.cloudflareaccess.com"],
    errorPath: "index.html",
  },
  android: {
    allowMixedContent: false,
    webContentsDebuggingEnabled: false,
  },
};

export default config;
