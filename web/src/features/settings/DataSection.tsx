import { useQuery } from "@tanstack/react-query";
import { Bot, Copy, Database, FileDown, Globe, Landmark, RefreshCw, ShieldCheck, Unplug } from "lucide-react";
import { toast } from "sonner";
import { usePreferences } from "@/app/providers";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { getModelContext } from "@/features/webmcp/register";
import { api } from "@/lib/api";
import { useFinanceMutation, useIntegrations } from "@/lib/queries";
import { Toggle } from "./CategoriesSection";

interface AuditEntry {
  at: string;
  actor: string;
  operation: string;
  entityType: string;
}

export function DataSection() {
  const integrations = useIntegrations();
  const { privacy, togglePrivacy, webMcp, setWebMcp } = usePreferences();
  const me = useQuery({ queryKey: ["finwell", "me"], queryFn: () => api.get<{ email: string; authMode: string }>("/me") });
  const audit = useQuery({ queryKey: ["finwell", "audit"], queryFn: () => api.get<AuditEntry[]>("/audit?take=30") });
  const sync = useFinanceMutation((id: string) => api.post(`/integrations/pluggy/connections/${id}/sync`), { success: "Sincronização agendada." });
  const revoke = useFinanceMutation((id: string) => api.delete(`/integrations/pluggy/connections/${id}`), { success: "Conexão revogada." });
  const mcpUrl = `${window.location.origin}/mcp`;

  return (
    <div className="grid gap-4 lg:grid-cols-2">
      <Card className="gap-3 p-4">
        <p className="flex items-center gap-2 font-medium">
          <Landmark className="size-4" aria-hidden /> Open Finance (Pluggy)
        </p>
        {integrations.data?.pluggyConfigured ? (
          <p className="text-sm text-muted-foreground">Integração habilitada no servidor. Lançamentos sincronizados entram em Conciliação para revisão.</p>
        ) : (
          <p className="text-sm text-muted-foreground">Não configurada. Defina PLUGGY__CLIENTID / CLIENTSECRET no servidor para habilitar.</p>
        )}
        {(integrations.data?.connections ?? []).map((c) => (
          <div key={c.id} className="flex flex-wrap items-center gap-2 rounded-lg border p-2 text-sm">
            <span className="font-mono text-xs">{c.externalItemId}</span>
            <Badge variant="outline">{c.status}</Badge>
            {c.lastSyncAt && <span className="text-xs text-muted-foreground">sincronizado {new Date(c.lastSyncAt).toLocaleString("pt-BR")}</span>}
            {c.lastError && <span className="text-xs text-danger">erro: {c.lastError}</span>}
            <span className="ml-auto flex gap-1">
              <Button size="icon" variant="ghost" onClick={() => sync.mutate(c.id)} aria-label="Sincronizar agora">
                <RefreshCw aria-hidden />
              </Button>
              <Button size="icon" variant="ghost" onClick={() => revoke.mutate(c.id)} aria-label="Revogar conexão">
                <Unplug aria-hidden />
              </Button>
            </span>
          </div>
        ))}
        {integrations.data && (integrations.data.inboxBacklog > 0 || integrations.data.deadLetters > 0) && (
          <p className="text-xs text-muted-foreground">
            Fila: {integrations.data.inboxBacklog} pendente(s), {integrations.data.deadLetters} com falha definitiva.
          </p>
        )}
      </Card>

      <Card className="gap-3 p-4">
        <p className="flex items-center gap-2 font-medium">
          <Bot className="size-4" aria-hidden /> Agentes (MCP)
        </p>
        <p className="text-sm text-muted-foreground">Agentes usam os mesmos dados e regras da interface. As escritas são gravadas na hora, depois que você confirma no chat, e ficam registradas na auditoria com origem “mcp”.</p>
        <div className="flex items-center gap-2 rounded-lg bg-muted p-2">
          <code className="min-w-0 flex-1 truncate text-xs">{mcpUrl}</code>
          <Button
            size="icon"
            variant="ghost"
            aria-label="Copiar endereço MCP"
            onClick={() => {
              void navigator.clipboard.writeText(mcpUrl);
              toast.success("Endereço copiado.");
            }}
          >
            <Copy aria-hidden />
          </Button>
        </div>
        <p className="text-xs text-muted-foreground">Autenticação: {me.data?.authMode === "Development" ? "modo de desenvolvimento" : "Cloudflare Access"} · {me.data?.email}</p>
      </Card>

      <Card className="gap-3 p-4">
        <p className="flex items-center gap-2 font-medium">
          <Globe className="size-4" aria-hidden /> Agente no navegador (WebMCP)
        </p>
        <Toggle id="webmcp" label="Permitir que um agente no navegador consulte o FinWell nesta aba" checked={webMcp} onChange={setWebMcp} />
        <p className="text-sm text-muted-foreground">
          Só leitura e simulação: visão geral, contas, lançamentos, cartões, faturas, projeção, importações pendentes, simular compra no cartão e
          cenários. Nada é gravado, e o agente usa a sua sessão desta aba, sem token.
        </p>
        <p className="text-xs text-muted-foreground">
          {getModelContext()
            ? "Este navegador oferece WebMCP."
            : "Este navegador ainda não oferece WebMCP. A opção fica guardada e passa a valer quando ele oferecer."}
        </p>
      </Card>

      <Card className="gap-3 p-4">
        <p className="flex items-center gap-2 font-medium">
          <Database className="size-4" aria-hidden /> Seus dados
        </p>
        <p className="text-sm text-muted-foreground">Exportação completa em formato documentado (finwell-export/v1), com ledger para reconstruir saldos.</p>
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" asChild>
            <a href="/api/v1/export" download="finwell-export.json">
              <FileDown aria-hidden /> Backup JSON
            </a>
          </Button>
          <Button variant="outline" asChild>
            <a href="/api/v1/export/transactions.csv" download>
              <FileDown aria-hidden /> Transações CSV
            </a>
          </Button>
        </div>
      </Card>

      <Card className="gap-3 p-4">
        <p className="flex items-center gap-2 font-medium">
          <ShieldCheck className="size-4" aria-hidden /> Privacidade
        </p>
        <Toggle id="privacy" label="Ocultar valores na tela (modo privacidade)" checked={privacy} onChange={togglePrivacy} />
        <p className="text-xs text-muted-foreground">Não protege contra captura de tela. Dados financeiros nunca são guardados no navegador; offline, nada é exibido.</p>
      </Card>

      <Card className="gap-3 p-4 lg:col-span-2">
        <p className="font-medium">Auditoria recente</p>
        <ul className="max-h-72 divide-y overflow-y-auto text-sm">
          {(audit.data ?? []).map((a, i) => (
            <li key={i} className="flex flex-wrap gap-x-3 py-1.5">
              <span className="w-40 shrink-0 text-muted-foreground">{new Date(a.at).toLocaleString("pt-BR")}</span>
              <span className="font-mono text-xs">{a.operation}</span>
              <span className="text-muted-foreground">{a.actor}</span>
            </li>
          ))}
        </ul>
      </Card>
    </div>
  );
}
