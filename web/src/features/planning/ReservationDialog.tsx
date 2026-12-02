import { useState } from "react";
import { Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectGroup, SelectItem, SelectLabel, SelectTrigger, SelectValue } from "@/components/ui/select";
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group";
import { api } from "@/lib/api";
import { useCategories, useFinanceMutation, useFreeCash, useGoals, useReservations } from "@/lib/queries";

type Target = { kind: "Category" | "Goal" | "Statement"; targetId: string };
const encode = (t: Target) => `${t.kind}:${t.targetId}`;
const decode = (v: string | undefined): Target | undefined => {
  if (!v) return undefined;
  const [kind, targetId] = v.split(":");
  return kind && targetId ? { kind: kind as Target["kind"], targetId } : undefined;
};

/** Allocate free cash to a reserve, release it, or move between reserves atomically (never counted twice). */
export function ReservationDialog({ open, onOpenChange, initialCategoryId }: { open: boolean; onOpenChange: (o: boolean) => void; initialCategoryId?: string }) {
  const [mode, setMode] = useState<"allocate" | "move" | "release">("allocate");
  const [target, setTarget] = useState<string>();
  const [source, setSource] = useState<string>();
  const [amount, setAmount] = useState<number | null>(null);
  const categories = useCategories();
  const goals = useGoals();
  const reservations = useReservations();
  const free = useFreeCash();

  const [lastOpen, setLastOpen] = useState(open);
  if (open !== lastOpen) {
    setLastOpen(open);
    if (open && initialCategoryId) setTarget(encode({ kind: "Category", targetId: initialCategoryId }));
  }

  const save = useFinanceMutation(
    (_: void, key) => {
      const t = decode(target);
      if (mode === "move") return api.post("/reservations/move", { from: decode(source), to: t, amountCents: amount }, { idempotencyKey: key });
      return api.post(`/reservations/${mode}`, { ...t, amountCents: amount }, { idempotencyKey: key });
    },
    { success: "Reserva atualizada. Saldos bancários não mudam.", onSuccess: () => onOpenChange(false) },
  );

  const buckets = reservations.data?.buckets ?? [];
  const sourceBalance = buckets.find((b) => encode(b) === source)?.balanceCents;
  const targetBalance = buckets.find((b) => encode(b) === target)?.balanceCents ?? 0;
  const after = mode === "allocate" ? (free.data?.freeCashAfterReservationsCents ?? 0) - (amount ?? 0) : null;

  const options = (
    <>
      <SelectGroup>
        <SelectLabel>Categorias</SelectLabel>
        {(categories.data ?? []).filter((c) => c.kind === "Expense" && !c.archived).map((c) => (
          <SelectItem key={c.id} value={encode({ kind: "Category", targetId: c.id })}>
            {c.name}
          </SelectItem>
        ))}
      </SelectGroup>
      {(goals.data ?? []).length > 0 && (
        <SelectGroup>
          <SelectLabel>Metas</SelectLabel>
          {goals.data!.map((g) => (
            <SelectItem key={g.id} value={encode({ kind: "Goal", targetId: g.id })}>
              {g.name}
            </SelectItem>
          ))}
        </SelectGroup>
      )}
      {buckets.filter((b) => b.kind === "Statement").length > 0 && (
        <SelectGroup>
          <SelectLabel>Faturas</SelectLabel>
          {buckets.filter((b) => b.kind === "Statement").map((b) => (
            <SelectItem key={b.id} value={encode(b)}>
              {b.name}
            </SelectItem>
          ))}
        </SelectGroup>
      )}
    </>
  );

  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Reservas" description="Reservar separa caixa real para um destino; não é gasto e não altera o banco.">
      <div className="space-y-4">
        <ToggleGroup type="single" variant="outline" value={mode} onValueChange={(v) => v && setMode(v as typeof mode)} className="grid w-full grid-cols-3">
          <ToggleGroupItem value="allocate">Reservar</ToggleGroupItem>
          <ToggleGroupItem value="move">Mover</ToggleGroupItem>
          <ToggleGroupItem value="release">Liberar</ToggleGroupItem>
        </ToggleGroup>
        {mode === "move" && (
          <Field label="De" htmlFor="rv-source" hint={sourceBalance != null ? <>Saldo: <Money cents={sourceBalance} /></> : undefined}>
            <Select value={source} onValueChange={setSource}>
              <SelectTrigger id="rv-source" className="w-full">
                <SelectValue placeholder="Reserva de origem" />
              </SelectTrigger>
              <SelectContent>
                {buckets.filter((b) => b.balanceCents > 0).map((b) => (
                  <SelectItem key={b.id} value={encode(b)}>
                    {b.name} · saldo {(b.balanceCents / 100).toLocaleString("pt-BR", { style: "currency", currency: "BRL" })}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
        )}
        <Field label={mode === "move" ? "Para" : "Destino"} htmlFor="rv-target" hint={<>Reservado hoje: <Money cents={targetBalance} /></>}>
          <Select value={target} onValueChange={setTarget}>
            <SelectTrigger id="rv-target" className="w-full">
              <SelectValue placeholder="Escolha" />
            </SelectTrigger>
            <SelectContent>{options}</SelectContent>
          </Select>
        </Field>
        <Field label="Valor" htmlFor="rv-amount">
          <MoneyInput id="rv-amount" value={amount} onChange={setAmount} />
        </Field>
        {after !== null && amount != null && (
          <p className={after < 0 ? "text-sm text-danger" : "text-sm text-muted-foreground"}>
            {after < 0 ? "Reserva acima do caixa real — " : "Caixa livre após reservar: "}
            <Money cents={after} />
          </p>
        )}
        <Button className="w-full" disabled={!target || !amount || (mode === "move" && !source) || save.isPending} onClick={() => save.mutate()}>
          Confirmar
        </Button>
      </div>
    </ResponsiveDialog>
  );
}
