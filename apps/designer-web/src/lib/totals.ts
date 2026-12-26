import { formatNumberText, type Format } from "./formats";

/**
 * Column totals, worked out in exact decimal arithmetic. The engine does the same in C#
 * (src/ReportEngine/Totals.cs). Both are tested against schema/fixtures/total-parity.json,
 * so the total on the canvas is the total the PDF will print.
 */

export type TotalKind = "sum" | "count" | "average" | "min" | "max";

/** A decimal number held exactly, as a whole number and the count of its digits after the point: 12.50 is 1250 and 2. */
type Exact = { unscaled: bigint; scale: number };

const ZERO = BigInt(0);
const TEN = BigInt(10);
const NUMBER_TEXT = /^([+-])?([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]{1,4}))?$/;
const PLAIN_NUMBER = /^[+-]?[0-9]+(\.[0-9]+)?$/;

/** Digits kept after the point when dividing for an average, beyond those the values have. Rounding to a format comes after. */
const AVERAGE_DIGITS = 20;
/** Digits shown after the point for an average with no format, beyond those the values have. */
const PLAIN_AVERAGE_DIGITS = 2;

const power = (exponent: number) => TEN ** BigInt(exponent);
const abs = (value: bigint) => (value < ZERO ? -value : value);
const sign = (value: bigint) => (value < ZERO ? -1 : value > ZERO ? 1 : 0);

/** Reads a number written as decimal text, with or without an exponent: 12.5, -0.001, 1e3. */
export function parseExact(text: string): Exact | null {
  const match = NUMBER_TEXT.exec(text);
  if (!match || (match[2] ?? "").length + (match[3] ?? "").length === 0) return null;
  const exponent = match[4] ? Number(match[4]) : 0;
  if (Math.abs(exponent) > 400) return null;

  let unscaled = BigInt((match[2] ?? "") + (match[3] ?? ""));
  let scale = (match[3] ?? "").length - exponent;
  if (scale < 0) {
    unscaled *= power(-scale);
    scale = 0;
  }
  return { unscaled: match[1] === "-" ? -unscaled : unscaled, scale };
}

const at = (value: Exact, scale: number) => value.unscaled * power(scale - value.scale);

function add(a: Exact, b: Exact): Exact {
  const scale = Math.max(a.scale, b.scale);
  return { unscaled: at(a, scale) + at(b, scale), scale };
}

function compare(a: Exact, b: Exact): number {
  const scale = Math.max(a.scale, b.scale);
  return sign(at(a, scale) - at(b, scale));
}

/** Division that rounds halves away from zero. BigInt division on its own drops the remainder. */
function roundedQuotient(dividend: bigint, divisor: bigint): bigint {
  const quotient = dividend / divisor;
  const remainder = dividend % divisor;
  return abs(remainder) * BigInt(2) >= abs(divisor) ? quotient + BigInt(sign(dividend) * sign(divisor)) : quotient;
}

function dividedBy(value: Exact, count: number, scale: number): Exact {
  const target = Math.max(scale, value.scale);
  return { unscaled: roundedQuotient(at(value, target), BigInt(count)), scale: target };
}

function rounded(value: Exact, scale: number): Exact {
  return scale >= value.scale ? value : { unscaled: roundedQuotient(value.unscaled, power(value.scale - scale)), scale };
}

/** Plain decimal text: no exponent, no zeros after the last digit that matters, no minus on zero. */
export function exactText(value: Exact): string {
  const digits = abs(value.unscaled).toString().padStart(value.scale + 1, "0");
  const whole = digits.slice(0, digits.length - value.scale);
  const fraction = digits.slice(digits.length - value.scale).replace(/0+$/, "");
  return (value.unscaled < ZERO ? "-" : "") + whole + (fraction ? "." + fraction : "");
}

/**
 * The total of a column's values as it prints. A sum, average, minimum or maximum takes the column's number
 * format. A count is a whole number and is never formatted. A value that is not a number is left out of sums;
 * an empty one is not counted. With no numbers, a sum is 0 and the others print nothing. Mirrors ColumnTotal.
 */
export function totalOf(kind: TotalKind, values: unknown[], format: Format | null = null): string {
  let present = 0;
  let numbers = 0;
  let scale = 0;
  let sum: Exact = { unscaled: ZERO, scale: 0 };
  let min: Exact | null = null;
  let max: Exact | null = null;

  for (const value of values) {
    const isPresent = typeof value === "string" ? value.length > 0 : typeof value === "number" || typeof value === "boolean";
    if (isPresent) present++;
    const text =
      typeof value === "number" && Number.isFinite(value) ? String(value) : typeof value === "string" && PLAIN_NUMBER.test(value.trim()) ? value.trim() : null;
    const parsed = text === null ? null : parseExact(text);
    if (!parsed) continue;

    if (min === null || compare(parsed, min) < 0) min = parsed;
    if (max === null || compare(parsed, max) > 0) max = parsed;
    sum = add(sum, parsed);
    scale = Math.max(scale, parsed.scale);
    numbers++;
  }

  if (kind === "count") return String(present);
  if (numbers === 0 && kind !== "sum") return "";
  const exact = kind === "sum" ? sum : kind === "min" ? min! : kind === "max" ? max! : dividedBy(sum, numbers, scale + AVERAGE_DIGITS);
  if (format?.kind === "number") {
    const formatted = formatNumberText(format, exactText(exact));
    if (formatted !== null) return formatted;
  }
  return exactText(kind === "average" ? rounded(exact, scale + PLAIN_AVERAGE_DIGITS) : exact);
}

/** How each kind of total is named in the designer. */
export const TOTAL_NAMES: Record<TotalKind, string> = { sum: "Sum", count: "Count", average: "Average", min: "Lowest", max: "Highest" };
