import { AlertTriangle, ArrowRight, Banknote, CalendarClock, CreditCard, Info, Landmark, PiggyBank, ShieldAlert, Table2, TrendingUp, Wallet } from "lucide-react";
import { useState } from "react";
import { Link } from "react-router";
import { MetricCard } from "@/components/metric-card";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader, Section } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { CertaintyBadge } from "@/components/status";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, relativeDay } from "@/lib/dates";
import { useAccounts, useCards, useDashboard } from "@/lib/queries";
import type { Alert, Dashboard } from "@/lib/types";
import { cn } from "@/lib/utils";
import { CashflowChart } from "./CashflowChart";

type Drill = "cash" | "free" | "debt" | null;

export default function OverviewPage() {
  const dashboard = useDashboard();
  const [drill, setDrill] = useState<Drill>(null);
  const [showTable, setShowTable] = useState(false);

  if (dashboard.isPending) return <LoadingBlock rows={6} />;
  if (dashboard.isError) return <ErrorState error={dashboard.error} onRetry={() => void dashboard.refetch()} />;
  const d = dashboard.data;

  return (
    <>
      <PageHeader title="Visão geral" description={`Posição em ${formatDate(d.asOf, "long")}. Valores reais e previstos aparecem separados.`} />

      {d.alerts.length > 0 && (
        <ul className="mb-6 grid gap-2 md:grid-cols-2" aria-label="Alertas">
          {d.alerts.map((a, i) => (
            <AlertItem key={`${a.code}-${i}`} alert={a} />
          ))}
        </ul>
      )}

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
        <MetricCard
          label="Caixa real"
          cents={d.realCashCents}
          icon={Wallet}
          formula="Soma dos saldos contabilizados das contas de caixa até hoje. Não inclui limite de cartão nem receitas previstas."
          footnote={d.restrictedCashCents > 0 ? <>Inclui <Money cents={d.restrictedCashCents} /> de benefícios restritos</> : "Todas as contas de caixa"}
          onDrillDown={() => setDrill("cash")}
        />
        <MetricCard
          label="Caixa livre de reservas"
          cents={d.freeCashAfterReservationsCents}
          icon={PiggyBank}
          tone={d.freeCashAfterReservationsCents < 0 ? "danger" : "positive"}
          formula="Caixa livre (sem benefícios restritos) menos o total reservado em envelopes, metas e faturas, cada reserva contada uma vez. Pode ser negativo."
          footnote={<>Reservado: <Money cents={d.reservedCents} /></>}
          onDrillDown={() => setDrill("free")}
        />
        <MetricCard
          label="Dívida de cartões"
          cents={d.cardDebtCents}
          icon={CreditCard}
          tone={d.cardDebtCents > 0 ? "warning" : "default"}
          formula="Todas as obrigações reconhecidas nos cartões, incluindo parcelas futuras já contratadas, menos pagamentos. É passivo, não dinheiro."
          footnote="Inclui parcelas futuras contratadas"
          onDrillDown={() => setDrill("debt")}
        />
        <NextStatementCard d={d} />
        <MetricCard
          label="Sobra projetada no mês"
          cents={d.projectedLeftoverCents}
          icon={TrendingUp}
          tone={d.projectedLeftoverCents < 0 ? "danger" : "default"}
          formula="Caixa projetado no fim do mês (saldo de hoje + entradas previstas − saídas previstas, cada evento uma vez) menos as reservas ainda não consumidas."
          footnote={<>Caixa projetado no fim do mês: <Money cents={d.projectedEndOfMonthCents} /></>}
        />
        <MetricCard
          label="Patrimônio rastreado"
          cents={d.trackedNetWorthCents}
          icon={Landmark}
          formula="Ativos registrados menos passivos registrados (inclui toda a dívida de cartão e financiamentos com saldo conhecido)."
          footnote={d.netWorthCoverage === "limited" ? "Cobertura limitada: investimentos/bens não cadastrados" : "Cobertura completa"}
        />
      </div>

      <Card className="mt-6 gap-3 p-4">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div>
            <h2 className="font-semibold">Caixa projetado — próximos 90 dias</h2>
            <p className="text-sm text-muted-foreground">
              {d.firstCriticalDate ? (
                <span className="text-danger">
                  <AlertTriangle className="mr-1 inline size-4" aria-hidden />
                  Fica negativo em {formatDate(d.firstCriticalDate, "medium")} (mínimo <Money cents={d.lowestProjectedCents} />).
                </span>
              ) : (
                <>Sem saldo negativo projetado. Menor saldo: <Money cents={d.lowestProjectedCents} />.</>
              )}
            </p>
          </div>
          <Button variant="ghost" size="sm" onClick={() => setShowTable((s) => !s)} aria-pressed={showTable}>
            <Table2 aria-hidden /> {showTable ? "Ver gráfico" : "Ver tabela"}
          </Button>
        </div>
        {showTable ? (
          <div className="max-h-72 overflow-y-auto">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Data</TableHead>
                  <TableHead className="text-right">Caixa projetado</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {d.series.filter((_, i) => i % 7 === 0 || d.series[i]?.date === d.firstCriticalDate).map((p) => (
                  <TableRow key={p.date}>
                    <TableCell>{formatDate(p.date, "medium")}</TableCell>
                    <TableCell className="text-right">
                      <Money cents={p.balanceCents} tone="signed" />
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        ) : (
          <CashflowChart series={d.series} today={d.asOf} criticalDate={d.firstCriticalDate} />
        )}
        <p className="sr-only">
          Projeção de caixa: saldo inicial {d.series[0]?.balanceCents ?? 0} centavos, saldo final {d.series.at(-1)?.balanceCents ?? 0} centavos.
        </p>
      </Card>

      <Section title="Próximos 14 dias" className="mt-6" actions={<Button variant="ghost" size="sm" asChild><Link to="/calendario">Calendário <ArrowRight aria-hidden /></Link></Button>}>
        {d.upcoming.length === 0 ? (
          <EmptyState icon={CalendarClock} title="Nada previsto para os próximos dias" description="Cadastre salário, contas fixas e cartões para ver vencimentos aqui." />
        ) : (
          <Card className="divide-y gap-0 p-0">
            {d.upcoming.map((u, i) => (
              <div key={i} className={cn("flex items-center gap-3 px-4 py-3", u.certainty !== "Contracted" && "bg-muted/30")}>
                <div className="w-20 shrink-0 text-sm">
                  <div className="font-medium">{formatDate(u.date)}</div>
                  <div className="text-xs text-muted-foreground">{u.overdue ? <span className="text-danger">vencido</span> : relativeDay(u.date, d.asOf)}</div>
                </div>
                <div className="min-w-0 flex-1">
                  <p className="truncate text-sm">{u.description}</p>
                  <CertaintyBadge value={u.certainty} className="mt-1" />
                </div>
                <Money cents={u.amountCents} tone="signed" className="font-medium" />
              </div>
            ))}
          </Card>
        )}
      </Section>

      <DrillDown which={drill} onClose={() => setDrill(null)} d={d} />
    </>
  );
}

function NextStatementCard({ d }: { d: Dashboard }) {
  const s = d.nextStatement;
  if (!s)
    return (
      <MetricCard label="Próxima fatura" cents={0} icon={Banknote} formula="Fatura com valor em aberto e vencimento mais próximo." footnote="Nenhuma fatura em aberto" />
    );
  return (
    <Card className="gap-0 p-4">
      <div className="flex items-center gap-2">
        <span className="rounded-lg bg-accent p-1.5 text-accent-foreground">
          <Banknote className="size-4" aria-hidden />
        </span>
        <span className="text-sm text-muted-foreground">Próxima fatura · {s.cardName}</span>
      </div>
      <div className="mt-3 text-2xl font-semibold tracking-tight">
        <Money cents={s.openCents} />
      </div>
      <p className="mt-1 text-xs text-muted-foreground">Vence {formatDate(s.dueDate, "medium")}</p>
      <div className="mt-3 h-1.5 overflow-hidden rounded-full bg-muted" role="progressbar" aria-label="Cobertura da fatura" aria-valuenow={Math.round((100 * s.coverageCents) / Math.max(1, s.openCents))} aria-valuemin={0} aria-valuemax={100}>
        <div className="h-full rounded-full bg-positive transition-[width] duration-300" style={{ width: `${Math.min(100, (100 * s.coverageCents) / Math.max(1, s.openCents))}%` }} />
      </div>
      <p className="mt-1.5 text-xs">
        Coberto <Money cents={s.coverageCents} /> · {s.uncoveredCents > 0 ? <span className="text-warning">sem cobertura <Money cents={s.uncoveredCents} /></span> : <span className="text-positive">totalmente coberta</span>}
      </p>
      <Link to={`/cartoes/faturas/${s.statementId}`} className="mt-3 inline-flex items-center gap-1 text-xs font-medium text-primary hover:underline">
        Abrir fatura <ArrowRight className="size-3" aria-hidden />
      </Link>
    </Card>
  );
}

function AlertItem({ alert }: { alert: Alert }) {
  const Icon = alert.severity === "Critical" ? ShieldAlert : alert.severity === "Warning" ? AlertTriangle : Info;
  const tone = alert.severity === "Critical" ? "border-danger/40 bg-danger-soft" : alert.severity === "Warning" ? "border-warning/40 bg-warning-soft" : "bg-accent";
  const iconTone = alert.severity === "Critical" ? "text-danger" : alert.severity === "Warning" ? "text-warning" : "text-accent-foreground";
  return (
    <li className={cn("flex items-start gap-3 rounded-xl border p-3", tone)}>
      <Icon className={cn("mt-0.5 size-4 shrink-0", iconTone)} aria-hidden />
      <div className="min-w-0 flex-1">
        <p className="text-sm font-medium">{alert.message}</p>
        <p className="text-xs text-muted-foreground">{alert.detail}</p>
      </div>
      {alert.link && (
        <Button variant="ghost" size="sm" asChild>
          <Link to={alert.link} aria-label={`Ver: ${alert.message}`}>
            Ver
          </Link>
        </Button>
      )}
    </li>
  );
}

function DrillDown({ which, onClose, d }: { which: Drill; onClose: () => void; d: Dashboard }) {
  const accounts = useAccounts();
  const cards = useCards();
  const titles: Record<Exclude<Drill, null>, string> = { cash: "Caixa real — origem", free: "Caixa livre — cálculo", debt: "Dívida de cartões — origem" };
  return (
    <ResponsiveDialog open={which !== null} onOpenChange={(o) => !o && onClose()} title={which ? titles[which] : ""} description={`Data de referência: ${formatDate(d.asOf, "medium")}`}>
      {which === "cash" && (
        <ul className="divide-y text-sm">
          {(accounts.data ?? [])
            .filter((a) => ["Checking", "Savings", "Wallet", "Benefit"].includes(a.kind))
            .map((a) => (
              <li key={a.id} className="flex justify-between py-2">
                <span>
                  {a.name} {a.liquidity === "Restricted" && <span className="text-xs text-muted-foreground">(restrito)</span>}
                </span>
                <Money cents={a.balanceCents} />
              </li>
            ))}
          <li className="flex justify-between py-2 font-semibold">
            <span>Total</span>
            <Money cents={d.realCashCents} />
          </li>
        </ul>
      )}
      {which === "free" && (
        <dl className="space-y-2 text-sm">
          <Row label="Caixa real" cents={d.realCashCents} />
          <Row label="− Benefícios restritos (não entram)" cents={-d.restrictedCashCents} />
          <Row label="= Caixa livre" cents={d.freeCashCents} strong />
          <Row label="− Reservas (envelopes, metas, faturas)" cents={-d.reservedCents} />
          <Row label="= Caixa livre de reservas" cents={d.freeCashAfterReservationsCents} strong />
          <p className="pt-2 text-xs text-muted-foreground">Reservar não altera o saldo bancário; apenas indica quanto do caixa já tem destino.</p>
        </dl>
      )}
      {which === "debt" && (
        <ul className="divide-y text-sm">
          {(cards.data ?? []).map((c) => (
            <li key={c.id} className="flex justify-between py-2">
              <Link to={`/cartoes/${c.id}`} className="hover:underline" onClick={onClose}>
                {c.name}
              </Link>
              <Money cents={c.debtCents} />
            </li>
          ))}
          <li className="flex justify-between py-2 font-semibold">
            <span>Total</span>
            <Money cents={d.cardDebtCents} />
          </li>
        </ul>
      )}
    </ResponsiveDialog>
  );
}

function Row({ label, cents, strong }: { label: string; cents: number; strong?: boolean }) {
  return (
    <div className={cn("flex justify-between", strong && "border-t pt-2 font-semibold")}>
      <dt>{label}</dt>
      <dd>
        <Money cents={cents} />
      </dd>
    </div>
  );
}
