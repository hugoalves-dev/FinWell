import { Area, AreaChart, CartesianGrid, ReferenceLine, XAxis, YAxis } from "recharts";
import { usePreferences } from "@/app/providers";
import { ChartContainer, ChartTooltip, ChartTooltipContent, type ChartConfig } from "@/components/ui/chart";
import { formatDate } from "@/lib/dates";
import { formatBRL } from "@/lib/money";

const config = { balance: { label: "Caixa projetado", color: "var(--chart-1)" } } satisfies ChartConfig;

/** Projected cash over time. The accessible alternative (table) is rendered by the caller. */
export function CashflowChart({ series, today, criticalDate }: { series: { date: string; balanceCents: number }[]; today: string; criticalDate?: string | null }) {
  const { privacy } = usePreferences();
  const data = series.map((p) => ({ date: p.date, balance: p.balanceCents / 100 }));
  return (
    <ChartContainer config={config} className="aspect-auto h-64 w-full" aria-hidden>
      <AreaChart data={data} margin={{ left: 4, right: 12, top: 8, bottom: 0 }}>
        <defs>
          <linearGradient id="fillBalance" x1="0" y1="0" x2="0" y2="1">
            <stop offset="5%" stopColor="var(--color-balance)" stopOpacity={0.35} />
            <stop offset="95%" stopColor="var(--color-balance)" stopOpacity={0.02} />
          </linearGradient>
        </defs>
        <CartesianGrid vertical={false} strokeDasharray="3 3" />
        <XAxis dataKey="date" tickLine={false} axisLine={false} minTickGap={32} tickFormatter={(d: string) => formatDate(d)} />
        <YAxis
          width={privacy ? 24 : 72}
          tickLine={false}
          axisLine={false}
          tickFormatter={(v: number) => (privacy ? "" : formatBRL(Math.round(v * 100)).replace(",00", ""))}
        />
        <ReferenceLine y={0} stroke="var(--danger)" strokeDasharray="4 4" />
        <ReferenceLine x={today} stroke="var(--muted-foreground)" label={{ value: "hoje", position: "insideTopLeft", fontSize: 11, fill: "var(--muted-foreground)" }} />
        {criticalDate && (
          <ReferenceLine x={criticalDate} stroke="var(--danger)" label={{ value: "crítico", position: "insideTopRight", fontSize: 11, fill: "var(--danger)" }} />
        )}
        <ChartTooltip
          content={
            <ChartTooltipContent
              labelFormatter={(_, payload) => formatDate(String(payload?.[0]?.payload?.date ?? ""), "medium")}
              formatter={(value) => (privacy ? "R$ •••••" : formatBRL(Math.round(Number(value) * 100)))}
            />
          }
        />
        <Area dataKey="balance" type="stepAfter" stroke="var(--color-balance)" fill="url(#fillBalance)" strokeWidth={2} isAnimationActive={false} />
      </AreaChart>
    </ChartContainer>
  );
}
