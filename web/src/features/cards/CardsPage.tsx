import { CreditCard, Loader2, Plus } from "lucide-react";
import { motion } from "motion/react";
import { useState } from "react";
import { Link } from "react-router";
import { Field, MoneyInput } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { ResponsiveDialog } from "@/components/responsive-dialog";
import { SettlementBadge } from "@/components/status";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { api } from "@/lib/api";
import { formatDate, formatMonth } from "@/lib/dates";
import { useCards, useFinanceMutation } from "@/lib/queries";
import { CardVisual } from "./CardVisual";
import { PurchaseForm } from "./PurchaseForm";

export default function CardsPage() {
  const cards = useCards();
  const [creating, setCreating] = useState(false);
  const [buying, setBuying] = useState(false);

  return (
    <>
      <PageHeader
        title="Cartões"
        description="Compras parceladas viram dívida integral na hora; cada parcela cai na sua fatura."
        actions={
          <>
            <Button variant="outline" onClick={() => setCreating(true)}>
              <Plus aria-hidden /> Novo cartão
            </Button>
            {cards.data && cards.data.length > 0 && (
              <Button onClick={() => setBuying(true)}>
                <CreditCard aria-hidden /> Nova compra
              </Button>
            )}
          </>
        }
      />
      {cards.isPending ? (
        <LoadingBlock rows={3} />
      ) : cards.isError ? (
        <ErrorState error={cards.error} onRetry={() => void cards.refetch()} />
      ) : cards.data.length === 0 ? (
        <EmptyState icon={CreditCard} title="Nenhum cartão" description="Informe emissor, limite e os dias de fechamento e vencimento. Não guardamos número completo nem CVV." action={<Button onClick={() => setCreating(true)}>Cadastrar cartão</Button>} />
      ) : (
        <div className="grid gap-6 md:grid-cols-2 xl:grid-cols-3">
          {cards.data.map((card, i) => (
            <motion.div key={card.id} initial={{ opacity: 0, y: 8 }} animate={{ opacity: 1, y: 0 }} transition={{ delay: i * 0.04, duration: 0.2 }}>
              <Link to={`/cartoes/${card.id}`} className="group block rounded-2xl focus-visible:outline-2" aria-label={`Abrir ${card.name}`}>
                <CardVisual card={card} className="transition-transform duration-200 group-hover:-translate-y-0.5" />
              </Link>
              <dl className="mt-3 grid grid-cols-2 gap-2 text-sm">
                <div>
                  <dt className="text-xs text-muted-foreground">Limite disponível (estimado)</dt>
                  <dd>
                    <Money cents={card.availableLimitEstimatedCents} tone={card.availableLimitEstimatedCents < 0 ? "signed" : "plain"} />
                  </dd>
                </div>
                <div>
                  <dt className="text-xs text-muted-foreground">Fatura atual {card.currentStatement && `· ${formatMonth(card.currentStatement.month, "short")}`}</dt>
                  <dd className="flex items-center gap-2">
                    {card.currentStatement ? (
                      <>
                        <Money cents={card.currentStatement.openCents} />
                        <span className="text-xs text-muted-foreground">vence {formatDate(card.currentStatement.dueDate)}</span>
                      </>
                    ) : (
                      <span className="text-muted-foreground">sem lançamentos</span>
                    )}
                  </dd>
                </div>
              </dl>
              {card.overdueCents > 0 && (
                <div className="mt-2">
                  <SettlementBadge value="Unpaid" overdue /> <Money cents={card.overdueCents} className="ml-1 text-sm text-danger" />
                </div>
              )}
            </motion.div>
          ))}
        </div>
      )}
      <CreateCardDialog open={creating} onOpenChange={setCreating} />
      <ResponsiveDialog open={buying} onOpenChange={setBuying} title="Nova compra no cartão" description="Confira cada fatura antes de confirmar.">
        <PurchaseForm onDone={() => setBuying(false)} />
      </ResponsiveDialog>
    </>
  );
}

function CreateCardDialog({ open, onOpenChange }: { open: boolean; onOpenChange: (o: boolean) => void }) {
  const [name, setName] = useState("");
  const [issuer, setIssuer] = useState("");
  const [lastDigits, setLastDigits] = useState("");
  const [limit, setLimit] = useState<number | null>(null);
  const [closingDay, setClosingDay] = useState(3);
  const [dueDay, setDueDay] = useState(10);
  const valid = name.trim() && issuer.trim() && limit !== null && (!lastDigits || /^\d{4}$/.test(lastDigits));
  const save = useFinanceMutation(
    (_: void, key) =>
      api.post("/cards", { name, issuer, lastDigits: lastDigits || undefined, limitCents: limit, closingDay, dueDay, dueShift: "Next" }, { idempotencyKey: key }),
    { success: "Cartão cadastrado.", onSuccess: () => onOpenChange(false) },
  );
  return (
    <ResponsiveDialog open={open} onOpenChange={onOpenChange} title="Novo cartão" description="Somente dados não sensíveis. Vencimentos em fim de semana/feriado vão para o próximo dia útil.">
      <form
        className="space-y-4"
        onSubmit={(e) => {
          e.preventDefault();
          if (valid) save.mutate();
        }}
      >
        <div className="grid grid-cols-2 gap-3">
          <Field label="Apelido" htmlFor="cc-name">
            <Input id="cc-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={120} autoFocus />
          </Field>
          <Field label="Emissor" htmlFor="cc-issuer">
            <Input id="cc-issuer" value={issuer} onChange={(e) => setIssuer(e.target.value)} maxLength={120} />
          </Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Limite" htmlFor="cc-limit">
            <MoneyInput id="cc-limit" value={limit} onChange={setLimit} />
          </Field>
          <Field label="4 últimos dígitos (opcional)" htmlFor="cc-last" error={lastDigits && !/^\d{4}$/.test(lastDigits) ? "Use 4 dígitos." : undefined}>
            <Input id="cc-last" inputMode="numeric" maxLength={4} value={lastDigits} onChange={(e) => setLastDigits(e.target.value.replace(/\D/g, ""))} />
          </Field>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Dia de fechamento" htmlFor="cc-close">
            <Input id="cc-close" type="number" min={1} max={31} value={closingDay} onChange={(e) => setClosingDay(Number(e.target.value))} />
          </Field>
          <Field label="Dia de vencimento" htmlFor="cc-due">
            <Input id="cc-due" type="number" min={1} max={31} value={dueDay} onChange={(e) => setDueDay(Number(e.target.value))} />
          </Field>
        </div>
        <Button type="submit" className="w-full" disabled={!valid || save.isPending}>
          {save.isPending && <Loader2 className="animate-spin" aria-hidden />} Cadastrar
        </Button>
      </form>
    </ResponsiveDialog>
  );
}
