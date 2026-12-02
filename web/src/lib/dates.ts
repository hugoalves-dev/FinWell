/** Financial dates are plain ISO dates (yyyy-MM-dd); never convert them through UTC. */
const tz = "America/Sao_Paulo";

export function todayIso(): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: tz, year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date());
}

export function currentMonth(): string {
  return todayIso().slice(0, 7);
}

function parts(iso: string): [number, number, number] {
  const [y, m, d] = iso.split("-").map(Number);
  return [y ?? 1970, m ?? 1, d ?? 1];
}

function asUtc(iso: string): Date {
  const [y, m, d] = parts(iso);
  return new Date(Date.UTC(y, m - 1, d));
}

export function formatDate(iso: string, style: "short" | "medium" | "long" = "short"): string {
  const options: Intl.DateTimeFormatOptions =
    style === "short" ? { day: "2-digit", month: "2-digit" } : style === "medium" ? { day: "2-digit", month: "short", year: "numeric" } : { weekday: "long", day: "numeric", month: "long" };
  return new Intl.DateTimeFormat("pt-BR", { ...options, timeZone: "UTC" }).format(asUtc(iso));
}

export function formatMonth(month: string, style: "long" | "short" = "long"): string {
  const text = new Intl.DateTimeFormat("pt-BR", { month: style, year: "numeric", timeZone: "UTC" }).format(asUtc(`${month}-01`));
  return text.charAt(0).toUpperCase() + text.slice(1);
}

/** Long date with the first letter capitalized (e.g. "Quarta-feira, 2 de dezembro"). */
export function formatDayTitle(iso: string): string {
  const text = formatDate(iso, "long");
  return text.charAt(0).toUpperCase() + text.slice(1);
}

export function addMonths(month: string, delta: number): string {
  const [y, m] = parts(`${month}-01`);
  const index = y * 12 + (m - 1) + delta;
  return `${Math.floor(index / 12)}-${String((index % 12) + 1).padStart(2, "0")}`;
}

export function addDays(iso: string, days: number): string {
  const d = asUtc(iso);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

export function daysBetween(a: string, b: string): number {
  return Math.round((asUtc(b).getTime() - asUtc(a).getTime()) / 86_400_000);
}

export function relativeDay(iso: string, today = todayIso()): string {
  const diff = daysBetween(today, iso);
  if (diff === 0) return "hoje";
  if (diff === 1) return "amanhã";
  if (diff === -1) return "ontem";
  if (diff > 1 && diff < 7) return `em ${diff} dias`;
  if (diff < -1) return `há ${-diff} dias`;
  return formatDate(iso);
}
