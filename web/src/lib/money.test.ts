import { describe, expect, it } from "vitest";
import { formatBRL, parseBRL } from "./money";

const nbsp = (s: string) => s.replace(/ /g, " ");

describe("parseBRL", () => {
  it.each([
    ["1.234,56", 123456],
    ["-50", -5000],
    ["R$ 0,01", 1],
    ["R$ 1.000.000,00", 100000000],
    ["45,9", 4590],
    ["10,00-", -1000],
    ["(10,00)", -1000],
    ["1234", 123400],
  ])("parses %s", (input, expected) => {
    expect(parseBRL(input)).toBe(expected);
  });

  it.each(["abc", "", "1,234", "12.34", "1.23,00", "99999999999999999,00"])("rejects %s", (input) => {
    expect(parseBRL(input)).toBeNull();
  });
});

describe("formatBRL", () => {
  it("formats cents in pt-BR", () => {
    expect(nbsp(formatBRL(123456))).toBe("R$ 1.234,56");
    expect(nbsp(formatBRL(-5000))).toBe("-R$ 50,00");
    expect(nbsp(formatBRL(1))).toBe("R$ 0,01");
  });

  it("formats without symbol when asked", () => {
    expect(formatBRL(123456, { symbol: false })).toBe("1.234,56");
  });

  it("masks values in privacy mode", () => {
    expect(formatBRL(123456, { masked: true })).toBe("R$ •••••");
  });
});
