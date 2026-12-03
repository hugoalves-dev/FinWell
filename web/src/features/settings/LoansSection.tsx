import { Landmark, Plus } from "lucide-react";
import { useState } from "react";
import { DeleteButton } from "@/components/delete-button";
import { AccountSelect, Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, LoadingBlock } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { api } from "@/lib/api";
import { addMonths, formatDate, todayIso } from "@/lib/dates";
import { useAccounts, useFinanceMutation, useLoans } from "@/lib/queries";
import type { Loan } from "@/lib/types";
import { formatBRL } from "@/lib/money";

export function LoansSection() {
  const loans = useLoans();
  const [creating, setCreating] = useState(false);
  const [paying, setPaying] = useState<{ loan: Loan; number: number } | null>(null);
  if (loans.isPending) return <LoadingBlock rows={3} />;
  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm text-muted-foreground">Cronograma informado por você. Saldo devedor e juros só aparecem quando conhecidos — nada é inventado.</p>
        <Button onClick={() => setCreating(true)}>
          <Plus aria-hidden /> Novo financiamento
        </Button>
      </div>
      {(loans.data ?? []).length === 0 ? (
        <EmptyState icon={Landmark} title="Nenhum financiamento" description="Cadastre carro, imóvel ou empréstimo com as parcelas a vencer." />
      ) : (
        loans.data!.map((l) => {
          const next = l.installments.find((i) => !i.paid);
          return (
            <Card key={l.id} className="gap-3 p-4">
              <div className="flex flex-wrap items-start justify-between gap-2">
                <div>
                  <p className="font-medium">{l.name}</p>
                  <p className="text-xs text-muted-foreground">
                    {l.lender && `${l.lender} · `}
                    {l.paidCount}/{l.totalCount} pagas
                  </p>
                </div>
                <div className="text-right text-sm">
                  <div>
                    Saldo devedor: {l.outstandingCents != null ? <Money cents={l.outstandingCents} className="font-medium" /> : <span className="text-muted-foreground">não informado</span>}
                  </div>
                  <div className="text-xs text-muted-foreground">
                    A vencer: <Money cents={l.remainingScheduledCents} />
                  </div>
                </div>
              </div>
              {l.paidCount === 0 && (
                <DeleteButton
                  path={`/loans/${l.id}`}
                  label="Excluir financiamento"
                  title={`Excluir ${l.name}?`}
                  description="Use para um financiamento cadastrado por engano. Só é possível enquanto nenhuma parcela foi paga; o saldo devedor informado no cadastro é estornado. A exclusão não pode ser desfeita."
                  success="Financiamento excluído."
                  size="sm"
                  className="self-start"
                />
              )}
              {next && (
                <div className="flex flex-wrap items-center gap-2 rounded-lg bg-muted/50 p-2 text-sm">
                  Próxima: parcela {next.number} · {formatDate(next.dueDate, "medium")} · <Money cents={next.amountCents} />
                  {next.overdue && <Badge variant="outline" className="text-danger">Vencida</Badge>}
                  <Button size="sm" className="ml-auto" onClick={() => setPaying({ loan: l, number: next.number })}>
                    Pagar
                  </Button>
                </div>
              )}
            </Card>
          );
        })
      )}
      <CreateLoanDialog open={creating} onOpenChange={setCreating} />
      <PayLoanDialog state={paying} onClose={() => setPaying(null)} />
    </div>
  );
}

function CreateLoanDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (o: boolean) => void }) {
  const [name, setName] = useState("");
  const [lender, setLender] = useState("");
  const [outstanding, setOutstanding] = useState<number | null>(null);
  const [installment, setInstallment] = useState<number | null>(null);
  const [count, setCount] = useState(12);
  const [firstDue, setFirstDue] = useState(todayIso());
  const save = useFinanceMutation(
    (_: void, key) => {
      const day = firstDue.slice(8, 10);
      const installments = Array.from({ length: count }, (_, i) => {
        const month = addMonths(firstDue.slice(0, 7), i);
        const [y, m] = month.split("-").map(Number);
        const last = new Date(Date.UTC(y!, m!, 0)).getUTCDate();
        return { number: i + 1, dueDate: `${month}-${String(Math.min(Number(day), last)).padStart(2, "0")}`, amountCents: installment };
      });
      return api.post("/loans", { name, lender: lender || undefined, outstandingCents: outstanding ?? undefined, startDate: todayIso(), installments }, { idempotencyKey: key });
    },
    { success: "Financiamento cadastrado; parcelas entram na projeção.", onSuccess: () => onOpenChange(false) },
  );
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Novo financiamento" description="Gera um cronograma de parcelas iguais; ajuste depois se o contrato for diferente.">
      <div className="space-y-4">
        <div className="grid grid-cols-2 gap-3">
          <Field label="Nome" htmlFor="ln-name">
            <Input id="ln-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} />
          </Field>
          <Field label="Credor" htmlFor="ln-lender">
            <Input id="ln-lender" value={lender} onChange={(e) => setLender(e.target.value)} maxLength={120} />
          </Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Valor da parcela" htmlFor="ln-inst">
            <MoneyInput id="ln-inst" value={installment} onChange={setInstallment} />
          </Field>
          <Field label="Parcelas restantes" htmlFor="ln-count">
            <Input id="ln-count" type="number" min={1} max={420} value={count} onChange={(e) => setCount(Math.max(1, Math.min(420, Number(e.target.value))))} />
          </Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="1º vencimento" htmlFor="ln-first">
            <Input id="ln-first" type="date" value={firstDue} onChange={(e) => setFirstDue(e.target.value)} />
          </Field>
          <Field label="Saldo devedor (se souber)" htmlFor="ln-out" hint="Deixe vazio se não souber.">
            <MoneyInput id="ln-out" value={outstanding} onChange={setOutstanding} />
          </Field>
        </div>
        <Button className="w-full" disabled={!name.trim() || !installment || save.isPending} onClick={() => save.mutate()}>
          Cadastrar
        </Button>
      </div>
    </ResponsiveDialog>
  );
}

function PayLoanDialog({ state, onClose }: { state: { loan: Loan; number: number } | null; onClose: () => void }) {
  const accounts = useAccounts();
  const [from, setFrom] = useState<string>();
  const [date, setDate] = useState(todayIso());
  const [prepay, setPrepay] = useState(false);
  const [numbers, setNumbers] = useState<number[]>([]);
  const [amount, setAmount] = useState<number | null>(null);
  const eligible = (state?.loan.installments ?? []).filter((i) => !i.paid && i.dueDate > date).sort((a, b) => b.number - a.number);
  const selected = eligible.filter((i) => numbers.includes(i.number));
  const total = selected.reduce((sum, i) => sum + i.amountCents, 0);
  const close = () => { setPrepay(false); setNumbers([]); setAmount(null); setFrom(undefined); setDate(todayIso()); onClose(); };
  const pay = useFinanceMutation(
    (_: void, key) => prepay
      ? api.post(`/loans/${state?.loan.id}/installments/prepay`, { fromAccountId: from, paidOn: date, numbers, amountCents: amount }, { idempotencyKey: key })
      : api.post(`/loans/${state?.loan.id}/installments/${state?.number}/pay`, { fromAccountId: from, paidOn: date }, { idempotencyKey: key }),
    { success: "Parcela paga.", onSuccess: onClose },
  );
  return (
    <ResponsiveDialog open={state !== null} onOpenChange={(o) => !o && close()} title={prepay ? `Antecipar parcelas — ${state?.loan.name ?? ""}` : `Pagar parcela ${state?.number ?? ""} — ${state?.loan.name ?? ""}`}>
      <div className="space-y-4">
        <Button variant="outline" onClick={() => { setPrepay(!prepay); setNumbers([]); setAmount(null); }}>
          {prepay ? "Pagar próxima parcela" : "Antecipar parcelas"}
        </Button>
        {prepay && <div className="max-h-48 space-y-2 overflow-y-auto">
          {eligible.map((i) => <label key={i.number} className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={numbers.includes(i.number)} onChange={(e) => setNumbers(e.target.checked ? [...numbers, i.number] : numbers.filter((n) => n !== i.number))} />
            Parcela {i.number} · {formatDate(i.dueDate, "medium")} · <Money cents={i.amountCents} />
          </label>)}
        </div>}
        {prepay && <Field label="Valor total pago" htmlFor="lp-amount"><MoneyInput id="lp-amount" value={amount} onChange={setAmount} /></Field>}
        {prepay && <p className="text-sm">Total original: {formatBRL(total)} · Economia: {formatBRL(Math.max(0, total - (amount ?? 0)))}</p>}
        <Field label="Conta" htmlFor="lp-from">
          <AccountSelect id="lp-from" accounts={accounts.data} value={from} onChange={setFrom} filter={(a) => ["Checking", "Savings", "Wallet"].includes(a.kind)} />
        </Field>
        <Field label="Data" htmlFor="lp-date">
          <Input id="lp-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
        </Field>
        <Button className="w-full" disabled={!from || pay.isPending || (prepay && (!selected.length || selected.length !== numbers.length || !amount || amount > total))} onClick={() => pay.mutate()}>
          Confirmar pagamento
        </Button>
      </div>
    </ResponsiveDialog>
  );
}
