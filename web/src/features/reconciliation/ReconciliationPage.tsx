import { CheckCheck, FileUp, GitCompareArrows, Link2, Loader2, Plus, X } from "lucide-react";
import { useMemo, useState } from "react";
import { AccountSelect, CategorySelect, Field } from "@/components/form-fields";
import { Money } from "@/components/money";
import { EmptyState, ErrorState, LoadingBlock, PageHeader } from "@/components/page";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/components/ui/tabs";
import { ToggleGroup, ToggleGroupItem } from "@/components/ui/toggle-group";
import { api } from "@/lib/api";
import { formatDate } from "@/lib/dates";
import { useQuery } from "@tanstack/react-query";
import { addMonths, currentMonth, formatMonth } from "@/lib/dates";
import { useAccounts, useCategories, useFinanceMutation, useReconciliation } from "@/lib/queries";
import type { ExternalRecord, ImportPreview, StatementSummary } from "@/lib/types";
import { cn } from "@/lib/utils";

export default function ReconciliationPage() {
  const pending = useReconciliation();
  return (
    <>
      <PageHeader title="Conciliação" description="Importações nunca alteram seus saldos sozinhas: cada registro é vinculado, criado ou ignorado por você." />
      <Tabs defaultValue={(pending.data?.pendingCount ?? 0) > 0 ? "pending" : "import"}>
        <TabsList className="mb-4">
          <TabsTrigger value="pending">
            Pendentes {pending.data && pending.data.pendingCount > 0 && <Badge className="ml-1">{pending.data.pendingCount}</Badge>}
          </TabsTrigger>
          <TabsTrigger value="import">Importar CSV</TabsTrigger>
        </TabsList>
        <TabsContent value="pending">
          {pending.isPending ? (
            <LoadingBlock rows={4} />
          ) : pending.isError ? (
            <ErrorState error={pending.error} onRetry={() => void pending.refetch()} />
          ) : pending.data.items.length === 0 ? (
            <EmptyState icon={GitCompareArrows} title="Tudo conciliado" description="Importe um extrato CSV ou conecte um banco para revisar novos lançamentos." />
          ) : (
            <ReviewList items={pending.data.items} />
          )}
        </TabsContent>
        <TabsContent value="import">
          <ImportPanel />
        </TabsContent>
      </Tabs>
    </>
  );
}

type Decision = {
  action: "Link" | "Create" | "Ignore";
  targetId?: string;
  targetType?: string;
  categoryId?: string;
  statementId?: string;
  transferAccountId?: string;
};

function ReviewList({ items }: { items: ExternalRecord[] }) {
  const categories = useCategories();
  const accounts = useAccounts();
  const statements = useQuery({ queryKey: ["finwell", "statements", "all"], queryFn: () => api.get<StatementSummary[]>("/statements") });
  const cardAccountIds = new Set((accounts.data ?? []).filter((a) => a.kind === "CreditCard").map((a) => a.id));
  const payable = (statements.data ?? []).filter((st) => st.openCents > 0 || st.cycleState === "Closed");
  const [decisions, setDecisions] = useState<Record<string, Decision>>(() =>
    Object.fromEntries(
      items.map((r) => {
        const best = r.suggestions[0];
        return [r.id, best && best.score >= 0.7 ? { action: "Link", targetId: best.targetId, targetType: best.type } : { action: "Create" }];
      }),
    ),
  );
  const summary = useMemo(() => {
    const values = Object.values(decisions);
    return { link: values.filter((d) => d.action === "Link").length, create: values.filter((d) => d.action === "Create").length, ignore: values.filter((d) => d.action === "Ignore").length };
  }, [decisions]);
  const approve = useFinanceMutation(
    (_: void, key) =>
      api.post(
        "/reconciliation/approve",
        { items: items.map((r) => ({ recordId: r.id, ...decisions[r.id] })) },
        { idempotencyKey: key },
      ),
    { success: "Conciliação aplicada." },
  );
  const set = (id: string, d: Decision) => setDecisions((all) => ({ ...all, [id]: d }));

  return (
    <div className="space-y-3">
      {items.map((r) => {
        const d = decisions[r.id] ?? { action: "Create" };
        return (
          <Card key={r.id} className="gap-3 p-4">
            <div className="flex flex-wrap items-start gap-3">
              <div className="min-w-0 flex-1">
                <p className="break-words text-sm font-medium">{r.description}</p>
                <p className="text-xs text-muted-foreground">
                  {formatDate(r.postedOn, "medium")} · {r.accountName} · {r.source === "csv" ? "arquivo" : r.source}
                  {r.installmentNumber && r.installmentCount && ` · parcela ${r.installmentNumber}/${r.installmentCount}`}
                </p>
              </div>
              <Money cents={r.amountCents} tone="signed" className="font-medium" />
            </div>
            <ToggleGroup type="single" variant="outline" size="sm" value={d.action} onValueChange={(v) => v && set(r.id, { ...d, action: v as Decision["action"] })} className="justify-start">
              <ToggleGroupItem value="Link" disabled={r.suggestions.length === 0}>
                <Link2 aria-hidden /> Vincular
              </ToggleGroupItem>
              <ToggleGroupItem value="Create">
                <Plus aria-hidden /> Criar
              </ToggleGroupItem>
              <ToggleGroupItem value="Ignore">
                <X aria-hidden /> Ignorar
              </ToggleGroupItem>
            </ToggleGroup>
            {d.action === "Link" && (
              <div className="space-y-1" role="radiogroup" aria-label="Sugestões de vínculo">
                {r.suggestions.map((s) => (
                  <label key={s.targetId} className={cn("flex cursor-pointer items-center gap-3 rounded-lg border p-2 text-sm", d.targetId === s.targetId && "border-primary bg-accent")}>
                    <input type="radio" name={`s-${r.id}`} checked={d.targetId === s.targetId} onChange={() => set(r.id, { action: "Link", targetId: s.targetId, targetType: s.type })} />
                    <span className="min-w-0 flex-1 truncate">
                      {s.description} <span className="text-xs text-muted-foreground">· {formatDate(s.date)} · {({ Transaction: "lançamento", Occurrence: "previsto", Installment: "parcela" } as const)[s.type]}</span>
                    </span>
                    <Money cents={s.amountCents} />
                    <Badge variant="outline" className="text-[10px]">{Math.round(s.score * 100)}%</Badge>
                  </label>
                ))}
                <p className="text-[11px] text-muted-foreground">Sugestões são heurísticas, não provas. Confira antes de aprovar.</p>
              </div>
            )}
            {d.action === "Create" && (
              <div className="flex flex-wrap gap-2">
                {!d.statementId && !d.transferAccountId && (
                  <div className="w-64">
                    <CategorySelect categories={categories.data} value={d.categoryId} onChange={(id) => set(r.id, { ...d, categoryId: id })} kind={r.amountCents >= 0 ? "Income" : "Expense"} />
                  </div>
                )}
                {!cardAccountIds.has(r.accountId) && (
                  <Select
                    value={d.statementId ? `st:${d.statementId}` : d.transferAccountId ? `tr:${d.transferAccountId}` : "plain"}
                    onValueChange={(v) =>
                      set(r.id, {
                        ...d,
                        statementId: v.startsWith("st:") ? v.slice(3) : undefined,
                        transferAccountId: v.startsWith("tr:") ? v.slice(3) : undefined,
                      })
                    }
                  >
                    <SelectTrigger className="w-72" aria-label="Tipo do lançamento">
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      <SelectItem value="plain">{r.amountCents < 0 ? "Despesa comum" : "Receita comum"}</SelectItem>
                      {r.amountCents < 0 &&
                        payable.map((st) => (
                          <SelectItem key={st.id} value={`st:${st.id}`}>
                            Pagamento da fatura {formatMonth(st.month, "short")}
                          </SelectItem>
                        ))}
                      {(accounts.data ?? [])
                        .filter((a) => a.id !== r.accountId && a.kind !== "CreditCard" && !a.archived)
                        .map((a) => (
                          <SelectItem key={a.id} value={`tr:${a.id}`}>
                            {r.amountCents < 0 ? `Transferência para ${a.name}` : `Transferência de ${a.name}`}
                          </SelectItem>
                        ))}
                    </SelectContent>
                  </Select>
                )}
                {cardAccountIds.has(r.accountId) && r.installmentNumber && r.installmentCount && r.installmentCount > 1 && (
                  <p className="self-center text-xs text-muted-foreground">
                    Cria compra parcelada com as parcelas {r.installmentNumber}–{r.installmentCount} (o que ainda falta pagar).
                  </p>
                )}
              </div>
            )}
          </Card>
        );
      })}
      <div className="sticky bottom-20 z-10 flex flex-wrap items-center gap-3 rounded-xl border bg-background/95 p-3 shadow-lg backdrop-blur lg:bottom-4">
        <span className="text-sm">
          {summary.link} vínculo(s), {summary.create} novo(s), {summary.ignore} ignorado(s)
        </span>
        <Button className="ml-auto" onClick={() => approve.mutate()} disabled={approve.isPending}>
          {approve.isPending ? <Loader2 className="animate-spin" aria-hidden /> : <CheckCheck aria-hidden />} Aprovar em lote
        </Button>
      </div>
    </div>
  );
}

const presets = { custom: "Personalizado", nubank: "Nubank — extrato da conta (CSV)", "nubank-card": "Nubank — fatura do cartão (CSV)", actual: "Actual Budget (CSV)" } as const;

function ImportPanel() {
  const accounts = useAccounts();
  const [accountId, setAccountId] = useState<string>();
  const [csv, setCsv] = useState("");
  const [statementMonth, setStatementMonth] = useState(addMonths(currentMonth(), 1));
  const [fileName, setFileName] = useState<string>();
  const [encoding, setEncoding] = useState("utf-8");
  const [preset, setPreset] = useState<keyof typeof presets>("custom");
  const [delimiter, setDelimiter] = useState(";");
  const [dateFormat, setDateFormat] = useState("dd/MM/yyyy");
  const [decimal, setDecimal] = useState(",");
  const [columns, setColumns] = useState({ date: "0", description: "1", amount: "2" });
  const [preview, setPreview] = useState<ImportPreview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const isOfx = /^\s*OFXHEADER|<OFX>|<\?OFX/i.test(csv);
  const isCard = accounts.data?.find((a) => a.id === accountId)?.kind === "CreditCard";
  const headers = useMemo(() => (csv.split(/\r?\n/)[0] ?? "").split(delimiter).map((h) => h.replace(/^"|"$/g, "").trim()), [csv, delimiter]);

  const readFile = async (file: File) => {
    const buffer = await file.arrayBuffer();
    setCsv(new TextDecoder(encoding).decode(buffer));
    setFileName(file.name);
    setPreview(null);
  };

  const runPreview = async () => {
    setBusy(true);
    setError(null);
    try {
      setPreview(
        await api.post<ImportPreview>("/imports/preview", {
          accountId,
          content: csv,
          fileName,
          statementMonth: isCard ? statementMonth : undefined,
          preset: preset === "custom" || isOfx ? undefined : preset,
          mapping: { delimiter, hasHeader: true, dateColumn: columns.date, dateFormat, descriptionColumn: columns.description, amountColumn: columns.amount, decimalSeparator: decimal },
        }),
      );
    } catch (e) {
      setError(e instanceof Error ? e.message : "Falha ao ler o arquivo.");
    } finally {
      setBusy(false);
    }
  };

  const confirm = useFinanceMutation((_: void) => api.post<{ newCount: number }>(`/imports/${preview?.id}/confirm`), {
    success: (r) => `${r.newCount} registro(s) enviados para revisão. Repetidos foram ignorados.`,
    onSuccess: () => {
      setPreview(null);
      setCsv("");
      setFileName(undefined);
    },
  });

  const columnSelect = (key: keyof typeof columns, label: string) => (
    <Field label={label} htmlFor={`col-${key}`}>
      <Select value={columns[key]} onValueChange={(v) => setColumns((c) => ({ ...c, [key]: v }))}>
        <SelectTrigger id={`col-${key}`} className="w-full">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {headers.map((h, i) => (
            <SelectItem key={i} value={String(i)}>
              {h || `Coluna ${i + 1}`}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>
    </Field>
  );

  return (
    <div className="space-y-4">
      <Card className="gap-4 p-4">
        <div className="grid gap-3 md:grid-cols-3">
          <Field label="Conta" htmlFor="im-account">
            <AccountSelect id="im-account" accounts={accounts.data} value={accountId} onChange={setAccountId} />
          </Field>
          <Field label="Modelo" htmlFor="im-preset">
            <Select value={preset} onValueChange={(v) => setPreset(v as keyof typeof presets)}>
              <SelectTrigger id="im-preset" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Object.entries(presets).map(([k, l]) => (
                  <SelectItem key={k} value={k}>
                    {l}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
          <Field label="Codificação" htmlFor="im-enc" hint="Bancos brasileiros às vezes usam ISO-8859-1.">
            <Select value={encoding} onValueChange={setEncoding}>
              <SelectTrigger id="im-enc" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="utf-8">UTF-8</SelectItem>
                <SelectItem value="iso-8859-1">ISO-8859-1 (Latin-1)</SelectItem>
              </SelectContent>
            </Select>
          </Field>
        </div>
        <label className="flex cursor-pointer flex-col items-center gap-2 rounded-xl border border-dashed p-6 text-center hover:bg-muted/40">
          <FileUp className="size-6 text-muted-foreground" aria-hidden />
          <span className="text-sm">{fileName ?? "Escolha o extrato ou a fatura (.csv ou .ofx)"}</span>
          {isOfx && <Badge variant="secondary">OFX detectado — colunas e sinais já vêm do arquivo</Badge>}
          <input type="file" accept=".csv,.ofx,text/csv,application/x-ofx" className="sr-only" onChange={(e) => e.target.files?.[0] && void readFile(e.target.files[0])} />
        </label>
        {isCard && (
          <Field label="Fatura do arquivo" htmlFor="im-stmt" hint="Mês de vencimento da fatura a que este arquivo pertence.">
            <Select value={statementMonth} onValueChange={setStatementMonth}>
              <SelectTrigger id="im-stmt" className="w-60">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {Array.from({ length: 18 }, (_, i) => addMonths(currentMonth(), 2 - i)).map((m) => (
                  <SelectItem key={m} value={m}>
                    {formatMonth(m)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
        )}
        {csv && !isOfx && preset === "custom" && (
          <div className="grid gap-3 md:grid-cols-3 lg:grid-cols-6">
            <Field label="Delimitador" htmlFor="im-delim">
              <Select value={delimiter} onValueChange={setDelimiter}>
                <SelectTrigger id="im-delim" className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value=";">Ponto e vírgula (;)</SelectItem>
                  <SelectItem value=",">Vírgula (,)</SelectItem>
                  <SelectItem value={"\t"}>Tabulação</SelectItem>
                </SelectContent>
              </Select>
            </Field>
            {columnSelect("date", "Coluna da data")}
            {columnSelect("description", "Coluna da descrição")}
            {columnSelect("amount", "Coluna do valor")}
            <Field label="Formato da data" htmlFor="im-df">
              <Select value={dateFormat} onValueChange={setDateFormat}>
                <SelectTrigger id="im-df" className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="dd/MM/yyyy">dd/mm/aaaa</SelectItem>
                  <SelectItem value="yyyy-MM-dd">aaaa-mm-dd</SelectItem>
                  <SelectItem value="dd/MM/yy">dd/mm/aa</SelectItem>
                </SelectContent>
              </Select>
            </Field>
            <Field label="Decimal" htmlFor="im-dec">
              <Select value={decimal} onValueChange={setDecimal}>
                <SelectTrigger id="im-dec" className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value=",">1.234,56</SelectItem>
                  <SelectItem value=".">1,234.56</SelectItem>
                </SelectContent>
              </Select>
            </Field>
          </div>
        )}
        <Button onClick={() => void runPreview()} disabled={!accountId || !csv || busy}>
          {busy && <Loader2 className="animate-spin" aria-hidden />} Pré-visualizar
        </Button>
        {error && <p className="text-sm text-danger">{error}</p>}
      </Card>

      {preview && (
        <Card className="gap-3 p-4">
          <div className="flex flex-wrap items-center gap-2 text-sm">
            <Badge>{preview.newCount} novos</Badge>
            <Badge variant="outline">{preview.duplicateCount} já importados</Badge>
            {preview.errorCount > 0 && <Badge variant="outline" className="text-danger">{preview.errorCount} com erro</Badge>}
            <Button className="ml-auto" onClick={() => confirm.mutate()} disabled={preview.newCount === 0 || confirm.isPending}>
              Enviar {preview.newCount} para revisão
            </Button>
          </div>
          <div className="max-h-96 overflow-auto">
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Linha</TableHead>
                  <TableHead>Data</TableHead>
                  <TableHead>Descrição</TableHead>
                  <TableHead className="text-right">Valor</TableHead>
                  <TableHead>Situação</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {preview.rows.map((r) => (
                  <TableRow key={r.line} className={r.error || r.alreadyImported ? "text-muted-foreground" : undefined}>
                    <TableCell>{r.line}</TableCell>
                    <TableCell>{r.date ? formatDate(r.date) : "—"}</TableCell>
                    <TableCell className="max-w-72 truncate">{r.description}</TableCell>
                    <TableCell className="text-right">
                      <Money cents={r.amountCents} tone="signed" />
                    </TableCell>
                    <TableCell>{r.error ? <span className="text-danger">{r.error}</span> : r.alreadyImported ? "Já importado" : "Novo"}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </div>
        </Card>
      )}
    </div>
  );
}
