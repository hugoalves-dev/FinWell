import { AlertTriangle, Check, PiggyBank, Repeat } from "lucide-react";
import { useState } from "react";
import { MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Progress } from "@/components/ui/progress";
import { api } from "@/lib/api";
import { useFinanceMutation } from "@/lib/queries";
import type { BudgetLine, BudgetMonth, CategoryPolicy } from "@/lib/types";
import { cn } from "@/lib/utils";

const policyLabel: Record<CategoryPolicy, string> = {
  Tracking: "Acompanhar",
  MonthlyCap: "Limite mensal",
  Envelope: "Envelope",
  SinkingFund: "Fundo",
  BillCoverage: "Cobertura de fatura",
};

/** Inline-editable budget lines. Limit and cash reserve are shown as independent dimensions. */
export function BudgetTable({ month, data, onReserve }: { month: string; data: BudgetMonth; onReserve: (categoryId: string) => void }) {
  return (
    <div className="space-y-6">
      <Card className="gap-0 p-0">
        <div className="hidden grid-cols-[minmax(11rem,2fr)_repeat(5,minmax(0,1fr))_auto] gap-3 border-b px-4 py-2 text-xs font-medium text-muted-foreground lg:grid">
          <span>Categoria</span>
          <span className="text-right">Planejado</span>
          <span className="text-right">Realizado</span>
          <span className="text-right">Comprometido</span>
          <span className="text-right">Reservado</span>
          <span className="text-right">Disponível</span>
          <span className="w-9" />
        </div>
        <ul className="divide-y">
          {data.lines.map((line) => (
            <BudgetRow key={line.categoryId} month={month} line={line} onReserve={onReserve} />
          ))}
        </ul>
      </Card>
      {data.incomeLines.length > 0 && (
        <Card className="gap-0 p-0">
          <div className="border-b px-4 py-2 text-xs font-medium text-muted-foreground">Receitas do mês</div>
          <ul className="divide-y">
            {data.incomeLines.map((l) => (
              <li key={l.categoryId} className="flex items-center justify-between px-4 py-3 text-sm">
                {l.categoryName}
                <span className="flex items-center gap-3">
                  <span className="text-xs text-muted-foreground">
                    previsto <Money cents={l.plannedCents} />
                  </span>
                  <Money cents={l.spentCents} className="font-medium" />
                </span>
              </li>
            ))}
          </ul>
        </Card>
      )}
    </div>
  );
}

function BudgetRow({ month, line, onReserve }: { month: string; line: BudgetLine; onReserve: (categoryId: string) => void }) {
  const [editing, setEditing] = useState(false);
  const [value, setValue] = useState<number | null>(line.plannedCents);
  const save = useFinanceMutation((_: void) => api.put(`/budgets/${month}/lines/${line.categoryId}`, { plannedCents: value ?? 0 }), { onSuccess: () => setEditing(false) });
  const limit = line.plannedCents + line.rolloverInCents;
  const pct = limit > 0 ? Math.min(100, (100 * line.spentCents) / limit) : 0;

  return (
    <li className="grid grid-cols-2 gap-x-3 gap-y-2 px-4 py-3 lg:grid-cols-[minmax(11rem,2fr)_repeat(5,minmax(0,1fr))_auto] lg:items-center">
      <div className="col-span-2 min-w-0 lg:col-span-1">
        <div className="flex items-center gap-2">
          <span className="truncate font-medium">{line.categoryName}</span>
          {line.rollover && <Repeat className="size-3.5 shrink-0 text-muted-foreground" aria-label="Carrega saldo para o próximo mês" />}
        </div>
        <Badge variant="secondary" className="mt-1 text-[10px] font-normal">
          {policyLabel[line.policy]}
        </Badge>
        {limit > 0 && <Progress value={pct} className={cn("mt-2 h-1.5", line.overLimit && "[&>div]:bg-danger")} aria-label={`${Math.round(pct)}% do limite usado`} />}
        {line.overLimit && (
          <p className="mt-1 flex items-center gap-1 text-xs text-danger">
            <AlertTriangle className="size-3" aria-hidden /> Categoria acima do limite
          </p>
        )}
      </div>
      <Cell label="Planejado">
        {editing ? (
          <form
            className="flex items-center gap-1"
            onSubmit={(e) => {
              e.preventDefault();
              save.mutate();
            }}
          >
            <MoneyInput value={value} onChange={setValue} autoFocus />
            <Button type="submit" size="icon" variant="ghost" aria-label="Salvar planejado" disabled={save.isPending}>
              <Check aria-hidden />
            </Button>
          </form>
        ) : (
          <button type="button" className="rounded px-1 py-0.5 hover:bg-muted" onClick={() => setEditing(true)} aria-label={`Editar planejado de ${line.categoryName}`}>
            <Money cents={line.plannedCents} />
          </button>
        )}
        {line.rolloverInCents !== 0 && (
          <span className="block text-[11px] text-muted-foreground">
            <Money cents={line.rolloverInCents} tone="signed" /> do mês anterior
          </span>
        )}
      </Cell>
      <Cell label="Realizado">
        <Money cents={line.spentCents} />
      </Cell>
      <Cell label="Comprometido">
        <Money cents={line.committedCents} className="text-muted-foreground" />
      </Cell>
      <Cell label="Reservado">
        <Money cents={line.reservedCents} />
      </Cell>
      <Cell label="Disponível">
        {limit > 0 || line.policy !== "Tracking" ? (
          <Money cents={line.availableCents} tone={line.availableCents < 0 ? "signed" : "plain"} className="font-medium" />
        ) : (
          <span className="text-muted-foreground" title="Categoria só acompanhada, sem limite">—</span>
        )}
      </Cell>
      <div className="col-span-2 flex justify-end lg:col-span-1">
        <Button variant="ghost" size="icon" onClick={() => onReserve(line.categoryId)} aria-label={`Reservar para ${line.categoryName}`}>
          <PiggyBank aria-hidden />
        </Button>
      </div>
    </li>
  );
}

function Cell({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="text-sm lg:text-right">
      <span className="block text-[11px] text-muted-foreground lg:hidden">{label}</span>
      {children}
    </div>
  );
}
