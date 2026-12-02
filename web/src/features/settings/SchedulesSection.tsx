import { Pause, Play, Plus, Repeat } from "lucide-react";
import { useState } from "react";
import { AccountSelect, CategorySelect, Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, LoadingBlock } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { api } from "@/lib/api";
import { formatDate, todayIso } from "@/lib/dates";
import { useAccounts, useCategories, useFinanceMutation, useSchedules } from "@/lib/queries";
import { Toggle } from "./CategoriesSection";

const incomeTypes = { Salary: "Salário", Advance: "Adiantamento", Vacation: "Férias", Thirteenth: "13º", Overtime: "Horas extras", Benefit: "Benefício", Other: "Outra" } as const;

export function SchedulesSection() {
  const schedules = useSchedules();
  const [creating, setCreating] = useState(false);
  const pause = useFinanceMutation((v: { id: string; paused: boolean }) => api.post(`/schedules/${v.id}/pause`, { paused: v.paused }), { success: "Recorrência atualizada." });
  if (schedules.isPending) return <LoadingBlock rows={3} />;
  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between gap-2">
        <p className="text-sm text-muted-foreground">Recorrências geram apenas previsões; o lançamento real acontece quando você confirma (no Calendário ou na Conciliação).</p>
        <Button onClick={() => setCreating(true)}>
          <Plus aria-hidden /> Nova recorrência
        </Button>
      </div>
      {(schedules.data ?? []).length === 0 ? (
        <EmptyState icon={Repeat} title="Nenhuma recorrência" description="Salário no 5º dia útil, aluguel, assinaturas…" />
      ) : (
        <Card className="divide-y gap-0 p-0">
          {schedules.data!.map((s) => (
            <div key={s.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1">
                <p className="font-medium">{s.name}</p>
                <p className="text-xs text-muted-foreground">
                  {s.nthBusinessDay ? `${s.nthBusinessDay}º dia útil` : s.dayOfMonth ? `todo dia ${s.dayOfMonth}` : s.frequency}
                  {s.nextOccurrence && ` · próxima ${formatDate(s.nextOccurrence, "medium")}`}
                  {s.isEstimate && " · valor estimado"}
                </p>
              </div>
              {s.paused && <Badge variant="outline">Pausada</Badge>}
              <Money cents={s.kind === "Income" ? s.amountCents : -s.amountCents} tone="signed" />
              <Button variant="ghost" size="icon" onClick={() => pause.mutate({ id: s.id, paused: !s.paused })} aria-label={s.paused ? `Retomar ${s.name}` : `Pausar ${s.name}`}>
                {s.paused ? <Play aria-hidden /> : <Pause aria-hidden />}
              </Button>
            </div>
          ))}
        </Card>
      )}
      <ScheduleDialog open={creating} onOpenChange={setCreating} />
    </div>
  );
}

function ScheduleDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (o: boolean) => void }) {
  const accounts = useAccounts();
  const categories = useCategories();
  const [name, setName] = useState("");
  const [kind, setKind] = useState<"Income" | "Expense">("Expense");
  const [incomeType, setIncomeType] = useState<keyof typeof incomeTypes>("Salary");
  const [amount, setAmount] = useState<number | null>(null);
  const [accountId, setAccountId] = useState<string>();
  const [categoryId, setCategoryId] = useState<string>();
  const [rule, setRule] = useState<"day" | "business">("day");
  const [day, setDay] = useState(10);
  const [start, setStart] = useState(todayIso());
  const [end, setEnd] = useState("");
  const [estimate, setEstimate] = useState(false);
  const [saturday, setSaturday] = useState(false);
  const save = useFinanceMutation(
    (_: void) =>
      api.post("/schedules", {
        name,
        kind,
        incomeType: kind === "Income" ? incomeType : undefined,
        amountCents: amount,
        accountId,
        categoryId,
        frequency: "Monthly",
        interval: 1,
        startDate: start,
        endDate: end || undefined,
        dayOfMonth: rule === "day" ? day : undefined,
        nthBusinessDay: rule === "business" ? day : undefined,
        shift: "Next",
        calendar: kind === "Income" ? "Labor" : "Banking",
        saturdayIsBusinessDay: saturday,
        isEstimate: estimate,
      }),
    { success: "Recorrência criada; previsões geradas para 12 meses.", onSuccess: () => onOpenChange(false) },
  );
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Nova recorrência mensal" description="Datas em fim de semana/feriado vão para o próximo dia útil.">
      <div className="space-y-4">
        <div className="grid grid-cols-2 gap-3">
          <Field label="Nome" htmlFor="sc-name">
            <Input id="sc-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} />
          </Field>
          <Field label="Tipo" htmlFor="sc-kind">
            <Select value={kind} onValueChange={(v) => setKind(v as typeof kind)}>
              <SelectTrigger id="sc-kind" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="Expense">Despesa</SelectItem>
                <SelectItem value="Income">Receita</SelectItem>
              </SelectContent>
            </Select>
          </Field>
        </div>
        {kind === "Income" && (
          <Field label="Tipo de receita" htmlFor="sc-it">
            <Select value={incomeType} onValueChange={(v) => setIncomeType(v as keyof typeof incomeTypes)}>
              <SelectTrigger id="sc-it" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Object.entries(incomeTypes).map(([k, l]) => (
                  <SelectItem key={k} value={k}>
                    {l}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
        )}
        <div className="grid grid-cols-2 gap-3">
          <Field label="Valor" htmlFor="sc-amount">
            <MoneyInput id="sc-amount" value={amount} onChange={setAmount} />
          </Field>
          <Field label="Conta ou cartão" htmlFor="sc-account">
            <AccountSelect id="sc-account" accounts={accounts.data} value={accountId} onChange={setAccountId} filter={(a) => kind === "Expense" || a.kind !== "CreditCard"} />
          </Field>
        </div>
        <Field label="Categoria" htmlFor="sc-cat">
          <CategorySelect id="sc-cat" categories={categories.data} value={categoryId} onChange={setCategoryId} kind={kind} />
        </Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Regra" htmlFor="sc-rule">
            <Select value={rule} onValueChange={(v) => setRule(v as typeof rule)}>
              <SelectTrigger id="sc-rule" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="day">Dia fixo do mês</SelectItem>
                <SelectItem value="business">N-ésimo dia útil</SelectItem>
              </SelectContent>
            </Select>
          </Field>
          <Field label={rule === "day" ? "Dia" : "Dia útil nº"} htmlFor="sc-day">
            <Input id="sc-day" type="number" min={1} max={rule === "day" ? 31 : 23} value={day} onChange={(e) => setDay(Number(e.target.value))} />
          </Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Início" htmlFor="sc-start">
            <Input id="sc-start" type="date" value={start} onChange={(e) => setStart(e.target.value)} />
          </Field>
          <Field label="Fim (opcional)" htmlFor="sc-end">
            <Input id="sc-end" type="date" value={end} onChange={(e) => setEnd(e.target.value)} />
          </Field>
        </div>
        <Toggle id="sc-est" label="Valor varia (estimado)" checked={estimate} onChange={setEstimate} />
        {rule === "business" && <Toggle id="sc-sat" label="Contar sábado como dia útil (calendário trabalhista)" checked={saturday} onChange={setSaturday} />}
        <Button className="w-full" disabled={!name.trim() || !amount || !accountId || save.isPending} onClick={() => save.mutate()}>
          Criar recorrência
        </Button>
      </div>
    </ResponsiveDialog>
  );
}
