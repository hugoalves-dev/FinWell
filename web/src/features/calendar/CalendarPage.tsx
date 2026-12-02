import { CalendarDays, Check, ChevronLeft, ChevronRight, SkipForward } from "lucide-react";
import { useMemo, useState } from "react";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { CertaintyBadge } from "@/components/status";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group";
import { api } from "@/lib/api";
import { addMonths, currentMonth, formatDayTitle, formatMonth, todayIso } from "@/lib/dates";
import { useFinanceMutation, useForecast, useOccurrences } from "@/lib/queries";
import type { Certainty } from "@/lib/types";
import { cn } from "@/lib/utils";

interface CalendarItem {
  key: string;
  date: string;
  description: string;
  amountCents: number;
  state: "expected" | "effective" | "skipped";
  certainty?: Certainty;
  overdue?: boolean;
  occurrenceId?: string;
}

/** Due dates and income in one chronological list; expected items look different from effective ones. */
export default function CalendarPage() {
  const [month, setMonth] = useState(currentMonth());
  const [filter, setFilter] = useState<"all" | "in" | "out">("all");
  const from = `${month}-01`;
  const to = `${addMonths(month, 1)}-01`;
  const today = todayIso();
  const forecast = useForecast(from < today ? today : from, to);
  const occurrences = useOccurrences(from, to);
  const confirm = useFinanceMutation((id: string) => api.post(`/occurrences/${id}/confirm`, {}), { success: "Confirmado: lançamento real criado." });
  const skip = useFinanceMutation((id: string) => api.post(`/occurrences/${id}/skip`), { success: "Ocorrência ignorada." });

  const items = useMemo<CalendarItem[]>(() => {
    const list: CalendarItem[] = [];
    for (const day of forecast.data?.days ?? [])
      for (const e of day.events) {
        if (day.date >= to) continue;
        const occurrenceId = e.sourceType === "occurrence" ? e.sourceId.split(":")[1] : undefined;
        list.push({ key: e.sourceId, date: day.date, description: e.description, amountCents: e.amountCents, state: "expected", certainty: e.certainty, overdue: e.overdue, occurrenceId });
      }
    for (const o of occurrences.data ?? [])
      if (o.status !== "Expected")
        list.push({
          key: `occ-${o.id}`,
          date: o.expectedOn,
          description: o.name,
          amountCents: o.kind === "Income" ? o.amountCents : -o.amountCents,
          state: o.status === "Confirmed" ? "effective" : "skipped",
        });
    return list
      .filter((i) => filter === "all" || (filter === "in" ? i.amountCents > 0 : i.amountCents < 0))
      .sort((a, b) => a.date.localeCompare(b.date));
  }, [forecast.data, occurrences.data, filter, to]);

  const byDay = useMemo(() => {
    const map = new Map<string, CalendarItem[]>();
    for (const i of items) map.set(i.date, [...(map.get(i.date) ?? []), i]);
    return [...map.entries()];
  }, [items]);

  const loading = forecast.isPending || occurrences.isPending;
  const error = forecast.error ?? occurrences.error;

  return (
    <>
      <PageHeader title="Calendário" description="Entradas e vencimentos. Itens previstos têm borda tracejada; confirmados ficam sólidos." />
      <div className="mb-4 flex flex-wrap items-center gap-2">
        <Button variant="outline" size="icon" onClick={() => setMonth(addMonths(month, -1))} aria-label="Mês anterior">
          <ChevronLeft aria-hidden />
        </Button>
        <span className="w-44 text-center text-lg font-semibold">{formatMonth(month)}</span>
        <Button variant="outline" size="icon" onClick={() => setMonth(addMonths(month, 1))} aria-label="Próximo mês">
          <ChevronRight aria-hidden />
        </Button>
        <ToggleGroup type="single" variant="outline" value={filter} onValueChange={(v) => v && setFilter(v as typeof filter)} className="ml-auto">
          <ToggleGroupItem value="all">Tudo</ToggleGroupItem>
          <ToggleGroupItem value="in">Entradas</ToggleGroupItem>
          <ToggleGroupItem value="out">Saídas</ToggleGroupItem>
        </ToggleGroup>
      </div>
      {loading ? (
        <LoadingBlock rows={5} />
      ) : error ? (
        <ErrorState error={error} />
      ) : byDay.length === 0 ? (
        <EmptyState icon={CalendarDays} title="Nada neste mês" description="Cadastre recorrências em Configurações e compras no cartão para ver os vencimentos." />
      ) : (
        <ol className="space-y-4">
          {byDay.map(([date, list]) => (
            <li key={date}>
              <h2 className={cn("mb-2 text-sm font-medium", date === today && "text-primary")}>
                {formatDayTitle(date)} {date === today && <Badge className="ml-1">hoje</Badge>}
              </h2>
              <div className="space-y-2">
                {list.map((i) => (
                  <Card
                    key={i.key}
                    className={cn(
                      "flex-row items-center gap-3 px-4 py-3",
                      i.state === "expected" && "border-dashed",
                      i.state === "skipped" && "opacity-60",
                      i.overdue && "border-danger/50",
                    )}
                  >
                    <div className="min-w-0 flex-1">
                      <p className={cn("truncate text-sm font-medium", i.state === "skipped" && "line-through")}>{i.description}</p>
                      <div className="mt-1 flex flex-wrap gap-1">
                        {i.state === "expected" && i.certainty && <CertaintyBadge value={i.certainty} />}
                        {i.state === "effective" && <Badge variant="outline" className="gap-1 text-positive"><Check className="size-3" aria-hidden />Efetivado</Badge>}
                        {i.state === "skipped" && <Badge variant="outline">Ignorado</Badge>}
                        {i.overdue && <Badge variant="outline" className="text-danger">Vencido, não pago</Badge>}
                      </div>
                    </div>
                    <Money cents={i.amountCents} tone="signed" className="font-medium" />
                    {i.occurrenceId && (
                      <div className="flex gap-1">
                        <Button size="sm" variant="outline" onClick={() => confirm.mutate(i.occurrenceId!)} disabled={confirm.isPending} aria-label={`Confirmar ${i.description}`}>
                          <Check aria-hidden /> <span className="hidden sm:inline">Confirmar</span>
                        </Button>
                        <Button size="icon" variant="ghost" onClick={() => skip.mutate(i.occurrenceId!)} disabled={skip.isPending} aria-label={`Ignorar ${i.description}`}>
                          <SkipForward aria-hidden />
                        </Button>
                      </div>
                    )}
                  </Card>
                ))}
              </div>
            </li>
          ))}
        </ol>
      )}
    </>
  );
}
