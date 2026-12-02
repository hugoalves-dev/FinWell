import { FlaskConical, Loader2, Plus, Trash2 } from "lucide-react";
import { useState } from "react";
import { Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Switch } from "@/components/ui/switch";
import { api } from "@/lib/api";
import { addMonths, currentMonth, formatDate, todayIso } from "@/lib/dates";
import type { ScenarioPreview } from "@/lib/types";

interface DraftEvent {
  id: number;
  date: string;
  amountCents: number | null;
  description: string;
  outflow: boolean;
}

/** Isolated "what if": nothing here touches real data. */
export function ScenarioPanel() {
  const [events, setEvents] = useState<DraftEvent[]>([{ id: 1, date: todayIso(), amountCents: null, description: "", outflow: true }]);
  const [conservative, setConservative] = useState(false);
  const [result, setResult] = useState<ScenarioPreview | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const to = `${addMonths(currentMonth(), 12)}-01`;

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      setResult(
        await api.post<ScenarioPreview>("/scenarios/preview", {
          from: todayIso(),
          to,
          conservative,
          addEvents: events
            .filter((e) => e.amountCents && e.description.trim())
            .map((e) => ({ date: e.date, amountCents: (e.outflow ? -1 : 1) * (e.amountCents ?? 0), description: e.description })),
        }),
      );
    } catch (e) {
      setError(e instanceof Error ? e.message : "Falha ao simular.");
    } finally {
      setBusy(false);
    }
  };

  const update = (id: number, patch: Partial<DraftEvent>) => setEvents((list) => list.map((e) => (e.id === id ? { ...e, ...patch } : e)));

  return (
    <div className="grid gap-6 lg:grid-cols-2">
      <Card className="gap-4 p-4">
        <div className="flex items-center gap-2 font-medium">
          <FlaskConical className="size-4" aria-hidden /> Eventos hipotéticos
        </div>
        {events.map((e) => (
          <div key={e.id} className="grid grid-cols-[1fr_auto] gap-2 rounded-lg border p-3">
            <div className="grid gap-2 sm:grid-cols-2">
              <Field label="Descrição" htmlFor={`sc-d-${e.id}`}>
                <Input id={`sc-d-${e.id}`} value={e.description} onChange={(ev) => update(e.id, { description: ev.target.value })} placeholder="Ex.: viagem" />
              </Field>
              <Field label="Data" htmlFor={`sc-t-${e.id}`}>
                <Input id={`sc-t-${e.id}`} type="date" value={e.date} onChange={(ev) => update(e.id, { date: ev.target.value })} />
              </Field>
              <Field label="Valor" htmlFor={`sc-a-${e.id}`}>
                <MoneyInput id={`sc-a-${e.id}`} value={e.amountCents} onChange={(v) => update(e.id, { amountCents: v })} />
              </Field>
              <div className="flex items-end gap-2 pb-2">
                <Switch id={`sc-o-${e.id}`} checked={!e.outflow} onCheckedChange={(v) => update(e.id, { outflow: !v })} />
                <Label htmlFor={`sc-o-${e.id}`}>{e.outflow ? "Saída" : "Entrada"}</Label>
              </div>
            </div>
            <Button variant="ghost" size="icon" onClick={() => setEvents((l) => l.filter((x) => x.id !== e.id))} aria-label="Remover evento">
              <Trash2 aria-hidden />
            </Button>
          </div>
        ))}
        <Button variant="outline" onClick={() => setEvents((l) => [...l, { id: Date.now(), date: todayIso(), amountCents: null, description: "", outflow: true }])}>
          <Plus aria-hidden /> Adicionar evento
        </Button>
        <div className="flex items-center gap-2">
          <Switch id="sc-cons" checked={conservative} onCheckedChange={setConservative} />
          <Label htmlFor="sc-cons">Excluir entradas incertas</Label>
        </div>
        <Button onClick={() => void run()} disabled={busy}>
          {busy && <Loader2 className="animate-spin" aria-hidden />} Simular
        </Button>
      </Card>

      <Card className="gap-3 p-4" aria-live="polite">
        <p className="font-medium">Resultado (12 meses)</p>
        {error && <p className="text-sm text-danger">{error}</p>}
        {!result ? (
          <p className="text-sm text-muted-foreground">Monte o cenário e clique em simular. Seus dados reais não mudam.</p>
        ) : (
          <dl className="space-y-3 text-sm">
            <Compare label="Caixa no fim" base={result.baseline.endBalanceCents} scenario={result.scenario.endBalanceCents} />
            <Compare label="Menor saldo" base={result.baseline.lowestBalanceCents} scenario={result.scenario.lowestBalanceCents} />
            <div className="grid grid-cols-3 gap-2">
              <dt className="text-muted-foreground">Primeira data negativa</dt>
              <dd>{result.baseline.firstNegativeDate ? formatDate(result.baseline.firstNegativeDate, "medium") : "—"}</dd>
              <dd className={result.scenario.firstNegativeDate ? "text-danger" : undefined}>{result.scenario.firstNegativeDate ? formatDate(result.scenario.firstNegativeDate, "medium") : "—"}</dd>
            </div>
            <p className="border-t pt-3">
              Diferença no fim do período: <Money cents={result.differenceCents} tone="signed" className="font-semibold" />
            </p>
          </dl>
        )}
      </Card>
    </div>
  );
}

function Compare({ label, base, scenario }: { label: string; base: number; scenario: number }) {
  return (
    <div className="grid grid-cols-3 gap-2">
      <dt className="text-muted-foreground">{label}</dt>
      <dd>
        <span className="block text-[11px] text-muted-foreground">base</span>
        <Money cents={base} />
      </dd>
      <dd>
        <span className="block text-[11px] text-muted-foreground">cenário</span>
        <Money cents={scenario} tone={scenario < 0 ? "signed" : "plain"} />
      </dd>
    </div>
  );
}
