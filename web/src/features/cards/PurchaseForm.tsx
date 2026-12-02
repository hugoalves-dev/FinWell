import { AlertTriangle, CalendarClock, Loader2 } from "lucide-react";
import { useEffect, useMemo, useState } from "react";
import { AccountSelect, CategorySelect, Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Switch } from "@/components/ui/switch";
import { api } from "@/lib/api";
import { addMonths, formatDate, formatMonth, todayIso } from "@/lib/dates";
import { useAccounts, useCards, useCategories, useFinanceMutation } from "@/lib/queries";
import type { Purchase, PurchasePreview } from "@/lib/types";

interface PurchaseFormProps {
  cardId?: string;
  onDone: () => void;
}

/** Card purchase with a live preview of every statement before confirming (spec §4.4). */
export function PurchaseForm({ cardId: initialCard, onDone }: PurchaseFormProps) {
  const cards = useCards();
  const categories = useCategories();
  const accounts = useAccounts();
  const [cardAccount, setCardAccount] = useState<string | undefined>();
  const cardId = initialCard ?? cards.data?.find((c) => c.accountId === cardAccount)?.id;
  const [total, setTotal] = useState<number | null>(null);
  const [count, setCount] = useState(1);
  const [date, setDate] = useState(todayIso());
  const [description, setDescription] = useState("");
  const [categoryId, setCategoryId] = useState<string>();
  const [firstMonth, setFirstMonth] = useState<string | undefined>();
  const [competence, setCompetence] = useState<"Purchase" | "Installment">("Purchase");
  const [planned, setPlanned] = useState(false);
  const [preview, setPreview] = useState<PurchasePreview | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const request = useMemo(
    () =>
      cardId && total && total > 0 && categoryId && count >= 1
        ? { purchasedOn: date, totalCents: total, installmentCount: count, description: description || "Compra", categoryId, firstStatementMonth: firstMonth, budgetCompetence: competence, planned }
        : null,
    [cardId, total, count, date, description, categoryId, firstMonth, competence, planned],
  );

  useEffect(() => {
    if (!request || !cardId) {
      setPreview(null);
      return;
    }
    const handle = setTimeout(() => {
      setLoading(true);
      api
        .post<PurchasePreview>(`/cards/${cardId}/purchases/preview`, request)
        .then((p) => {
          setPreview(p);
          setPreviewError(null);
        })
        .catch((e: Error) => setPreviewError(e.message))
        .finally(() => setLoading(false));
    }, 250);
    return () => clearTimeout(handle);
  }, [request, cardId]);

  const save = useFinanceMutation(
    (_: void, key) => api.post<Purchase>(`/cards/${cardId}/purchases`, request, { idempotencyKey: key }),
    { success: (p) => (p.status === "Planned" ? "Compra planejada salva (não afeta a dívida)." : `Compra registrada em ${p.installmentCount}x.`), onSuccess: onDone },
  );

  const suggested = preview?.suggestedFirstStatementMonth;
  return (
    <form
      className="space-y-4"
      onSubmit={(e) => {
        e.preventDefault();
        if (request) save.mutate();
      }}
    >
      {!initialCard && (
        <Field label="Cartão" htmlFor="pf-card">
          <AccountSelect id="pf-card" accounts={accounts.data} value={cardAccount} onChange={setCardAccount} filter={(a) => a.kind === "CreditCard"} placeholder="Escolha o cartão" />
        </Field>
      )}
      <div className="grid grid-cols-2 gap-3">
        <Field label="Valor total" htmlFor="pf-total">
          <MoneyInput id="pf-total" value={total} onChange={setTotal} autoFocus />
        </Field>
        <Field label="Parcelas" htmlFor="pf-count">
          <Input id="pf-count" type="number" inputMode="numeric" min={1} max={72} value={count} onChange={(e) => setCount(Math.max(1, Math.min(72, Number(e.target.value) || 1)))} />
        </Field>
      </div>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Data da compra" htmlFor="pf-date">
          <Input id="pf-date" type="date" value={date} onChange={(e) => setDate(e.target.value)} />
        </Field>
        <Field label="Categoria" htmlFor="pf-cat">
          <CategorySelect id="pf-cat" categories={categories.data} value={categoryId} onChange={setCategoryId} kind="Expense" />
        </Field>
      </div>
      <Field label="Descrição" htmlFor="pf-desc">
        <Input id="pf-desc" value={description} onChange={(e) => setDescription(e.target.value)} placeholder="Ex.: Notebook" maxLength={200} />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Primeira fatura" htmlFor="pf-first" hint={preview?.purchaseOnClosingDay ? "Compra no dia do fechamento: confira com o emissor." : undefined}>
          <Select value={firstMonth ?? suggested ?? ""} onValueChange={(v) => setFirstMonth(v === suggested ? undefined : v)} disabled={!suggested}>
            <SelectTrigger id="pf-first" className="w-full">
              <SelectValue placeholder="Automática" />
            </SelectTrigger>
            <SelectContent>
              {suggested &&
                [-1, 0, 1, 2].map((d) => {
                  const m = addMonths(suggested, d);
                  return (
                    <SelectItem key={m} value={m}>
                      {formatMonth(m)}
                      {d === 0 ? " (regra do cartão)" : ""}
                    </SelectItem>
                  );
                })}
            </SelectContent>
          </Select>
        </Field>
        <Field label="Orçamento conta" htmlFor="pf-comp">
          <Select value={competence} onValueChange={(v) => setCompetence(v as "Purchase" | "Installment")}>
            <SelectTrigger id="pf-comp" className="w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="Purchase">Valor total no mês da compra</SelectItem>
              <SelectItem value="Installment">Cada parcela no mês da fatura</SelectItem>
            </SelectContent>
          </Select>
        </Field>
      </div>
      <div className="flex items-center justify-between rounded-lg border p-3">
        <div>
          <Label htmlFor="pf-planned">Ainda não comprei</Label>
          <p className="text-xs text-muted-foreground">Fica como intenção: não entra na dívida nem no limite até confirmar.</p>
        </div>
        <Switch id="pf-planned" checked={planned} onCheckedChange={setPlanned} />
      </div>

      <div className="rounded-xl border bg-muted/40 p-3" aria-live="polite">
        <div className="mb-2 flex items-center gap-2 text-sm font-medium">
          <CalendarClock className="size-4" aria-hidden /> Prévia das faturas
          {loading && <Loader2 className="size-4 animate-spin text-muted-foreground" aria-label="Calculando" />}
        </div>
        {previewError && <p className="text-sm text-danger">{previewError}</p>}
        {!preview && !previewError && <p className="text-sm text-muted-foreground">Preencha cartão, valor e categoria para ver cada parcela.</p>}
        {preview && (
          <>
            <ul className="max-h-48 divide-y overflow-y-auto text-sm">
              {preview.installments.map((i) => (
                <li key={i.number} className="flex items-center justify-between py-1.5">
                  <span>
                    {i.number}/{preview.installments.length} · {formatMonth(i.statementMonth, "short")}
                    <span className="text-muted-foreground"> · vence {formatDate(i.dueDate)}</span>
                  </span>
                  <Money cents={i.amountCents} />
                </li>
              ))}
            </ul>
            <dl className="mt-3 grid grid-cols-3 gap-2 border-t pt-3 text-xs">
              <div>
                <dt className="text-muted-foreground">Dívida</dt>
                <dd className="font-medium">
                  {planned ? <span className="text-muted-foreground">sem mudança</span> : <Money cents={preview.debtAfterCents} />}
                </dd>
              </div>
              <div>
                <dt className="text-muted-foreground">Limite estimado</dt>
                <dd className="font-medium">{planned ? <span className="text-muted-foreground">sem mudança</span> : <Money cents={preview.availableLimitAfterCents} />}</dd>
              </div>
              <div>
                <dt className="text-muted-foreground">Caixa</dt>
                <dd className="font-medium">sem mudança</dd>
              </div>
            </dl>
            {preview.exceedsLimit && !planned && (
              <p className="mt-2 flex items-center gap-1.5 text-xs text-warning">
                <AlertTriangle className="size-3.5" aria-hidden /> Ultrapassa o limite informado do cartão.
              </p>
            )}
          </>
        )}
      </div>

      <Button type="submit" className="w-full" disabled={!request || save.isPending}>
        {save.isPending && <Loader2 className="animate-spin" aria-hidden />}
        {planned ? "Salvar compra planejada" : "Confirmar compra"}
      </Button>
    </form>
  );
}
