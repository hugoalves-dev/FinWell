/**
 * The browser neither validates WebMCP arguments against inputSchema nor applies defaults, so execute does both.
 * Covers only the JSON Schema subset the server emits for these tools (type, format, enum, required, items, default);
 * the server validates again.
 */
export interface JsonSchema {
  type?: string | string[];
  format?: string;
  enum?: unknown[];
  properties?: Record<string, JsonSchema>;
  required?: string[];
  items?: JsonSchema;
  default?: unknown;
  description?: string;
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const DATE = /^\d{4}-\d{2}-\d{2}$/;

function typeOf(value: unknown): string {
  if (value === null) return "null";
  if (Array.isArray(value)) return "array";
  if (typeof value === "number") return Number.isInteger(value) ? "integer" : "number";
  return typeof value;
}

function validDate(value: string): boolean {
  if (!DATE.test(value)) return false;
  const d = new Date(`${value}T00:00:00Z`);
  return !Number.isNaN(d.getTime()) && d.toISOString().startsWith(value);
}

export function validate(schema: JsonSchema, value: unknown, path = "$"): string[] {
  const errors: string[] = [];
  const types = schema.type === undefined ? [] : Array.isArray(schema.type) ? schema.type : [schema.type];
  const actual = typeOf(value);
  if (types.length > 0 && !types.includes(actual) && !(actual === "integer" && types.includes("number"))) {
    return [`${path}: esperado ${types.join(" ou ")}, recebido ${actual}`];
  }
  if (value === null) return errors;

  if (schema.enum && !schema.enum.includes(value)) errors.push(`${path}: deve ser um de ${schema.enum.join(", ")}`);

  if (typeof value === "string") {
    if (schema.format === "uuid" && !UUID.test(value)) errors.push(`${path}: id inválido`);
    if (schema.format === "date" && !validDate(value)) errors.push(`${path}: data inválida (use yyyy-MM-dd)`);
  }

  if (Array.isArray(value) && schema.items) {
    value.forEach((item, i) => errors.push(...validate(schema.items!, item, `${path}[${i}]`)));
  }

  if (actual === "object" && schema.properties) {
    const obj = value as Record<string, unknown>;
    for (const key of schema.required ?? []) if (obj[key] === undefined) errors.push(`${path}.${key}: obrigatório`);
    for (const [key, v] of Object.entries(obj)) {
      const prop = schema.properties[key];
      if (!prop) errors.push(`${path}.${key}: parâmetro desconhecido`);
      else if (v !== undefined) errors.push(...validate(prop, v, `${path}.${key}`));
    }
  }
  return errors;
}

/** Top-level defaults, as the MCP server would bind them. Null defaults are left out so the REST API applies its own. */
export function withDefaults(schema: JsonSchema, input: Record<string, unknown>): Record<string, unknown> {
  const result = { ...input };
  for (const [key, prop] of Object.entries(schema.properties ?? {})) {
    if (result[key] === undefined && prop.default !== undefined && prop.default !== null) result[key] = prop.default;
  }
  return result;
}
