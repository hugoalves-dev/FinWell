import { AlertTriangle, ChevronLeft, ChevronRight, Copy, PiggyBank } from "lucide-react";
import { AnimatePresence, motion } from "motion/react";
import { useState } from "react";
import { useSearchParams } from "react-router";
import { Money } from "@/components/money";
import { ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { api } from "@/lib/api";
import { addMonths, currentMonth, formatMonth } from "@/lib/dates";
import { useBudget, useFinanceMutation } from "@/lib/queries";
import type { BudgetMode } from "@/lib/types";
import { BudgetTable } from "./BudgetTable";
import { ForecastPanel } from "./ForecastPanel";
import { ReservationDialog } from "./ReservationDialog";
import { ScenarioPanel } from "./ScenarioPanel";

const modes: Record<BudgetMode, { label: string; help: string }> = {
  Simple: { label: "Acompanhamento", help: "Registra gastos e limites; não exige reservar dinheiro." },
  Envelope: { label: "Envelopes", help: "Reserve dinheiro real por categoria; gastos consomem o envelope." },
  StrictZbb: { label: "Base zero (estrito)", help: "Todo o caixa real deve ter destino. Receitas previstas não entram no valor a distribuir." },
};

export default function PlanningPage() {
  const [params, setParams] = useSearchParams();
  const month = params.get("mes") ?? currentMonth();
  const [direction, setDirection] = useState(0);
  const [reserving, setReserving] = useState<{ categoryId?: string } | null>(null);
  const budget = useBudget(month);
  const setMode = useFinanceMutation((mode: BudgetMode) => api.put(`/budgets/${month}/mode`, { mode }), { success: "Modo do mês atualizado." });
  const copy = useFinanceMutation((_: void) => api.post(`/budgets/${month}/copy-previous`), { success: "Plano copiado do mês anterior (linhas existentes mantidas)." });

  const go = (delta: number) => {
    setDirection(delta);
    const next = new URLSearchParams(params);
    next.set("mes", addMonths(month, delta));
    setParams(next, { replace: true });
  };

  return (
    <>
      <PageHeader
        title="Planejamento"
        description="Planejamento flexível, contabilidade rigorosa: previsões nunca viram saldo real."
        actions={
          <Button variant="outline" onClick={() => setReserving({})}>
            <PiggyBank aria-hidden /> Reservar / mover
          </Button>
        }
      />
      <Tabs defaultValue="budget">
        <TabsList className="mb-4">
          <TabsTrigger value="budget">Orçamento</TabsTrigger>
          <TabsTrigger value="forecast">Projeção</TabsTrigger>
          <TabsTrigger value="scenarios">Cenários</TabsTrigger>
        </TabsList>

        <TabsContent value="budget" className="space-y-4">
          <div className="flex flex-wrap items-center gap-2">
            <Button variant="outline" size="icon" onClick={() => go(-1)} aria-label="Mês anterior">
              <ChevronLeft aria-hidden />
            </Button>
            <div className="relative h-8 w-44 overflow-hidden text-center" aria-live="polite">
              <AnimatePresence initial={false} custom={direction} mode="popLayout">
                <motion.span
                  key={month}
                  custom={direction}
                  initial={{ x: direction * 24, opacity: 0 }}
                  animate={{ x: 0, opacity: 1 }}
                  exit={{ x: -direction * 24, opacity: 0 }}
                  transition={{ duration: 0.2, ease: "easeOut" }}
                  className="absolute inset-0 flex items-center justify-center text-lg font-semibold"
                >
                  {formatMonth(month)}
                </motion.span>
              </AnimatePresence>
            </div>
            <Button variant="outline" size="icon" onClick={() => go(1)} aria-label="Próximo mês">
              <ChevronRight aria-hidden />
            </Button>
            {month !== currentMonth() && (
              <Button variant="ghost" size="sm" onClick={() => setParams(new URLSearchParams(), { replace: true })}>
                Hoje
              </Button>
            )}
            <div className="ml-auto flex items-center gap-2">
              <Tooltip>
                <TooltipTrigger asChild>
                  <span>
                    <Select value={budget.data?.mode ?? "Simple"} onValueChange={(v) => setMode.mutate(v as BudgetMode)}>
                      <SelectTrigger className="w-52" aria-label="Modo do mês">
                        <SelectValue />
                      </SelectTrigger>
                      <SelectContent>
                        {Object.entries(modes).map(([k, m]) => (
                          <SelectItem key={k} value={k}>
                            {m.label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                  </span>
                </TooltipTrigger>
                <TooltipContent className="max-w-64">{modes[budget.data?.mode ?? "Simple"].help}</TooltipContent>
              </Tooltip>
              <Button variant="outline" size="sm" onClick={() => copy.mutate()} disabled={copy.isPending}>
                <Copy aria-hidden /> Copiar mês anterior
              </Button>
            </div>
          </div>

          {budget.isPending ? (
            <LoadingBlock rows={6} />
          ) : budget.isError ? (
            <ErrorState error={budget.error} onRetry={() => void budget.refetch()} />
          ) : (
            <>
              <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
                <Summary label="A distribuir (real)" cents={budget.data.toAllocateRealCents} tone={budget.data.toAllocateRealCents < 0 ? "danger" : "primary"} help="Caixa livre real menos todas as reservas. Receitas previstas não entram aqui." />
                <Summary label="Receita prevista" cents={budget.data.expectedIncomeCents} forecast help="Recorrências de receita ainda não confirmadas neste mês. É previsão, não saldo." />
                <Summary label="Planejado" cents={budget.data.plannedCents} />
                <Summary label="Realizado" cents={budget.data.spentCents} help="Gastos por competência. Compras no cartão contam no mês da compra, ou por parcela se assim configuradas." />
                <Summary label="Comprometido" cents={budget.data.committedCents} help="Parcelas de cartão nas faturas deste mês ainda não pagas." />
                <Summary label="Reservado" cents={budget.data.reservedCents} help="Dinheiro real separado em envelopes de categoria." />
              </div>
              {budget.data.mode === "StrictZbb" && budget.data.toAllocateRealCents !== 0 && (
                <p className="flex items-center gap-2 rounded-lg border border-warning/40 bg-warning-soft p-3 text-sm">
                  <AlertTriangle className="size-4 text-warning" aria-hidden />
                  Base zero: {budget.data.toAllocateRealCents > 0 ? "ainda há caixa real sem destino" : "as reservas superam o caixa real"} (<Money cents={budget.data.toAllocateRealCents} tone="signed" />).
                </p>
              )}
              <BudgetTable month={month} data={budget.data} onReserve={(categoryId) => setReserving({ categoryId })} />
            </>
          )}
        </TabsContent>

        <TabsContent value="forecast">
          <ForecastPanel />
        </TabsContent>
        <TabsContent value="scenarios">
          <ScenarioPanel />
        </TabsContent>
      </Tabs>
      <ReservationDialog open={reserving !== null} initialCategoryId={reserving?.categoryId} onOpenChange={(o) => !o && setReserving(null)} />
    </>
  );
}

function Summary({ label, cents, help, tone, forecast }: { label: string; cents: number; help?: string; tone?: "primary" | "danger"; forecast?: boolean }) {
  const content = (
    <Card className={forecast ? "gap-1 border-dashed p-3" : "gap-1 p-3"}>
      <span className="text-xs text-muted-foreground">
        {label}
        {forecast && <span className="ml-1 text-forecast">(previsão)</span>}
      </span>
      <Money cents={cents} className={tone === "danger" ? "text-lg font-semibold text-danger" : tone === "primary" ? "text-lg font-semibold text-primary" : "text-lg font-semibold"} />
    </Card>
  );
  if (!help) return content;
  return (
    <Tooltip>
      <TooltipTrigger asChild>
        <div tabIndex={0} className="rounded-xl">
          {content}
        </div>
      </TooltipTrigger>
      <TooltipContent className="max-w-64">{help}</TooltipContent>
    </Tooltip>
  );
}
