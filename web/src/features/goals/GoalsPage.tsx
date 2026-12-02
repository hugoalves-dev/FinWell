import { Loader2, Minus, Plus, Target } from "lucide-react";
import { useState } from "react";
import { Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Progress } from "@/components/ui/progress";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { api } from "@/lib/api";
import { formatDate } from "@/lib/dates";
import { useFinanceMutation, useFreeCash, useGoals } from "@/lib/queries";
import type { Goal } from "@/lib/types";

const kinds = { Emergency: "Reserva de emergência", Maintenance: "Manutenção", Purchase: "Compra futura", Other: "Outra" } as const;

export default function GoalsPage() {
  const goals = useGoals();
  const free = useFreeCash();
  const [creating, setCreating] = useState(false);
  const [moving, setMoving] = useState<{ goal: Goal; mode: "contribute" | "withdraw" } | null>(null);

  return (
    <>
      <PageHeader
        title="Metas"
        description={
          <>
            Aportes reservam caixa real — não são despesas. Caixa livre de reservas: <Money cents={free.data?.freeCashAfterReservationsCents ?? 0} />.
          </>
        }
        actions={
          <Button onClick={() => setCreating(true)}>
            <Plus aria-hidden /> Nova meta
          </Button>
        }
      />
      {goals.isPending ? (
        <LoadingBlock rows={3} />
      ) : goals.isError ? (
        <ErrorState error={goals.error} onRetry={() => void goals.refetch()} />
      ) : goals.data.length === 0 ? (
        <EmptyState icon={Target} title="Nenhuma meta" description="Reserva de emergência, manutenção do carro, uma viagem…" action={<Button onClick={() => setCreating(true)}>Criar meta</Button>} />
      ) : (
        <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
          {goals.data.map((g) => (
            <Card key={g.id} className="gap-3 p-5">
              <div className="flex items-start justify-between gap-2">
                <div>
                  <p className="font-semibold">{g.name}</p>
                  <p className="text-xs text-muted-foreground">
                    {kinds[g.kind]}
                    {g.targetDate && ` · até ${formatDate(g.targetDate, "medium")}`}
                  </p>
                </div>
                <span className="text-sm font-medium">{Math.round(g.progress * 100)}%</span>
              </div>
              <Progress value={g.progress * 100} aria-label={`Progresso de ${g.name}`} />
              <div className="flex justify-between text-sm">
                <span>
                  <Money cents={g.reservedCents} className="font-medium" /> <span className="text-muted-foreground">reservado</span>
                </span>
                <span className="text-muted-foreground">
                  de <Money cents={g.targetCents} />
                </span>
              </div>
              {g.suggestedMonthlyCents != null && (
                <p className="text-xs text-muted-foreground">
                  Para chegar no prazo: <Money cents={g.suggestedMonthlyCents} /> por mês {g.plannedMonthlyCents != null && <>(planejado <Money cents={g.plannedMonthlyCents} />)</>}
                </p>
              )}
              <div className="flex gap-2">
                <Button size="sm" className="flex-1" onClick={() => setMoving({ goal: g, mode: "contribute" })}>
                  <Plus aria-hidden /> Aportar
                </Button>
                <Button size="sm" variant="outline" onClick={() => setMoving({ goal: g, mode: "withdraw" })} disabled={g.reservedCents === 0}>
                  <Minus aria-hidden /> Resgatar
                </Button>
              </div>
            </Card>
          ))}
        </div>
      )}
      <CreateGoalDialog open={creating} onOpenChange={setCreating} />
      <MoveDialog state={moving} onClose={() => setMoving(null)} />
    </>
  );
}

function CreateGoalDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (o: boolean) => void }) {
  const [name, setName] = useState("");
  const [kind, setKind] = useState<keyof typeof kinds>("Emergency");
  const [target, setTarget] = useState<number | null>(null);
  const [date, setDate] = useState("");
  const [monthly, setMonthly] = useState<number | null>(null);
  const save = useFinanceMutation(
    (_: void) => api.post("/goals", { name, kind, targetCents: target, targetDate: date || undefined, plannedMonthlyCents: monthly ?? undefined }),
    { success: "Meta criada.", onSuccess: () => onOpenChange(false) },
  );
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Nova meta">
      <div className="space-y-4">
        <Field label="Nome" htmlFor="g-name">
          <Input id="g-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} autoFocus />
        </Field>
        <Field label="Tipo" htmlFor="g-kind">
          <Select value={kind} onValueChange={(v) => setKind(v as keyof typeof kinds)}>
            <SelectTrigger id="g-kind" className="w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {Object.entries(kinds).map(([k, l]) => (
                <SelectItem key={k} value={k}>
                  {l}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Valor alvo" htmlFor="g-target">
            <MoneyInput id="g-target" value={target} onChange={setTarget} />
          </Field>
          <Field label="Data alvo (opcional)" htmlFor="g-date">
            <Input id="g-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </Field>
        </div>
        <Field label="Aporte mensal planejado (opcional)" htmlFor="g-monthly">
          <MoneyInput id="g-monthly" value={monthly} onChange={setMonthly} />
        </Field>
        <Button className="w-full" disabled={!name.trim() || !target || save.isPending} onClick={() => save.mutate()}>
          {save.isPending && <Loader2 className="animate-spin" aria-hidden />} Criar meta
        </Button>
      </div>
    </ResponsiveDialog>
  );
}

function MoveDialog({ state, onClose }: { state: { goal: Goal; mode: "contribute" | "withdraw" } | null; onClose: () => void }) {
  const [amount, setAmount] = useState<number | null>(null);
  const save = useFinanceMutation(
    (_: void, key) => api.post(`/goals/${state?.goal.id}/${state?.mode}`, { amountCents: amount }, { idempotencyKey: key }),
    { success: state?.mode === "contribute" ? "Aporte reservado." : "Resgate liberado para o caixa livre.", onSuccess: onClose },
  );
  return (
    <ResponsiveDialog open={state !== null} onOpenChange={(o) => !o && onClose()} title={state?.mode === "contribute" ? `Aportar em ${state.goal.name}` : `Resgatar de ${state?.goal.name ?? ""}`} description="O saldo bancário não muda: só o destino do dinheiro.">
      <div className="space-y-4">
        <Field label="Valor" htmlFor="gm-amount">
          <MoneyInput id="gm-amount" value={amount} onChange={setAmount} autoFocus />
        </Field>
        <Button className="w-full" disabled={!amount || save.isPending} onClick={() => save.mutate()}>
          Confirmar
        </Button>
      </div>
    </ResponsiveDialog>
  );
}
