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
    // Access login (and Google) never runs in the WebView: AccessLoginPlugin opens it in a Custom Tab.
    allowNavigation: ["finwell.hugojava.dev"],
    errorPath: "index.html",
  },
  plugins: {
    // MainActivity reserves the status bar itself (colored bar); the bottom inset is left to the page's CSS.
    SystemBars: { insetsHandling: "disable" },
  },
  android: {
    allowMixedContent: false,
    webContentsDebuggingEnabled: false,
  },
};

export default config;
