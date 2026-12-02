import { ArrowLeft, Loader2, PiggyBank, Plus, Receipt } from "lucide-react";
import { useState } from "react";
import { Link, useParams } from "react-router";
import { AccountSelect, Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader, Section } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { CycleBadge, SettlementBadge } from "@/components/status";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { api } from "@/lib/api";
import { formatDate, formatMonth, todayIso } from "@/lib/dates";
import { useAccounts, useFinanceMutation, useFreeCash, useStatement } from "@/lib/queries";
import type { StatementDetail } from "@/lib/types";

const adjustmentKinds = { Interest: "Juros", Fee: "Tarifa", Fine: "Multa", RevolvingCredit: "Rotativo", Credit: "Crédito", Refund: "Estorno/devolução", Other: "Outro" } as const;

export default function StatementPage() {
  const { statementId = "" } = useParams();
  const statement = useStatement(statementId);
  const [paying, setPaying] = useState(false);
  const [adjusting, setAdjusting] = useState(false);
  const [reserving, setReserving] = useState(false);

  if (statement.isPending) return <LoadingBlock rows={5} />;
  if (statement.isError) return <ErrorState error={statement.error} onRetry={() => void statement.refetch()} />;
  const s = statement.data;
  const coveragePct = s.openCents > 0 ? Math.min(100, (100 * s.coverageCents) / s.openCents) : 100;

  return (
    <>
      <Button variant="ghost" size="sm" asChild className="mb-3">
        <Link to={`/cartoes/${s.cardId}`}>
          <ArrowLeft aria-hidden /> {s.cardName}
        </Link>
      </Button>
      <PageHeader
        title={`Fatura de ${formatMonth(s.month)}`}
        description={`${s.cardName} · período ${formatDate(s.periodStart)} a ${formatDate(s.closingDate)} · vence ${formatDate(s.dueDate, "medium")}`}
        actions={
          <>
            <CycleBadge state={s.cycleState} />
            <SettlementBadge value={s.settlement} overdue={s.overdue} />
          </>
        }
      />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Summary label="Total da fatura" cents={s.totalCents} />
        <Summary label="Pago" cents={s.paidCents} />
        <Summary label={s.openCents < 0 ? "Crédito" : "Em aberto"} cents={Math.abs(s.openCents)} emphasis />
        <Card className="gap-2 p-4">
          <span className="text-sm text-muted-foreground">Cobertura reservada</span>
          <Money cents={s.coverageCents} className="text-xl font-semibold" />
          <div className="h-1.5 overflow-hidden rounded-full bg-muted" role="progressbar" aria-valuenow={Math.round(coveragePct)} aria-valuemin={0} aria-valuemax={100} aria-label="Cobertura">
            <div className="h-full bg-positive" style={{ width: `${coveragePct}%` }} />
          </div>
          {s.uncoveredCents > 0 ? (
            <span className="text-xs text-warning">
              Fatura sem cobertura: <Money cents={s.uncoveredCents} />
            </span>
          ) : (
            <span className="text-xs text-positive">Coberta</span>
          )}
        </Card>
      </div>
      <div className="mt-4 flex flex-wrap gap-2">
        <Button onClick={() => setPaying(true)} disabled={s.openCents <= 0 && s.cycleState === "Closed"}>
          <Receipt aria-hidden /> Pagar fatura
        </Button>
        <Button variant="outline" onClick={() => setReserving(true)}>
          <PiggyBank aria-hidden /> Reservar para esta fatura
        </Button>
        <Button variant="outline" onClick={() => setAdjusting(true)}>
          <Plus aria-hidden /> Juros, tarifa ou crédito
        </Button>
      </div>

      <Section title="Lançamentos" className="mt-6">
        {s.items.length === 0 && s.adjustments.length === 0 ? (
          <EmptyState icon={Receipt} title="Fatura sem lançamentos" />
        ) : (
          <Card className="p-0">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Data</TableHead>
                  <TableHead>Descrição</TableHead>
                  <TableHead className="text-right">Valor</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {s.items.map((i) => (
                  <TableRow key={i.installmentId}>
                    <TableCell className="whitespace-nowrap">{formatDate(i.purchasedOn)}</TableCell>
                    <TableCell>
                      {i.description}
                      {i.count > 1 && <span className="ml-1 text-xs text-muted-foreground">parcela {i.number}/{i.count}</span>}
                    </TableCell>
                    <TableCell className="text-right">
                      <Money cents={i.amountCents} />
                    </TableCell>
                  </TableRow>
                ))}
                {s.adjustments.map((a) => (
                  <TableRow key={a.id}>
                    <TableCell className="whitespace-nowrap">{formatDate(a.on)}</TableCell>
                    <TableCell>
                      {a.description} <span className="text-xs text-muted-foreground">({adjustmentKinds[a.kind as keyof typeof adjustmentKinds] ?? a.kind})</span>
                    </TableCell>
                    <TableCell className="text-right">
                      <Money cents={a.amountCents} tone={a.amountCents < 0 ? "signed" : "plain"} />
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </Card>
        )}
      </Section>

      {s.payments.length > 0 && (
        <Section title="Pagamentos" className="mt-6">
          <Card className="divide-y gap-0 p-0">
            {s.payments.map((p) => (
              <div key={p.id} className="flex items-center justify-between px-4 py-3 text-sm">
                <span className={p.reversed ? "text-muted-foreground line-through" : undefined}>{formatDate(p.paidOn, "medium")}</span>
                <Money cents={p.amountCents} />
              </div>
            ))}
          </Card>
        </Section>
      )}

      <PayDialog statement={s} open={paying} onOpenChange={setPaying} />
      <AdjustmentDialog statementId={s.id} open={adjusting} onOpenChange={setAdjusting} />
      <ReserveDialog statement={s} open={reserving} onOpenChange={setReserving} />
    </>
  );
}

function Summary({ label, cents, emphasis }: { label: string; cents: number; emphasis?: boolean }) {
  return (
    <Card className="gap-1 p-4">
      <span className="text-sm text-muted-foreground">{label}</span>
      <Money cents={cents} className={emphasis ? "text-2xl font-semibold" : "text-xl font-semibold"} />
    </Card>
  );
}

function PayDialog({ statement: s, open, onOpenChange }: { statement: StatementDetail; open: boolean; onOpenChange: (o: boolean) => void }) {
  const accounts = useAccounts();
  const [from, setFrom] = useState<string>();
  const [amount, setAmount] = useState<number | null>(Math.max(0, s.openCents));
  const [date, setDate] = useState(todayIso());
  const account = accounts.data?.find((a) => a.id === from);
  const pay = useFinanceMutation(
    (_: void, key) => api.post(`/statements/${s.id}/payments`, { fromAccountId: from, amountCents: amount, paidOn: date }, { idempotencyKey: key }),
    { success: "Pagamento registrado: caixa e dívida reduzidos, sem novo gasto.", onSuccess: () => onOpenChange(false) },
  );
  const remaining = s.openCents - (amount ?? 0);
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title={`Pagar fatura de ${formatMonth(s.month)}`} description="Pagamento é transferência do caixa para a dívida do cartão.">
      <form
        className="space-y-4"
        onSubmit={(e) => {
          e.preventDefault();
          if (from && amount) pay.mutate();
        }}
      >
        <Field label="Conta de origem" htmlFor="pay-from">
          <AccountSelect id="pay-from" accounts={accounts.data} value={from} onChange={setFrom} filter={(a) => ["Checking", "Savings", "Wallet"].includes(a.kind)} />
        </Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Valor" htmlFor="pay-amount">
            <MoneyInput id="pay-amount" value={amount} onChange={setAmount} />
          </Field>
          <Field label="Data" htmlFor="pay-date">
            <Input id="pay-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </Field>
        </div>
        <dl className="space-y-1 rounded-lg bg-muted/50 p-3 text-sm">
          <div className="flex justify-between">
            <dt>Saldo restante da fatura</dt>
            <dd>
              {remaining < 0 ? (
                <span className="text-positive">
                  crédito de <Money cents={-remaining} />
                </span>
              ) : (
                <Money cents={remaining} />
              )}
            </dd>
          </div>
          {account && amount != null && (
            <div className="flex justify-between">
              <dt>{account.name} após pagamento</dt>
              <dd>
                <Money cents={account.balanceCents - amount} tone={account.balanceCents - amount < 0 ? "signed" : "plain"} />
              </dd>
            </div>
          )}
          {s.coverageCents > 0 && (
            <div className="flex justify-between text-xs text-muted-foreground">
              <dt>Reserva da fatura consumida</dt>
              <dd>
                <Money cents={Math.min(s.coverageCents, amount ?? 0)} />
              </dd>
            </div>
          )}
        </dl>
        {remaining > 0 && amount ? <p className="text-xs text-muted-foreground">Pagamento parcial reduz a dívida. Rotativo e juros não são criados automaticamente.</p> : null}
        <Button type="submit" className="w-full" disabled={!from || !amount || pay.isPending}>
          {pay.isPending && <Loader2 className="animate-spin" aria-hidden />} Confirmar pagamento
        </Button>
      </form>
    </ResponsiveDialog>
  );
}

function AdjustmentDialog({ statementId, open, onOpenChange }: { statementId: string; open: boolean; onOpenChange: (o: boolean) => void }) {
  const [kind, setKind] = useState<keyof typeof adjustmentKinds>("Interest");
  const [amount, setAmount] = useState<number | null>(null);
  const [description, setDescription] = useState("");
  const [date, setDate] = useState(todayIso());
  const save = useFinanceMutation(
    (_: void, key) => api.post(`/statements/${statementId}/adjustments`, { kind, amountCents: amount, description, on: date }, { idempotencyKey: key }),
    { success: "Ajuste lançado na fatura.", onSuccess: () => onOpenChange(false) },
  );
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Ajuste explícito na fatura" description="Juros, multa e rotativo só existem quando você os informa — nada é presumido.">
      <div className="space-y-4">
        <div className="grid grid-cols-2 gap-3">
          <Field label="Tipo" htmlFor="ad-kind">
            <Select value={kind} onValueChange={(v) => setKind(v as keyof typeof adjustmentKinds)}>
              <SelectTrigger id="ad-kind" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Object.entries(adjustmentKinds).map(([k, label]) => (
                  <SelectItem key={k} value={k}>
                    {label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
          <Field label="Valor" htmlFor="ad-amount" hint={kind === "Credit" || kind === "Refund" ? "Reduz a fatura" : "Aumenta a fatura"}>
            <MoneyInput id="ad-amount" value={amount} onChange={setAmount} />
          </Field>
        </div>
        <Field label="Descrição" htmlFor="ad-desc">
          <Input id="ad-desc" value={description} onChange={(e) => setDescription(e.target.value)} maxLength={200} />
        </Field>
        <Field label="Data" htmlFor="ad-date">
          <Input id="ad-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
        </Field>
        <Button className="w-full" disabled={!amount || !description.trim() || save.isPending} onClick={() => save.mutate()}>
          Lançar ajuste
        </Button>
      </div>
    </ResponsiveDialog>
  );
}

function ReserveDialog({ statement: s, open, onOpenChange }: { statement: StatementDetail; open: boolean; onOpenChange: (o: boolean) => void }) {
  const free = useFreeCash();
  const [amount, setAmount] = useState<number | null>(s.uncoveredCents || null);
  const save = useFinanceMutation(
    (_: void, key) => api.post("/reservations/allocate", { kind: "Statement", targetId: s.id, amountCents: amount }, { idempotencyKey: key }),
    { success: "Reserva criada. O saldo bancário não muda.", onSuccess: () => onOpenChange(false) },
  );
  const after = (free.data?.freeCashAfterReservationsCents ?? 0) - (amount ?? 0);
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Reservar para a fatura" description="Separa caixa real para pagar esta fatura; o pagamento consome a reserva.">
      <div className="space-y-4">
        <p className="text-sm">
          Caixa livre de reservas hoje: <Money cents={free.data?.freeCashAfterReservationsCents ?? 0} className="font-medium" />
        </p>
        <Field label="Valor a reservar" htmlFor="rs-amount">
          <MoneyInput id="rs-amount" value={amount} onChange={setAmount} autoFocus />
        </Field>
        {amount != null && (
          <p className={after < 0 ? "text-sm text-danger" : "text-sm text-muted-foreground"}>
            {after < 0 ? "Reserva acima do caixa real: " : "Caixa livre após reservar: "}
            <Money cents={after} />
          </p>
        )}
        <Button className="w-full" disabled={!amount || save.isPending} onClick={() => save.mutate()}>
          Reservar
        </Button>
      </div>
    </ResponsiveDialog>
  );
}
