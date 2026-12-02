/** Money is always integer cents (BRL). Mirrors FinWell.Domain.Money.MoneyParser on the server. */
export const MAX_SAFE_CENTS = Number.MAX_SAFE_INTEGER;

const currency = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });
const plain = new Intl.NumberFormat("pt-BR", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export interface FormatOptions {
  symbol?: boolean;
  masked?: boolean;
  signDisplay?: "auto" | "always" | "exceptZero";
}

export function formatBRL(cents: number, options: FormatOptions = {}): string {
  const { symbol = true, masked = false, signDisplay = "auto" } = options;
  if (masked) return symbol ? "R$ •••••" : "•••••";
  const value = cents / 100;
  if (!symbol) return plain.format(value);
  const formatted = currency.format(Math.abs(value));
  const sign = cents < 0 ? "-" : signDisplay === "always" || (signDisplay === "exceptZero" && cents > 0) ? "+" : "";
  return sign + formatted;
}

/** Parses pt-BR text ("1.234,56", "R$ -0,01", "(10,00)") into cents; returns null when invalid. */
export function parseBRL(text: string): number | null {
  let s = text.replace(/R\$/gi, "").replace(/[\s ]/g, "").trim();
  if (!s) return null;
  let negative = false;
  if (s.startsWith("(") && s.endsWith(")")) {
    negative = true;
    s = s.slice(1, -1);
  }
  if (s.startsWith("-")) {
    negative = !negative;
    s = s.slice(1);
  } else if (s.startsWith("+")) s = s.slice(1);
  if (s.endsWith("-")) {
    negative = !negative;
    s = s.slice(0, -1);
  }
  const parts = s.split(",");
  if (parts.length > 2) return null;
  let intPart = parts[0] ?? "";
  const frac = parts[1] ?? "";
  if (intPart.includes(".")) {
    const groups = intPart.split(".");
    const first = groups[0] ?? "";
    if (first.length === 0 || first.length > 3 || groups.slice(1).some((g) => g.length !== 3)) return null;
    intPart = groups.join("");
  }
  if (!/^\d+$/.test(intPart) || !/^\d{0,2}$/.test(frac)) return null;
  const whole = BigInt(intPart) * 100n + BigInt(frac.padEnd(2, "0") || "0");
  if (whole > BigInt(MAX_SAFE_CENTS)) return null;
  const cents = Number(whole);
  return negative ? -cents : cents;
}

/** Formats cents for an editable input (no symbol, pt-BR). */
export function centsToInput(cents: number): string {
  return formatBRL(cents, { symbol: false });
}
