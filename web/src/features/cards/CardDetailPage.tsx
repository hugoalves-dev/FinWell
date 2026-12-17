import { ArrowLeft, CalendarArrowRight, CheckCircle2, Info, Loader2, Plus, ShoppingBag, XCircle } from "lucide-react";
import { useState } from "react";
import { Link, useParams } from "react-router";
import { Bar, BarChart, CartesianGrid, XAxis, YAxis } from "recharts";
import { usePreferences } from "@/app/providers";
import { Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, Section } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { CycleBadge, SettlementBadge } from "@/components/status";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { ChartContainer, ChartTooltip, ChartTooltipContent, type ChartConfig } from "@/components/ui/chart";
import { Input } from "@/components/ui/input";
import { Textarea } from "@/components/ui/textarea";
import { api } from "@/lib/api";
import { formatDate, formatMonth, todayIso } from "@/lib/dates";
import { formatBRL } from "@/lib/money";
import { useCard, useFinanceMutation, usePurchases, useStatements } from "@/lib/queries";
import type { Purchase } from "@/lib/types";
import { cn } from "@/lib/utils";
import { CardVisual } from "./CardVisual";
import { DeleteCardButton } from "./DeleteCardButton";
import { PurchaseForm } from "./PurchaseForm";

const chartConfig = { open: { label: "Em aberto", color: "var(--chart-1)" }, paid: { label: "Pago", color: "var(--chart-2)" } } satisfies ChartConfig;

export default function CardDetailPage() {
  const { cardId = "" } = useParams();
  const card = useCard(cardId);
  const statements = useStatements(cardId);
  const purchases = usePurchases(cardId);
  const { privacy } = usePreferences();
  const [buying, setBuying] = useState(false);
  const [issuerLimit, setIssuerLimit] = useState(false);
  const [correcting, setCorrecting] = useState<Purchase | null>(null);
  const [cancelling, setCancelling] = useState<Purchase | null>(null);
  const confirmPlanned = useFinanceMutation((p: Purchase) => api.post(`/purchases/${p.id}/confirm`, { purchasedOn: todayIso() }), { success: "Compra confirmada: dívida reconhecida." });

  if (card.isPending) return <LoadingBlock rows={4} />;
  if (card.isError) return <ErrorState error={card.error} onRetry={() => void card.refetch()} />;
  const c = card.data;
  const chartData = (statements.data ?? []).filter((s) => s.totalCents !== 0).map((s) => ({ month: s.month, open: Math.max(0, s.openCents) / 100, paid: Math.min(s.paidCents, s.totalCents) / 100 }));

  return (
    <>
      <Button variant="ghost" size="sm" asChild className="mb-3">
        <Link to="/cartoes">
          <ArrowLeft aria-hidden /> Cartões
        </Link>
      </Button>
      <div className="grid gap-6 lg:grid-cols-[360px_1fr]">
        <div className="space-y-4">
          <CardVisual card={c} />
          <Card className="gap-3 p-4 text-sm">
            <Stat label="Limite informado" cents={c.limitCents} />
            <Stat label="Dívida total (inclui parcelas futuras)" cents={c.debtCents} />
            <Stat label="Disponível estimado" cents={c.availableLimitEstimatedCents} hint="Limite − dívida reconhecida. O valor oficial do emissor prevalece quando informado." />
            <div className="border-t pt-3">
              {c.issuerAvailableLimitCents != null ? (
                <>
                  <Stat label={`Informado pelo emissor (${formatDate(c.issuerAvailableLimitOn ?? "", "medium")})`} cents={c.issuerAvailableLimitCents} />
                  {c.limitDivergenceCents !== 0 && c.limitDivergenceCents != null && (
                    <p className="mt-1 text-xs text-warning">
                      Divergência de <Money cents={c.limitDivergenceCents} tone="signed" /> em relação à estimativa — pode haver compra não lançada ou crédito pendente.
                    </p>
                  )}
                </>
              ) : (
                <p className="text-xs text-muted-foreground">Limite do emissor não informado.</p>
              )}
              <Button variant="link" size="sm" className="h-auto px-0" onClick={() => setIssuerLimit(true)}>
                Atualizar limite do emissor
              </Button>
            </div>
          </Card>
          <Button className="w-full" onClick={() => setBuying(true)}>
            <Plus aria-hidden /> Nova compra
          </Button>
          {c.debtCents === 0 && (purchases.data?.length ?? 0) === 0 && <DeleteCardButton cardId={c.id} cardName={c.name} />}
        </div>

        <div className="min-w-0 space-y-6">
          <Section title="Faturas" description={`Fecha dia ${c.closingDay}, vence dia ${c.dueDay} (dias úteis).`}>
            {statements.isPending ? (
              <LoadingBlock rows={2} />
            ) : (statements.data ?? []).length === 0 ? (
              <EmptyState icon={ShoppingBag} title="Sem faturas ainda" description="Registre uma compra para ver as faturas e parcelas." />
            ) : (
              <div className="-mx-1 flex snap-x gap-3 overflow-x-auto px-1 pb-2" role="list" aria-label="Linha do tempo de faturas">
                {statements.data!.map((s) => (
                  <Link
                    role="listitem"
                    key={s.id}
                    to={`/cartoes/faturas/${s.id}`}
                    className={cn(
                      "w-44 shrink-0 snap-start rounded-xl border bg-card p-3 transition-colors hover:border-primary/50",
                      s.overdue && "border-danger/50",
                      c.currentStatement?.id === s.id && "ring-2 ring-primary/40",
                    )}
                  >
                    <div className="flex items-center justify-between">
                      <span className="text-sm font-medium">{formatMonth(s.month, "short")}</span>
                      <CycleBadge state={s.cycleState} />
                    </div>
                    <Money cents={s.openCents} className="mt-2 block text-lg font-semibold" />
                    <p className="text-xs text-muted-foreground">
                      de <Money cents={s.totalCents} /> · vence {formatDate(s.dueDate)}
                    </p>
                    <div className="mt-2">
                      <SettlementBadge value={s.settlement} overdue={s.overdue} />
                    </div>
                  </Link>
                ))}
              </div>
            )}
          </Section>

          {chartData.length > 0 && (
            <Section title="Parcelas por fatura" description="Quanto de cada fatura já está contratado.">
              <Card className="p-4">
                <ChartContainer config={chartConfig} className="aspect-auto h-56 w-full" aria-hidden>
                  <BarChart data={chartData}>
                    <CartesianGrid vertical={false} strokeDasharray="3 3" />
                    <XAxis dataKey="month" tickLine={false} axisLine={false} tickFormatter={(m: string) => formatMonth(m, "short")} />
                    <YAxis width={privacy ? 24 : 64} tickLine={false} axisLine={false} tickFormatter={(v: number) => (privacy ? "" : formatBRL(v * 100).replace(",00", ""))} />
                    <ChartTooltip content={<ChartTooltipContent formatter={(v, name) => `${chartConfig[name as "open" | "paid"].label}: ${privacy ? "R$ •••••" : formatBRL(Number(v) * 100)}`} />} />
                    <Bar dataKey="paid" stackId="a" fill="var(--color-paid)" radius={[0, 0, 4, 4]} isAnimationActive={false} />
                    <Bar dataKey="open" stackId="a" fill="var(--color-open)" radius={[4, 4, 0, 0]} isAnimationActive={false} />
                  </BarChart>
                </ChartContainer>
                <table className="sr-only">
                  <caption>Valores por fatura</caption>
                  <tbody>
                    {chartData.map((d) => (
                      <tr key={d.month}>
                        <th>{d.month}</th>
                        <td>em aberto {d.open}</td>
                        <td>pago {d.paid}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </Card>
            </Section>
          )}

          <Section title="Compras">
            {(purchases.data ?? []).length === 0 ? (
              <p className="text-sm text-muted-foreground">Nenhuma compra registrada.</p>
            ) : (
              <Card className="divide-y gap-0 p-0">
                {purchases.data!.map((p) => (
                  <div key={p.id} className={cn("flex flex-wrap items-center gap-3 px-4 py-3", p.status === "Planned" && "bg-muted/30")}>
                    <div className="min-w-0 flex-1">
                      <p className={cn("truncate text-sm font-medium", p.status === "Cancelled" && "text-muted-foreground line-through")}>{p.description}</p>
                      <p className="text-xs text-muted-foreground">
                        {formatDate(p.purchasedOn, "medium")} · {p.installmentCount}x de <Money cents={p.installments[0]?.amountCents ?? Math.round(p.totalCents / p.installmentCount)} /> · 1ª fatura {formatMonth(p.firstStatementMonth, "short")}
                      </p>
                    </div>
                    {p.status === "Planned" && <Badge variant="outline" className="border-dashed">Planejada</Badge>}
                    {p.status === "Cancelled" && <Badge variant="outline">Cancelada</Badge>}
                    <Money cents={p.totalCents} className="font-medium" />
                    {p.status === "Planned" && (
                      <Button size="sm" variant="outline" onClick={() => confirmPlanned.mutate(p)} disabled={confirmPlanned.isPending}>
                        <CheckCircle2 aria-hidden /> Comprei
                      </Button>
                    )}
                    {p.status === "Confirmed" && (
                      <Button size="sm" variant="ghost" onClick={() => setCorrecting(p)} aria-label={`Corrigir ciclo de ${p.description}`}>
                        <CalendarArrowRight aria-hidden />
                      </Button>
                    )}
                    {p.status !== "Cancelled" && (
                      <Button size="sm" variant="ghost" onClick={() => setCancelling(p)} aria-label={`Cancelar ${p.description}`}>
                        <XCircle aria-hidden />
                      </Button>
                    )}
                  </div>
                ))}
              </Card>
            )}
          </Section>
        </div>
      </div>

      <ResponsiveDialog open={buying} onOpenChange={setBuying} title={`Nova compra — ${c.name}`} description="Confira cada fatura antes de confirmar.">
        <PurchaseForm cardId={c.id} onDone={() => setBuying(false)} />
      </ResponsiveDialog>
      <IssuerLimitDialog open={issuerLimit} onOpenChange={setIssuerLimit} cardId={c.id} />
      {correcting && <CorrectPurchaseCycleDialog purchase={correcting} onClose={() => setCorrecting(null)} />}
      <CancelPurchaseDialog purchase={cancelling} onClose={() => setCancelling(null)} />
    </>
  );
}

function Stat({ label, cents, hint }: { label: string; cents: number; hint?: string }) {
  return (
    <div className="flex items-center justify-between gap-2">
      <span className="flex items-center gap-1 text-muted-foreground">
        {label}
        {hint && <Info className="size-3.5" aria-label={hint} />}
      </span>
      <Money cents={cents} className="font-medium" />
    </div>
  );
}

function IssuerLimitDialog({ open, onOpenChange, cardId }: { open: boolean; onOpenChange: (o: boolean) => void; cardId: string }) {
  const [value, setValue] = useState<number | null>(null);
  const save = useFinanceMutation((_: void) => api.put(`/cards/${cardId}/issuer-limit`, { availableCents: value, on: todayIso() }), { success: "Limite do emissor atualizado.", onSuccess: () => onOpenChange(false) });
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Limite disponível segundo o emissor" description="O valor oficial prevalece sobre a estimativa e ajuda a detectar divergências.">
      <div className="space-y-4">
        <Field label="Disponível hoje no app do banco" htmlFor="il-value">
          <MoneyInput id="il-value" value={value} onChange={setValue} autoFocus />
        </Field>
        <Button className="w-full" disabled={value === null || save.isPending} onClick={() => save.mutate()}>
          Salvar
        </Button>
      </div>
    </ResponsiveDialog>
  );
}

function CancelPurchaseDialog({ purchase, onClose }: { purchase: Purchase | null; onClose: () => void }) {
  const [reason, setReason] = useState("");
  const [date, setDate] = useState(todayIso());
  const cancel = useFinanceMutation(
    (_: void, key) => api.post(`/purchases/${purchase?.id}/cancel`, { reason, date }, { idempotencyKey: key }),
    { success: "Compra cancelada. Faturas fechadas recebem crédito; nada foi reescrito.", onSuccess: onClose },
  );
  return (
    <ResponsiveDialog open={purchase !== null} onOpenChange={(o) => !o && onClose()} title={purchase?.status === "Planned" ? "Descartar compra planejada" : "Cancelar ou devolver compra"}>
      {purchase && (
        <div className="space-y-4">
          <p className="text-sm">
            {purchase.description} · <Money cents={purchase.totalCents} /> em {purchase.installmentCount}x
          </p>
          {purchase.status === "Confirmed" && (
            <p className="rounded-lg bg-warning-soft p-3 text-xs">
              Parcelas em faturas abertas serão removidas. Parcelas já faturadas permanecem nas faturas fechadas e um crédito equivalente é lançado na próxima fatura aberta.
            </p>
          )}
          <Field label="Data" htmlFor="cp-date">
            <Input id="cp-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </Field>
          <Field label="Motivo" htmlFor="cp-reason">
            <Textarea id="cp-reason" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={200} />
          </Field>
          <Button variant="destructive" className="w-full" disabled={!reason.trim() || cancel.isPending} onClick={() => cancel.mutate()}>
            {cancel.isPending && <Loader2 className="animate-spin" aria-hidden />} Confirmar cancelamento
          </Button>
        </div>
      )}
    </ResponsiveDialog>
  );
}

function CorrectPurchaseCycleDialog({ purchase, onClose }: { purchase: Purchase; onClose: () => void }) {
  const [month, setMonth] = useState("");
  const [reason, setReason] = useState("");
  const correct = useFinanceMutation(
    (_: void, key) => api.post(`/purchases/${purchase.id}/correct-cycle`, {
      expectedFirstStatementMonth: purchase.firstStatementMonth,
      firstStatementMonth: month,
      reason: reason.trim(),
    }, { idempotencyKey: key }),
    { success: "Ciclo da compra corrigido.", onSuccess: onClose },
  );
  const valid = /^\d{4}-\d{2}$/.test(month) && month > purchase.firstStatementMonth && !!reason.trim();
  return (
    <ResponsiveDialog open onOpenChange={(open) => { if (!open) onClose(); }} title={`Corrigir ciclo — ${purchase.description}`}
      description="Move todas as parcelas da compra. Não cria outra compra nem altera pagamentos registrados.">
      <form className="space-y-4" onSubmit={(event) => {
        event.preventDefault();
        if (valid && !correct.isPending) correct.mutate();
      }}>
        <p className="text-sm">1ª fatura atual: {formatMonth(purchase.firstStatementMonth, "short")}</p>
        <Field label="Nova primeira fatura" htmlFor="correct-cycle-month">
          <Input id="correct-cycle-month" type="month" value={month} onChange={(event) => setMonth(event.target.value)} required />
        </Field>
        <Field label="Motivo" htmlFor="correct-cycle-reason">
          <Input id="correct-cycle-reason" value={reason} onChange={(event) => setReason(event.target.value)} maxLength={200} required />
        </Field>
        <Button type="submit" className="w-full" disabled={!valid || correct.isPending}>Confirmar correção</Button>
      </form>
    </ResponsiveDialog>
  );
}
