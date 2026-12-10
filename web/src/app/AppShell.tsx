import { useQueryClient } from "@tanstack/react-query";
import { Ellipsis, Eye, EyeOff, LogIn, Monitor, Moon, PanelLeftClose, PanelLeftOpen, Plus, RefreshCw, Search, Sun, WifiOff } from "lucide-react";
import { motion } from "motion/react";
import { lazy, Suspense, useEffect, useState, useSyncExternalStore } from "react";
import { NavLink, Outlet, useLocation, useNavigate } from "react-router";
import { useRegisterSW } from "virtual:pwa-register/react";
import { Button } from "@/components/ui/button";
import { CommandDialog, CommandEmpty, CommandGroup, CommandInput, CommandItem, CommandList } from "@/components/ui/command";
import { DropdownMenu, DropdownMenuContent, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useWebMcp } from "@/features/webmcp/use-webmcp";
import { useOnline } from "@/hooks/use-media-query";
import { isSessionExpired, signInAgain, subscribeSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { navItems } from "./navigation";

const QuickEntryDialog = lazy(() => import("@/features/transactions/QuickEntryDialog").then((m) => ({ default: m.QuickEntryDialog })));
import { usePreferences, type ThemePreference } from "./providers";

export function AppShell() {
  const { sidebarCollapsed, toggleSidebar, webMcp } = usePreferences();
  useWebMcp(webMcp);
  const [entryOpen, setEntryOpen] = useState(false);
  const [paletteOpen, setPaletteOpen] = useState(false);
  const location = useLocation();
  const online = useOnline();
  const sessionExpired = useSyncExternalStore(subscribeSession, isSessionExpired);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
        e.preventDefault();
        setPaletteOpen((o) => !o);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  return (
    <div className="flex min-h-dvh">
      <a href="#conteudo" className="sr-only z-50 rounded-md bg-primary px-3 py-2 text-primary-foreground focus:not-sr-only focus:fixed focus:left-2 focus:top-2">
        Pular para o conteúdo
      </a>

      <aside
        className={cn(
          "sticky top-0 hidden h-dvh shrink-0 flex-col border-r bg-sidebar transition-[width] duration-200 ease-out lg:flex",
          sidebarCollapsed ? "w-16" : "w-60",
        )}
        aria-label="Navegação principal"
      >
        <div className={cn("flex h-14 items-center gap-2 px-4", sidebarCollapsed && "justify-center px-0")}>
          <Logo />
          {!sidebarCollapsed && <span className="font-semibold tracking-tight">FinWell</span>}
        </div>
        <nav className="flex-1 space-y-0.5 overflow-y-auto px-2 py-2">
          {navItems.map((item) => (
            <SidebarLink key={item.to} item={item} collapsed={sidebarCollapsed} />
          ))}
        </nav>
        <div className="border-t p-2">
          <Button variant="ghost" size="sm" className="w-full justify-start gap-2 text-muted-foreground" onClick={toggleSidebar} aria-label={sidebarCollapsed ? "Expandir menu" : "Recolher menu"}>
            {sidebarCollapsed ? <PanelLeftOpen aria-hidden /> : <PanelLeftClose aria-hidden />}
            {!sidebarCollapsed && "Recolher"}
          </Button>
        </div>
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-30 flex h-14 items-center gap-2 border-b bg-background/85 px-4 backdrop-blur supports-[backdrop-filter]:bg-background/70 lg:px-8">
          <div className="flex items-center gap-2 lg:hidden">
            <Logo />
            <span className="font-semibold">FinWell</span>
          </div>
          <Button variant="outline" size="sm" className="ml-auto hidden w-64 justify-between text-muted-foreground md:flex" onClick={() => setPaletteOpen(true)}>
            <span className="flex items-center gap-2">
              <Search className="size-4" aria-hidden /> Buscar ou ir para…
            </span>
            <kbd className="rounded border bg-muted px-1.5 text-[10px]">Ctrl K</kbd>
          </Button>
          <div className="ml-auto flex items-center gap-1 md:ml-2">
            <Button variant="ghost" size="icon" className="md:hidden" onClick={() => setPaletteOpen(true)} aria-label="Buscar">
              <Search aria-hidden />
            </Button>
            <PrivacyToggle />
            <ThemeMenu />
            <Button className="hidden lg:inline-flex" onClick={() => setEntryOpen(true)}>
              <Plus aria-hidden /> Nova movimentação
            </Button>
          </div>
        </header>

        {!online && (
          <div role="status" className="flex items-center gap-2 border-b bg-warning-soft px-4 py-2 text-sm lg:px-8">
            <WifiOff className="size-4 text-warning" aria-hidden />
            Sem conexão. Os valores não são exibidos offline e nenhuma alteração pode ser feita até a conexão voltar.
          </div>
        )}
        <UpdatePrompt />

        <main id="conteudo" className="flex-1 px-4 pb-28 pt-6 lg:px-8 lg:pb-12">
          {/* Enter-only transition: content is never hidden while the next page loads. */}
          <motion.div
            key={location.pathname.split("/")[1] ?? ""}
            initial={{ opacity: 0, y: 6 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: 0.18, ease: "easeOut" }}
            className="mx-auto max-w-7xl"
          >
            {!online ? <OfflineContent /> : sessionExpired ? <SessionExpiredContent /> : <Outlet />}
          </motion.div>
        </main>
      </div>

      <Button
        size="icon"
        className="fixed bottom-[calc(4.5rem+env(safe-area-inset-bottom))] right-4 z-40 size-14 rounded-full shadow-lg lg:hidden"
        onClick={() => setEntryOpen(true)}
        aria-label="Nova movimentação"
        disabled={!online}
      >
        <Plus className="size-6" aria-hidden />
      </Button>
      <MobileNav />

      {entryOpen && (
        <Suspense fallback={null}>
          <QuickEntryDialog open={entryOpen} onOpenChange={setEntryOpen} />
        </Suspense>
      )}
      <CommandPalette open={paletteOpen} onOpenChange={setPaletteOpen} onNewEntry={() => setEntryOpen(true)} />
    </div>
  );
}

function Logo() {
  return (
    <span className="grid size-8 place-items-center rounded-lg bg-primary text-sm font-bold text-primary-foreground" aria-hidden>
      F
    </span>
  );
}

function SidebarLink({ item, collapsed }: { item: (typeof navItems)[number]; collapsed: boolean }) {
  const link = (
    <NavLink
      to={item.to}
      end={item.to === "/"}
      className={({ isActive }) =>
        cn(
          "relative flex h-10 items-center gap-3 rounded-lg px-3 text-sm text-muted-foreground transition-colors duration-150 hover:bg-sidebar-accent hover:text-sidebar-accent-foreground",
          isActive && "bg-sidebar-accent font-medium text-sidebar-accent-foreground",
          collapsed && "justify-center px-0",
        )
      }
      aria-label={collapsed ? item.label : undefined}
    >
      <item.icon className="size-4 shrink-0" aria-hidden />
      {!collapsed && <span className="truncate">{item.label}</span>}
    </NavLink>
  );
  if (!collapsed) return link;
  return (
    <Tooltip>
      <TooltipTrigger asChild>{link}</TooltipTrigger>
      <TooltipContent side="right">{item.label}</TooltipContent>
    </Tooltip>
  );
}

function MobileNav() {
  const items = navItems.filter((i) => i.mobile);
  return (
    <nav className="safe-bottom fixed inset-x-0 bottom-0 z-30 border-t bg-background/95 backdrop-blur lg:hidden" aria-label="Navegação">
      <ul className="grid grid-cols-5">
        {items.map((item) => (
          <li key={item.to}>
            <NavLink
              to={item.to}
              end={item.to === "/"}
              className={({ isActive }) => cn("flex h-16 flex-col items-center justify-center gap-1 text-[11px] text-muted-foreground", isActive && "text-primary")}
            >
              <item.icon className="size-5" aria-hidden />
              {item.label}
            </NavLink>
          </li>
        ))}
        <li>
          <NavLink to="/mais" className={({ isActive }) => cn("relative flex h-16 flex-col items-center justify-center gap-1 text-[11px] text-muted-foreground", isActive && "text-primary")}>
            <Ellipsis className="size-5" aria-hidden />
            Mais
          </NavLink>
        </li>
      </ul>
    </nav>
  );
}

function PrivacyToggle() {
  const { privacy, togglePrivacy } = usePreferences();
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <Button variant="ghost" size="icon" onClick={togglePrivacy} aria-pressed={privacy} aria-label={privacy ? "Mostrar valores" : "Ocultar valores"}>
          {privacy ? <EyeOff aria-hidden /> : <Eye aria-hidden />}
        </Button>
      </TooltipTrigger>
      <TooltipContent>Modo privacidade (não protege contra captura de tela)</TooltipContent>
    </Tooltip>
  );
}

function ThemeMenu() {
  const { theme, setTheme, resolvedTheme } = usePreferences();
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label="Tema">
          {resolvedTheme === "dark" ? <Moon aria-hidden /> : <Sun aria-hidden />}
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        <DropdownMenuRadioGroup value={theme} onValueChange={(v) => setTheme(v as ThemePreference)}>
          <DropdownMenuRadioItem value="light">
            <Sun aria-hidden /> Claro
          </DropdownMenuRadioItem>
          <DropdownMenuRadioItem value="dark">
            <Moon aria-hidden /> Escuro
          </DropdownMenuRadioItem>
          <DropdownMenuRadioItem value="system">
            <Monitor aria-hidden /> Sistema
          </DropdownMenuRadioItem>
        </DropdownMenuRadioGroup>
      </DropdownMenuContent>
    </DropdownMenu>
  );
}

/** New version available: the user chooses when to reload (never a surprise reload mid-form). */
function UpdatePrompt() {
  const {
    needRefresh: [needRefresh, setNeedRefresh],
    updateServiceWorker,
  } = useRegisterSW();
  if (!needRefresh) return null;
  return (
    <div role="status" className="flex flex-wrap items-center gap-3 border-b bg-accent px-4 py-2 text-sm text-accent-foreground lg:px-8">
      <RefreshCw className="size-4" aria-hidden />
      Nova versão disponível. Salve o que estiver editando e atualize.
      <div className="ml-auto flex gap-2">
        <Button size="sm" variant="ghost" onClick={() => setNeedRefresh(false)}>
          Depois
        </Button>
        <Button size="sm" onClick={() => void updateServiceWorker(true)}>
          Atualizar agora
        </Button>
      </div>
    </div>
  );
}

/** Access session gone: one clear way back to the sign-in instead of an error on every card. */
function SessionExpiredContent() {
  const [starting, setStarting] = useState(false);
  return (
    <div role="alert" className="mx-auto mt-16 max-w-md text-center">
      <LogIn className="mx-auto size-8 text-muted-foreground" aria-hidden />
      <h1 className="mt-4 text-xl font-semibold">Sua sessão expirou</h1>
      <p className="mt-2 text-sm text-muted-foreground">Entre novamente para continuar. Você volta para esta mesma página.</p>
      <Button
        className="mt-6"
        disabled={starting}
        onClick={() => {
          setStarting(true);
          void signInAgain().finally(() => setTimeout(() => setStarting(false), 3000));
        }}
      >
        <LogIn aria-hidden /> Entrar novamente
      </Button>
    </div>
  );
}

/** Offline: no stale numbers presented as current. */
function OfflineContent() {
  const client = useQueryClient();
  useEffect(() => {
    client.clear();
  }, [client]);
  return (
    <div className="mx-auto mt-16 max-w-md text-center">
      <WifiOff className="mx-auto size-8 text-muted-foreground" aria-hidden />
      <h1 className="mt-4 text-xl font-semibold">Você está offline</h1>
      <p className="mt-2 text-sm text-muted-foreground">
        Por segurança o FinWell não guarda dados financeiros no aparelho. Assim que a conexão voltar, os valores atualizados aparecem aqui.
      </p>
    </div>
  );
}

function CommandPalette({ open, onOpenChange, onNewEntry }: { open: boolean; onOpenChange: (o: boolean) => void; onNewEntry: () => void }) {
  const navigate = useNavigate();
  const [search, setSearch] = useState("");
  const go = (to: string) => {
    onOpenChange(false);
    navigate(to);
  };
  return (
    <CommandDialog open={open} onOpenChange={onOpenChange} title="Buscar" description="Ir para uma tela ou buscar transações">
      <CommandInput placeholder="Digite uma tela, ação ou texto de transação…" value={search} onValueChange={setSearch} />
      <CommandList>
        <CommandEmpty>Nada encontrado.</CommandEmpty>
        <CommandGroup heading="Ir para">
          {navItems.map((item) => (
            <CommandItem key={item.to} onSelect={() => go(item.to)}>
              <item.icon aria-hidden /> {item.label}
            </CommandItem>
          ))}
        </CommandGroup>
        <CommandGroup heading="Ações">
          <CommandItem
            onSelect={() => {
              onOpenChange(false);
              onNewEntry();
            }}
          >
            <Plus aria-hidden /> Nova movimentação
          </CommandItem>
          {search.trim().length > 1 && (
            <CommandItem value={`buscar ${search}`} onSelect={() => go(`/transacoes?busca=${encodeURIComponent(search.trim())}`)}>
              <Search aria-hidden /> Buscar “{search.trim()}” nas transações
            </CommandItem>
          )}
        </CommandGroup>
      </CommandList>
    </CommandDialog>
  );
}
