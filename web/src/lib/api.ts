/** HTTP client for /api/v1. Same origin, no tokens in JS: Cloudflare Access handles identity via cookie. */
export interface Problem {
  status: number;
  title: string;
  detail?: string;
  code?: string;
}

export class ApiError extends Error {
  readonly status: number;
  readonly code?: string;

  constructor(problem: Problem) {
    super(problem.detail ?? problem.title);
    this.status = problem.status;
    this.code = problem.code;
  }
}

export interface RequestOptions {
  signal?: AbortSignal;
}

export interface MutationOptions extends RequestOptions {
  /** Reuse the same key when retrying the same submission, so the server never applies it twice. */
  idempotencyKey?: string;
}

async function request<T>(method: string, url: string, body?: unknown, options: MutationOptions = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json" };
  if (method !== "GET") {
    headers["X-FinWell-Client"] = "web";
    headers["Idempotency-Key"] = options.idempotencyKey ?? crypto.randomUUID();
  }
  if (body !== undefined) headers["Content-Type"] = "application/json";

  let response: Response;
  try {
    response = await fetch(`/api/v1${url}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: "same-origin",
      cache: "no-store",
      // The API never redirects; a redirect means Cloudflare Access is sending us to sign in.
      redirect: "manual",
      signal: options.signal,
    });
  } catch (error) {
    if (options.signal?.aborted) throw error;
    throw new ApiError({ status: 0, title: "Sem conexão", detail: "Não foi possível falar com o servidor. Verifique sua conexão e tente novamente." });
  }

  if (response.type === "opaqueredirect") {
    reauthenticate();
    throw new ApiError({ status: 401, title: "Sessão expirada", detail: "Sua sessão expirou. Entrando novamente…" });
  }

  if (response.status === 204) return undefined as T;
  const text = await response.text();
  const data: unknown = text ? safeJson(text) : undefined;
  if (!response.ok) {
    const p = (data ?? {}) as Partial<Problem>;
    throw new ApiError({ status: response.status, title: p.title ?? response.statusText, detail: p.detail, code: p.code });
  }
  return data as T;
}

const REAUTH_KEY = "finwell.reauth-at";
const REAUTH_COOLDOWN_MS = 30_000;

/**
 * The page shell comes from the service worker cache, so an expired Access session never shows the sign-in page by
 * itself: only API calls fail. A real navigation to a protected server route lets Access sign the user in (the Android
 * app opens it in a browser tab) and then returns to the same page. Skipped while a recent attempt is still in flight.
 */
function reauthenticate() {
  const last = Number(sessionStorage.getItem(REAUTH_KEY) ?? 0);
  if (Date.now() - last < REAUTH_COOLDOWN_MS) return;
  sessionStorage.setItem(REAUTH_KEY, String(Date.now()));
  window.location.assign(`/api/v1/auth/return?to=${encodeURIComponent(window.location.pathname + window.location.search)}`);
}

function safeJson(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return undefined;
  }
}

export const api = {
  get: <T>(url: string, options?: RequestOptions) => request<T>("GET", url, undefined, options),
  post: <T>(url: string, body?: unknown, options?: MutationOptions) => request<T>("POST", url, body ?? {}, options),
  put: <T>(url: string, body?: unknown, options?: MutationOptions) => request<T>("PUT", url, body ?? {}, options),
  patch: <T>(url: string, body?: unknown, options?: MutationOptions) => request<T>("PATCH", url, body ?? {}, options),
  delete: <T>(url: string) => request<T>("DELETE", url),
};

export function qs(params: Record<string, string | number | boolean | null | undefined>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) if (value !== undefined && value !== null && value !== "") search.set(key, String(value));
  const s = search.toString();
  return s ? `?${s}` : "";
}
