import { api, qs } from "@/lib/api";
import type { JsonSchema } from "./schema";
import definitions from "./tools.json";

/** Name, title, description and inputSchema generated from the remote MCP server (see WebMcpContractTests). */
export interface ToolDefinition {
  name: string;
  title: string;
  description: string;
  inputSchema: JsonSchema;
}

type Args = Record<string, unknown>;
type Executor = (args: Args, signal: AbortSignal) => Promise<unknown>;

const id = (value: unknown) => encodeURIComponent(String(value));

/** Each tool calls the REST API the screens already use, so results are the same data and the same rules. */
export const executors: Record<string, Executor> = {
  get_financial_overview: (_, signal) => api.get("/dashboard", { signal }),

  list_accounts: ({ asOf }, signal) => api.get(`/accounts${qs({ asOf: asOf as string })}`, { signal }),

  list_transactions: ({ accountId, categoryId, from, to, search, limit, page }, signal) =>
    api.get(
      `/transactions${qs({
        accountId: accountId as string,
        categoryId: categoryId as string,
        from: from as string,
        to: to as string,
        search: search as string,
        page: page as number,
        pageSize: Math.min(Math.max(Number(limit ?? 50), 1), 100),
      })}`,
      { signal },
    ),

  get_card_overview: async ({ cardId }, signal) => (cardId ? [await api.get(`/cards/${id(cardId)}`, { signal })] : api.get("/cards", { signal })),

  list_statements: ({ cardId }, signal) => api.get(cardId ? `/cards/${id(cardId)}/statements` : "/statements", { signal }),

  get_cashflow_forecast: ({ from, to, conservative }, signal) =>
    api.get(`/forecast${qs({ from: from as string, to: to as string, conservative: conservative as boolean })}`, { signal }),

  list_pending_imports: (_, signal) => api.get("/reconciliation", { signal }),

  preview_card_purchase: ({ cardId, ...purchase }, signal) => api.post(`/cards/${id(cardId)}/purchases/preview`, purchase, { signal }),

  simulate_cashflow: (scenario, signal) => api.post("/scenarios/preview", scenario, { signal }),
};

export const toolDefinitions = definitions as ToolDefinition[];
