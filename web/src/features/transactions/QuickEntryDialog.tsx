import { Loader2 } from "lucide-react";
import { useState } from "react";
import { AccountSelect, CategorySelect, Field, MoneyInput } from "@/components/form-fields";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group";
import { PurchaseForm } from "@/features/cards/PurchaseForm";
import { api } from "@/lib/api";
import { todayIso } from "@/lib/dates";
import { useAccounts, useCategories, useFinanceMutation } from "@/lib/queries";

type EntryKind = "Expense" | "Income" | "Transfer" | "Card";

/** Fast entry for any movement. Card purchases show statement preview before confirming. */
export function QuickEntryDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (o: boolean) => void }) {
  const [kind, setKind] = useState<EntryKind>("Expense");
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Nova movimentação" description="Valores reais. Previsões ficam em Planejamento.">
      <ToggleGroup
        type="single"
        variant="outline"
        value={kind}
        onValueChange={(v) => v && setKind(v as EntryKind)}
        className="mb-4 grid w-full grid-cols-4"
        aria-label="Tipo de movimentação"
      >
        <ToggleGroupItem value="Expense">Despesa</ToggleGroupItem>
        <ToggleGroupItem value="Income">Receita</ToggleGroupItem>
        <ToggleGroupItem value="Transfer">Transferir</ToggleGroupItem>
        <ToggleGroupItem value="Card">Cartão</ToggleGroupItem>
      </ToggleGroup>
      {kind === "Card" ? (
        <PurchaseForm onDone={() => onOpenChange(false)} />
      ) : kind === "Transfer" ? (
        <TransferForm onDone={() => onOpenChange(false)} />
      ) : (
        <CashForm kind={kind} onDone={() => onOpenChange(false)} />
      )}
    </ResponsiveDialog>
  );
}

function CashForm({ kind, onDone }: { kind: "Expense" | "Income"; onDone: () => void }) {
  const accounts = useAccounts();
  const categories = useCategories();
  const [accountId, setAccountId] = useState<string>();
  const [amount, setAmount] = useState<number | null>(null);
  const [date, setDate] = useState(todayIso());
  const [description, setDescription] = useState("");
  const [categoryId, setCategoryId] = useState<string>();
  const [touched, setTouched] = useState(false);
  const valid = accountId && amount && amount > 0 && description.trim();

  const save = useFinanceMutation(
    (_: void, key) =>
      api.post("/transactions", { kind, accountId, amountCents: amount, occurredOn: date, description: description.trim(), categoryId }, { idempotencyKey: key }),
    { success: kind === "Expense" ? "Despesa registrada." : "Receita registrada.", onSuccess: onDone },
  );

  return (
    <form
      className="space-y-4"
      onSubmit={(e) => {
        e.preventDefault();
        setTouched(true);
        if (valid) save.mutate();
      }}
    >
      <Field label="Valor" htmlFor="qe-amount" error={touched && !amount ? "Informe um valor maior que zero." : undefined}>
        <MoneyInput id="qe-amount" value={amount} onChange={setAmount} autoFocus invalid={touched && !amount} />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Conta" htmlFor="qe-account" error={touched && !accountId ? "Escolha a conta." : undefined}>
          <AccountSelect id="qe-account" accounts={accounts.data} value={accountId} onChange={setAccountId} filter={(a) => ["Checking", "Savings", "Wallet", "Benefit"].includes(a.kind)} />
        </Field>
        <Field label="Data" htmlFor="qe-date">
          <Input id="qe-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
        </Field>
      </div>
      <Field label="Descrição" htmlFor="qe-desc" error={touched && !description.trim() ? "Descreva a movimentação." : undefined}>
        <Input id="qe-desc" value={description} onChange={(e) => setDescription(e.target.value)} maxLength={200} placeholder={kind === "Expense" ? "Ex.: Mercado" : "Ex.: Salário"} />
      </Field>
      <Field label="Categoria" htmlFor="qe-cat">
        <CategorySelect id="qe-cat" categories={categories.data} value={categoryId} onChange={setCategoryId} kind={kind} />
      </Field>
      <Button type="submit" className="w-full" disabled={save.isPending}>
        {save.isPending && <Loader2 className="animate-spin" aria-hidden />}
        Salvar {kind === "Expense" ? "despesa" : "receita"}
      </Button>
    </form>
  );
}

function TransferForm({ onDone }: { onDone: () => void }) {
  const accounts = useAccounts();
  const [from, setFrom] = useState<string>();
  const [to, setTo] = useState<string>();
  const [amount, setAmount] = useState<number | null>(null);
  const [date, setDate] = useState(todayIso());
  const valid = from && to && from !== to && amount && amount > 0;
  const save = useFinanceMutation(
    (_: void, key) => api.post("/transfers", { fromAccountId: from, toAccountId: to, amountCents: amount, date }, { idempotencyKey: key }),
    { success: "Transferência registrada. Não altera receitas nem despesas.", onSuccess: onDone },
  );
  const cash = (kind: string) => ["Checking", "Savings", "Wallet", "Benefit"].includes(kind);
  return (
    <form
      className="space-y-4"
      onSubmit={(e) => {
        e.preventDefault();
        if (valid) save.mutate();
      }}
    >
      <Field label="Valor" htmlFor="tr-amount">
        <MoneyInput id="tr-amount" value={amount} onChange={setAmount} autoFocus />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="De" htmlFor="tr-from">
          <AccountSelect id="tr-from" accounts={accounts.data} value={from} onChange={setFrom} filter={(a) => cash(a.kind)} />
        </Field>
        <Field label="Para" htmlFor="tr-to" error={from && from === to ? "Escolha outra conta." : undefined}>
          <AccountSelect id="tr-to" accounts={accounts.data} value={to} onChange={setTo} filter={(a) => a.kind !== "CreditCard"} />
        </Field>
      </div>
      <Field label="Data" htmlFor="tr-date">
        <Input id="tr-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
      </Field>
      <p className="text-xs text-muted-foreground">Para pagar fatura de cartão, use a tela da fatura: o pagamento reduz a dívida sem contar como novo gasto.</p>
      <Button type="submit" className="w-full" disabled={!valid || save.isPending}>
        {save.isPending && <Loader2 className="animate-spin" aria-hidden />}
        Transferir
      </Button>
    </form>
  );
}
