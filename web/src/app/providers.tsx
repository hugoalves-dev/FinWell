import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";

export type ThemePreference = "light" | "dark" | "system";

interface Preferences {
  theme: ThemePreference;
  resolvedTheme: "light" | "dark";
  setTheme: (theme: ThemePreference) => void;
  privacy: boolean;
  togglePrivacy: () => void;
  sidebarCollapsed: boolean;
  toggleSidebar: () => void;
  webMcp: boolean;
  setWebMcp: (enabled: boolean) => void;
}

const PreferencesContext = createContext<Preferences | null>(null);

/** UI preferences only (theme, privacy mask, sidebar, WebMCP opt-in). Financial data is never persisted in the browser. */
function stored<T extends string>(key: string, fallback: T, allowed: readonly T[]): T {
  const value = localStorage.getItem(key) as T | null;
  return value && allowed.includes(value) ? value : fallback;
}

export function PreferencesProvider({ children }: { children: ReactNode }) {
  const [theme, setThemeState] = useState<ThemePreference>(() => stored("finwell.theme", "system", ["light", "dark", "system"] as const));
  const [privacy, setPrivacy] = useState(() => localStorage.getItem("finwell.privacy") === "1");
  const [sidebarCollapsed, setSidebarCollapsed] = useState(() => localStorage.getItem("finwell.sidebar") === "collapsed");
  const [webMcp, setWebMcpState] = useState(() => localStorage.getItem("finwell.webmcp") === "1");
  const [systemDark, setSystemDark] = useState(() => window.matchMedia("(prefers-color-scheme: dark)").matches);

  useEffect(() => {
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const listener = (e: MediaQueryListEvent) => setSystemDark(e.matches);
    media.addEventListener("change", listener);
    return () => media.removeEventListener("change", listener);
  }, []);

  const resolvedTheme = theme === "system" ? (systemDark ? "dark" : "light") : theme;

  useEffect(() => {
    document.documentElement.classList.toggle("dark", resolvedTheme === "dark");
    document.documentElement.style.colorScheme = resolvedTheme;
    document.querySelector('meta[name="theme-color"]')?.setAttribute("content", resolvedTheme === "dark" ? "#14161d" : "#f9fafb");
  }, [resolvedTheme]);

  const setTheme = useCallback((value: ThemePreference) => {
    localStorage.setItem("finwell.theme", value);
    setThemeState(value);
  }, []);

  const togglePrivacy = useCallback(() => {
    setPrivacy((p) => {
      localStorage.setItem("finwell.privacy", p ? "0" : "1");
      return !p;
    });
  }, []);

  const toggleSidebar = useCallback(() => {
    setSidebarCollapsed((c) => {
      localStorage.setItem("finwell.sidebar", c ? "expanded" : "collapsed");
      return !c;
    });
  }, []);

  const setWebMcp = useCallback((enabled: boolean) => {
    localStorage.setItem("finwell.webmcp", enabled ? "1" : "0");
    setWebMcpState(enabled);
  }, []);

  const value = useMemo(
    () => ({ theme, resolvedTheme, setTheme, privacy, togglePrivacy, sidebarCollapsed, toggleSidebar, webMcp, setWebMcp }),
    [theme, resolvedTheme, setTheme, privacy, togglePrivacy, sidebarCollapsed, toggleSidebar, webMcp, setWebMcp],
  );
  return <PreferencesContext.Provider value={value}>{children}</PreferencesContext.Provider>;
}

export function usePreferences(): Preferences {
  const ctx = useContext(PreferencesContext);
  if (!ctx) throw new Error("usePreferences must be used inside PreferencesProvider");
  return ctx;
}
