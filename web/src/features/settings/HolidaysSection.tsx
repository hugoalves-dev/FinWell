import { Plus, Trash2 } from "lucide-react";
import { useState } from "react";
import { Field } from "@/components/form-fields";
import { LoadingBlock } from "@/components/page";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { api } from "@/lib/api";
import { formatDate } from "@/lib/dates";
import { useFinanceMutation, useHolidays } from "@/lib/queries";
import { Toggle } from "./CategoriesSection";

/** National holidays are built in; state and municipal ones are added here. Banking and labor calendars differ. */
export function HolidaysSection() {
  const [year, setYear] = useState(new Date().getFullYear());
  const holidays = useHolidays(year);
  const [date, setDate] = useState("");
  const [name, setName] = useState("");
  const [banking, setBanking] = useState(true);
  const [labor, setLabor] = useState(true);
  const add = useFinanceMutation((_: void) => api.post("/holidays", { date, name, appliesToBanking: banking, appliesToLabor: labor }), {
    success: "Feriado adicionado. Novas previsões usarão o calendário atualizado.",
    onSuccess: () => {
      setDate("");
      setName("");
    },
  });
  const remove = useFinanceMutation((id: string) => api.delete(`/holidays/${id}`), { success: "Feriado removido." });

  return (
    <div className="grid gap-6 lg:grid-cols-[1fr_320px]">
      <div className="space-y-3">
        <div className="flex items-center gap-2">
          <Button variant="outline" size="sm" onClick={() => setYear((y) => y - 1)}>
            {year - 1}
          </Button>
          <span className="font-semibold">{year}</span>
          <Button variant="outline" size="sm" onClick={() => setYear((y) => y + 1)}>
            {year + 1}
          </Button>
        </div>
        {holidays.isPending ? (
          <LoadingBlock rows={4} />
        ) : (
          <Card className="divide-y gap-0 p-0">
            {(holidays.data ?? []).map((h) => (
              <div key={`${h.date}-${h.name}`} className="flex items-center gap-3 px-4 py-2 text-sm">
                <span className="w-24 shrink-0">{formatDate(h.date, "medium")}</span>
                <span className="flex-1">{h.name}</span>
                <span className="flex gap-1">
                  {h.appliesToBanking && <Badge variant="outline">bancário</Badge>}
                  {h.appliesToLabor && <Badge variant="outline">trabalhista</Badge>}
                </span>
                {!h.national && h.id && (
                  <Button variant="ghost" size="icon" onClick={() => remove.mutate(h.id!)} aria-label={`Remover ${h.name}`}>
                    <Trash2 aria-hidden />
                  </Button>
                )}
              </div>
            ))}
          </Card>
        )}
      </div>
      <Card className="h-fit gap-4 p-4">
        <p className="font-medium">Feriado estadual/municipal</p>
        <Field label="Data" htmlFor="hd-date">
          <Input id="hd-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
        </Field>
        <Field label="Nome" htmlFor="hd-name">
          <Input id="hd-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} />
        </Field>
        <Toggle id="hd-bank" label="Vale para bancos" checked={banking} onChange={setBanking} />
        <Toggle id="hd-labor" label="Vale para salário (trabalhista)" checked={labor} onChange={setLabor} />
        <Button disabled={!date || !name.trim() || add.isPending} onClick={() => add.mutate()}>
          <Plus aria-hidden /> Adicionar
        </Button>
      </Card>
    </div>
  );
}
