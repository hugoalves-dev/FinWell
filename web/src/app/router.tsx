import { lazy, Suspense, type ComponentType } from "react";
import { createBrowserRouter, Link, useRouteError } from "react-router";
import { LoadingBlock } from "@/components/page";
import { Button } from "@/components/ui/button";
import { AppShell } from "./AppShell";

function page(load: () => Promise<{ default: ComponentType }>) {
  const Component = lazy(load);
  return (
    <Suspense fallback={<LoadingBlock rows={4} />}>
      <Component />
    </Suspense>
  );
}

/** After a deploy, an open tab may request a chunk that no longer exists: reload once to get the new build. */
function reloadOnStaleChunk(error: unknown): boolean {
  const message = error instanceof Error ? error.message : String(error);
  if (!/dynamically imported module|Importing a module script failed|Failed to fetch dynamically/i.test(message)) return false;
  if (sessionStorage.getItem("finwell.chunk-reload")) return false;
  sessionStorage.setItem("finwell.chunk-reload", "1");
  window.location.reload();
  return true;
}

function RouteError() {
  const error = useRouteError();
  if (reloadOnStaleChunk(error)) return null;
  return (
    <div className="mx-auto mt-20 max-w-md text-center">
      <h1 className="text-xl font-semibold">Algo deu errado</h1>
      <p className="mt-2 text-sm text-muted-foreground">{error instanceof Error ? error.message : "Página não encontrada."}</p>
      <Button asChild className="mt-6">
        <Link to="/">Voltar à visão geral</Link>
      </Button>
    </div>
  );
}

export const router = createBrowserRouter([
  {
    element: <AppShell />,
    errorElement: <RouteError />,
    children: [
      { index: true, element: page(() => import("@/features/overview/OverviewPage")) },
      { path: "transacoes", element: page(() => import("@/features/transactions/TransactionsPage")) },
      { path: "contas", element: page(() => import("@/features/accounts/AccountsPage")) },
      { path: "cartoes", element: page(() => import("@/features/cards/CardsPage")) },
      { path: "cartoes/:cardId", element: page(() => import("@/features/cards/CardDetailPage")) },
      { path: "cartoes/faturas/:statementId", element: page(() => import("@/features/cards/StatementPage")) },
      { path: "planejamento", element: page(() => import("@/features/planning/PlanningPage")) },
      { path: "calendario", element: page(() => import("@/features/calendar/CalendarPage")) },
      { path: "metas", element: page(() => import("@/features/goals/GoalsPage")) },
      { path: "conciliacao", element: page(() => import("@/features/reconciliation/ReconciliationPage")) },
      { path: "aprovacoes", element: page(() => import("@/features/approvals/ApprovalsPage")) },
      { path: "configuracoes", element: page(() => import("@/features/settings/SettingsPage")) },
      { path: "mais", element: page(() => import("@/features/more/MorePage")) },
      { path: "*", element: <RouteError /> },
    ],
  },
]);
