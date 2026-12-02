import { Pencil, Plus } from "lucide-react";
import { useState } from "react";
import { Field } from "@/components/form-fields";
import { LoadingBlock } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Switch } from "@/components/ui/switch";
import { api } from "@/lib/api";
import { useCategories, useFinanceMutation } from "@/lib/queries";
import type { Category, CategoryPolicy } from "@/lib/types";

const policies: Record<CategoryPolicy, { label: string; help: string }> = {
  Tracking: { label: "Acompanhar", help: "Registra gastos, sem limite nem reserva." },
  MonthlyCap: { label: "Limite mensal", help: "Teto de consumo que reinicia no mês seguinte." },
  Envelope: { label: "Envelope", help: "Reserva dinheiro real; gastos à vista consomem a reserva." },
  SinkingFund: { label: "Fundo de despesa futura", help: "Acumula para uma despesa futura com aportes." },
  BillCoverage: { label: "Cobertura de fatura", help: "Reserva para pagar fatura; consumida no pagamento." },
};

export function CategoriesSection() {
  const categories = useCategories();
  const [editing, setEditing] = useState<Category | "new" | null>(null);
  if (categories.isPending) return <LoadingBlock rows={4} />;
  return (
    <div className="space-y-3">
      <div className="flex justify-end">
        <Button onClick={() => setEditing("new")}>
          <Plus aria-hidden /> Nova categoria
        </Button>
      </div>
      <Card className="divide-y gap-0 p-0">
        {(categories.data ?? []).map((c) => (
          <div key={c.id} className="flex items-center gap-3 px-4 py-3">
            <div className="min-w-0 flex-1">
              <p className="font-medium">{c.name}</p>
              <p className="text-xs text-muted-foreground">
                {c.kind === "Expense" ? "Despesa" : "Receita"} · {policies[c.policy].label}
                {c.rollover && " · carrega saldo"}
                {c.moveToBillCoverage && " · move reserva para fatura"}
              </p>
            </div>
            {c.archived && <Badge variant="outline">Arquivada</Badge>}
            <Button variant="ghost" size="icon" onClick={() => setEditing(c)} aria-label={`Editar ${c.name}`}>
              <Pencil aria-hidden />
            </Button>
          </div>
        ))}
      </Card>
      <CategoryDialog category={editing} onClose={() => setEditing(null)} />
    </div>
  );
}

function CategoryDialog({ category, onClose }: { category: Category | "new" | null; onClose: () => void }) {
  const existing = category && category !== "new" ? category : null;
  return (
    <ResponsiveDialog open={category !== null} onOpenChange={(o) => !o && onClose()} title={existing ? `Editar ${existing.name}` : "Nova categoria"}>
      {category !== null && <CategoryForm key={existing?.id ?? "new"} existing={existing} onDone={onClose} />}
    </ResponsiveDialog>
  );
}

function CategoryForm({ existing, onDone }: { existing: Category | null; onDone: () => void }) {
  const [name, setName] = useState(existing?.name ?? "");
  const [kind, setKind] = useState<"Income" | "Expense">(existing?.kind ?? "Expense");
  const [policy, setPolicy] = useState<CategoryPolicy>(existing?.policy ?? "Tracking");
  const [rollover, setRollover] = useState(existing?.rollover ?? false);
  const [negative, setNegative] = useState(existing?.allowNegativeRollover ?? false);
  const [moveToBill, setMoveToBill] = useState(existing?.moveToBillCoverage ?? false);
  const [archived, setArchived] = useState(existing?.archived ?? false);
  const body = { name, kind, policy: kind === "Income" ? "Tracking" : policy, rollover, allowNegativeRollover: negative, moveToBillCoverage: moveToBill, archived };
  const save = useFinanceMutation((_: void) => (existing ? api.put(`/categories/${existing.id}`, body) : api.post("/categories", body)), { success: "Categoria salva.", onSuccess: onDone });
  return (
    <div className="space-y-4">
      <Field label="Nome" htmlFor="cat-name">
        <Input id="cat-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} />
      </Field>
      {!existing && (
        <Field label="Tipo" htmlFor="cat-kind">
          <Select value={kind} onValueChange={(v) => setKind(v as typeof kind)}>
            <SelectTrigger id="cat-kind" className="w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="Expense">Despesa</SelectItem>
              <SelectItem value="Income">Receita</SelectItem>
            </SelectContent>
          </Select>
        </Field>
      )}
      {kind === "Expense" && (
        <>
          <Field label="Política" htmlFor="cat-policy" hint={policies[policy].help}>
            <Select value={policy} onValueChange={(v) => setPolicy(v as CategoryPolicy)}>
              <SelectTrigger id="cat-policy" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Object.entries(policies).map(([k, p]) => (
                  <SelectItem key={k} value={k}>
                    {p.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
          <Toggle id="cat-roll" label="Carregar saldo positivo para o mês seguinte" checked={rollover} onChange={setRollover} />
          {rollover && <Toggle id="cat-neg" label="Carregar também o déficit" checked={negative} onChange={setNegative} />}
          <Toggle id="cat-bill" label="Compras no cartão movem a reserva para a fatura" checked={moveToBill} onChange={setMoveToBill} />
        </>
      )}
      {existing && <Toggle id="cat-arch" label="Arquivada (some dos seletores, mantém histórico)" checked={archived} onChange={setArchived} />}
      <Button className="w-full" disabled={!name.trim() || save.isPending} onClick={() => save.mutate()}>
        Salvar
      </Button>
    </div>
  );
}

export function Toggle({ id, label, checked, onChange }: { id: string; label: string; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <div className="flex items-center justify-between gap-3">
      <Label htmlFor={id} className="font-normal">
        {label}
      </Label>
      <Switch id={id} checked={checked} onCheckedChange={onChange} />
    </div>
  );
}
