import { AlertTriangle } from "lucide-react";
import { useState } from "react";
import { Bar, CartesianGrid, ComposedChart, Line, XAxis, YAxis } from "recharts";
import { usePreferences } from "@/app/providers";
import { Money } from "@/components/money";
import { ErrorState, LoadingBlock } from "@/components/page";
import { CertaintyBadge } from "@/components/status";
import { Card } from "@/components/ui/card";
import { ChartContainer, ChartTooltip, ChartTooltipContent, type ChartConfig } from "@/components/ui/chart";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { addDays, formatDate, formatMonth, todayIso } from "@/lib/dates";
import { formatBRL } from "@/lib/money";
import { useForecast } from "@/lib/queries";

const config = {
  inflow: { label: "Entradas", color: "var(--chart-2)" },
  outflow: { label: "Saídas", color: "var(--chart-4)" },
  end: { label: "Caixa no fim do mês", color: "var(--chart-1)" },
} satisfies ChartConfig;

export function ForecastPanel() {
  const [months, setMonths] = useState(12);
  const [conservative, setConservative] = useState(false);
  const today = todayIso();
  const forecast = useForecast(today, addDays(today, Math.round(months * 30.44)), conservative);
  const { privacy } = usePreferences();

  if (forecast.isPending) return <LoadingBlock rows={4} />;
  if (forecast.isError) return <ErrorState error={forecast.error} onRetry={() => void forecast.refetch()} />;
  const f = forecast.data;
  const data = f.months.map((m) => ({ month: m.month, inflow: m.inflowCents / 100, outflow: -m.outflowCents / 100, end: m.endBalanceCents / 100 }));
  const events = f.days.flatMap((d) => d.events.map((e) => ({ ...e, balance: d.endBalanceCents }))).slice(0, 120);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-4">
        <Select value={String(months)} onValueChange={(v) => setMonths(Number(v))}>
          <SelectTrigger className="w-40" aria-label="Horizonte">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {[3, 6, 12, 24].map((m) => (
              <SelectItem key={m} value={String(m)}>
                {m} meses
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
        <div className="flex items-center gap-2">
          <Switch id="conservative" checked={conservative} onCheckedChange={setConservative} />
          <Label htmlFor="conservative">Conservador (ignora entradas incertas)</Label>
        </div>
      </div>

      {f.firstNegativeDate ? (
        <div role="alert" className="flex items-center gap-2 rounded-xl border border-danger/40 bg-danger-soft p-3 text-sm">
          <AlertTriangle className="size-4 text-danger" aria-hidden />
          Déficit projetado: o caixa fica negativo em <strong>{formatDate(f.firstNegativeDate, "medium")}</strong> — menor saldo <Money cents={f.lowestBalanceCents} /> em {formatDate(f.lowestBalanceDate)}.
        </div>
      ) : (
        <p className="text-sm text-muted-foreground">
          Sem déficit no horizonte. Menor saldo: <Money cents={f.lowestBalanceCents} /> em {formatDate(f.lowestBalanceDate, "medium")}.
        </p>
      )}

      <Card className="p-4">
        <ChartContainer config={config} className="aspect-auto h-72 w-full" aria-hidden>
          <ComposedChart data={data}>
            <CartesianGrid vertical={false} strokeDasharray="3 3" />
            <XAxis dataKey="month" tickLine={false} axisLine={false} tickFormatter={(m: string) => formatMonth(m, "short")} />
            <YAxis width={privacy ? 24 : 72} tickLine={false} axisLine={false} tickFormatter={(v: number) => (privacy ? "" : formatBRL(Math.round(v * 100)).replace(",00", ""))} />
            <ChartTooltip content={<ChartTooltipContent formatter={(v, name) => `${config[name as keyof typeof config].label}: ${privacy ? "R$ •••••" : formatBRL(Math.round(Number(v) * 100))}`} />} />
            <Bar dataKey="inflow" fill="var(--color-inflow)" radius={4} isAnimationActive={false} />
            <Bar dataKey="outflow" fill="var(--color-outflow)" radius={4} isAnimationActive={false} />
            <Line dataKey="end" stroke="var(--color-end)" strokeWidth={2} dot={false} isAnimationActive={false} />
          </ComposedChart>
        </ChartContainer>
      </Card>

      <Card className="p-0">
        <Table>
          <caption className="sr-only">Projeção mensal</caption>
          <TableHeader>
            <TableRow>
              <TableHead>Mês</TableHead>
              <TableHead className="text-right">Entradas</TableHead>
              <TableHead className="text-right">Saídas</TableHead>
              <TableHead className="text-right">Caixa no fim</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {f.months.map((m) => (
              <TableRow key={m.month}>
                <TableCell >{formatMonth(m.month)}</TableCell>
                <TableCell className="text-right">
                  <Money cents={m.inflowCents} />
                </TableCell>
                <TableCell className="text-right">
                  <Money cents={m.outflowCents} />
                </TableCell>
                <TableCell className="text-right">
                  <Money cents={m.endBalanceCents} tone={m.endBalanceCents < 0 ? "signed" : "plain"} className="font-medium" />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </Card>

      <Card className="p-0">
        <div className="border-b px-4 py-2 text-sm font-medium">Eventos (cada fonte aparece uma vez)</div>
        <ul className="max-h-96 divide-y overflow-y-auto">
          {events.map((e) => (
            <li key={e.sourceId} className="flex items-center gap-3 px-4 py-2 text-sm">
              <span className="w-14 shrink-0 text-muted-foreground">{formatDate(e.date)}</span>
              <span className="min-w-0 flex-1 truncate">
                {e.description} {e.overdue && <span className="text-xs text-danger">(vencido)</span>}
              </span>
              <CertaintyBadge value={e.certainty} />
              <Money cents={e.amountCents} tone="signed" className="w-28 text-right" />
            </li>
          ))}
        </ul>
      </Card>
    </div>
  );
}
