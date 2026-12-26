/**
 * Format patterns: how a value from the data is shown. The engine has the same logic in C#
 * (src/ReportTemplate/FormatPatterns.cs and src/ReportEngine/ValueFormatter.cs). Both are tested against
 * schema/fixtures/format-parity.json, so the sample view on the canvas shows what the PDF will print.
 *
 * A pattern with # or 0 outside quotes formats numbers: #,##0.00, BDT #,##,##0.00, 0.0%.
 * Any other pattern formats dates: dd/MM/yyyy, d MMMM yyyy, HH:mm.
 */

export type NumberFormat = {
  kind: "number";
  prefix: string;
  suffix: string;
  negativePrefix: string;
  negativeSuffix: string;
  minInteger: number;
  minFraction: number;
  maxFraction: number;
  /** Digits in the group next to the decimal point, or 0 for no grouping. */
  group: number;
  /** Digits in every further group: 3 for 1,234,567 and 2 for 12,34,567. */
  secondaryGroup: number;
  percent: boolean;
};

type DatePart = { code: string; count: number } | { literal: string };
export type DateFormat = { kind: "date"; parts: DatePart[] };
export type Format = NumberFormat | DateFormat;

export type ParsedFormat = { ok: true; format: Format } | { ok: false; problem: string };

/** A character of a pattern, and whether it stood in quotes and so means only itself. */
type Ch = { char: string; fixed: boolean };

const isDigit = (c: Ch) => !c.fixed && (c.char === "#" || c.char === "0");
const isCore = (c: Ch) => !c.fixed && "#0,.".includes(c.char);
const textOf = (chars: Ch[]) => chars.map((c) => c.char).join("");
const fail = (problem: string): ParsedFormat => ({ ok: false, problem });

/** Reads a pattern, or says in a sentence what is wrong with it. */
export function parseFormat(pattern: string): ParsedFormat {
  if (pattern.trim() === "") return fail("The pattern is empty.");

  // Text between single quotes is fixed text. Two single quotes together are one quote character.
  const chars: Ch[] = [];
  let quoted = false;
  for (let i = 0; i < pattern.length; i++) {
    const char = pattern[i];
    if (char !== "'") chars.push({ char, fixed: quoted });
    else if (pattern[i + 1] === "'") {
      chars.push({ char: "'", fixed: true });
      i++;
    } else quoted = !quoted;
  }
  if (quoted) return fail("A single quote is opened but never closed. Put fixed words between two single quotes.");

  return chars.some(isDigit) ? parseNumber(chars) : parseDate(chars);
}

// ---------------------------------------------------------------------- numbers

const NO_DIGITS = "A number pattern needs # or 0.";

function parseNumber(chars: Ch[]): ParsedFormat {
  const breaks = chars.flatMap((c, index) => (!c.fixed && c.char === ";" ? [index] : []));
  if (breaks.length > 1) return fail("A pattern can have one ';'. What follows it is the form for negative numbers.");

  const positive = parseNumberForm(breaks.length === 0 ? chars : chars.slice(0, breaks[0]));
  if (typeof positive === "string") return fail(positive);
  if (breaks.length === 0) return { ok: true, format: { ...positive, negativePrefix: "-" + positive.prefix, negativeSuffix: positive.suffix } };

  const negative = parseNumberForm(chars.slice(breaks[0] + 1));
  if (typeof negative === "string") {
    return fail(negative === NO_DIGITS ? "The form for negative numbers needs # or 0 as well, as in #,##0.00;(#,##0.00)." : negative);
  }
  return {
    ok: true,
    format: { ...positive, negativePrefix: negative.prefix, negativeSuffix: negative.suffix, percent: positive.percent || negative.percent },
  };
}

/** One form of a number pattern, or the sentence that says what is wrong with it. */
function parseNumberForm(chars: Ch[]): NumberFormat | string {
  const start = chars.findIndex(isDigit);
  if (start < 0) return NO_DIGITS;
  let end = start;
  while (end < chars.length && isCore(chars[end])) end++;
  // A full stop or comma after the last digit is punctuation, not part of the number: "Total #,##0."
  while (chars[end - 1].char === "." || chars[end - 1].char === ",") end--;

  const prefix = chars.slice(0, start);
  const suffix = chars.slice(end);
  if (suffix.some(isDigit)) return "A number pattern has one run of # and 0. Put other text in single quotes.";

  const halves = textOf(chars.slice(start, end)).split(".");
  if (halves.length > 2) return "A number pattern has one decimal point.";
  const whole = halves[0];
  const fraction = halves[1] ?? "";

  if (!/^0*#*$/.test(fraction)) {
    return "After the decimal point, use 0 for digits that always print and then # for digits that print when needed: 0.00 or 0.0#.";
  }
  if (whole.includes(",,")) return "Two commas cannot stand together.";
  const digits = whole.replaceAll(",", "");
  if (!/^#*0*$/.test(digits)) return "Before the decimal point, put # first and 0 after it: #,##0.";

  const groups = whole.split(",");
  const group = groups.length > 1 ? groups[groups.length - 1].length : 0;
  const secondaryGroup = groups.length > 2 ? groups[groups.length - 2].length : group;

  return {
    kind: "number",
    prefix: textOf(prefix),
    suffix: textOf(suffix),
    negativePrefix: "",
    negativeSuffix: "",
    minInteger: count(digits, "0"),
    minFraction: count(fraction, "0"),
    maxFraction: fraction.length,
    group,
    secondaryGroup,
    percent: [...prefix, ...suffix].some((c) => !c.fixed && c.char === "%"),
  };
}

const count = (text: string, char: string) => text.split(char).length - 1;

const PLAIN_NUMBER = /^[+-]?[0-9]+(\.[0-9]+)?$/;
const NUMBER_TEXT = /^([+-])?([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]{1,4}))?$/;

/**
 * Formats a number given as text. The digits are worked on as written, never through binary arithmetic,
 * so 1.005 with two decimals is 1.01. Halves round away from zero.
 */
export function formatNumberText(format: NumberFormat, text: string): string | null {
  const match = NUMBER_TEXT.exec(text);
  if (!match || (match[2] ?? "").length + (match[3] ?? "").length === 0) return null;
  let negative = match[1] === "-";
  let digits = (match[2] ?? "") + (match[3] ?? "");
  // The decimal point sits this many digits from the left of "digits".
  let point = (match[2] ?? "").length + (match[4] ? Number(match[4]) : 0) + (format.percent ? 2 : 0);
  if (Math.abs(point) > 400) return null;

  if (point < 0) {
    digits = "0".repeat(-point) + digits;
    point = 0;
  }
  if (point > digits.length) digits = digits.padEnd(point, "0");
  let whole = digits.slice(0, point);
  let fraction = digits.slice(point);

  if (fraction.length > format.maxFraction) {
    const up = fraction[format.maxFraction] >= "5";
    fraction = fraction.slice(0, format.maxFraction);
    if (up) {
      // Add one in the last kept place and carry to the left.
      const all = (whole + fraction).split("");
      let i = all.length - 1;
      while (i >= 0 && all[i] === "9") all[i--] = "0";
      if (i >= 0) all[i] = String(Number(all[i]) + 1);
      else all.unshift("1");
      const carried = all.join("");
      whole = carried.slice(0, carried.length - fraction.length);
      fraction = carried.slice(carried.length - fraction.length);
    }
  }

  fraction = fraction.replace(/0+$/, "").padEnd(format.minFraction, "0");
  whole = whole.replace(/^0+/, "").padStart(format.minInteger, "0");
  if (whole === "" && fraction === "") whole = "0";
  if (negative && /^0*$/.test(whole + fraction)) negative = false; // -0.004 shown with two decimals is 0.00

  let grouped = whole;
  if (format.group > 0 && whole.length > format.group) {
    // The group beside the decimal point, then groups of the further size to its left.
    const rest = whole.slice(0, whole.length - format.group);
    const pieces: string[] = [];
    for (let stop = rest.length; stop > 0; stop -= format.secondaryGroup) pieces.unshift(rest.slice(Math.max(0, stop - format.secondaryGroup), stop));
    grouped = [...pieces, whole.slice(whole.length - format.group)].join(",");
  }
  return (negative ? format.negativePrefix : format.prefix) + grouped + (fraction ? "." + fraction : "") + (negative ? format.negativeSuffix : format.suffix);
}

// ---------------------------------------------------------------------- dates

/** The date codes and how many letters each may have. */
const DATE_CODES: Record<string, number[]> = { d: [1, 2, 3, 4], M: [1, 2, 3, 4], y: [2, 4], H: [1, 2], h: [1, 2], m: [1, 2], s: [1, 2], t: [2] };

function parseDate(chars: Ch[]): ParsedFormat {
  const parts: DatePart[] = [];
  let fixedText = "";
  const flush = () => {
    if (fixedText) parts.push({ literal: fixedText });
    fixedText = "";
  };

  for (let i = 0; i < chars.length; ) {
    const c = chars[i];
    if (c.fixed || !/[A-Za-z]/.test(c.char)) {
      fixedText += c.char;
      i++;
      continue;
    }
    let end = i;
    while (end < chars.length && !chars[end].fixed && chars[end].char === c.char) end++;
    const run = c.char.repeat(end - i);
    const lengths = DATE_CODES[c.char];
    if (!lengths) return fail(`'${run}' is not a date code. Use d, M, y, H, h, m, s and tt, and put other words in single quotes.`);
    if (!lengths.includes(end - i)) {
      return fail(`'${run}' is not a date code. Use ${lengths.map((n) => c.char.repeat(n)).join(lengths.length > 2 ? ", " : " or ")}.`);
    }
    flush();
    parts.push({ code: c.char, count: end - i });
    i = end;
  }
  flush();

  if (parts.every((part) => "literal" in part)) {
    return fail("The pattern has no number or date codes. Use # and 0 for a number, or d, M and y for a date.");
  }
  return { ok: true, format: { kind: "date", parts } };
}

// English is the one language built in so far. Other languages are added here and in the engine together.
const MONTHS = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
const DAYS = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

const DATE_TEXT = /^([0-9]{4})-([0-9]{2})-([0-9]{2})(?:[T ]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.[0-9]+)?)?(Z|[+-][0-9]{2}:?[0-9]{2})?)?$/;

type Moment = { year: number; month: number; day: number; hour: number; minute: number; second: number };

const MONTH_LENGTHS = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
const isLeap = (year: number) => (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
const daysInMonth = (year: number, month: number) => (month === 2 && isLeap(year) ? 29 : MONTH_LENGTHS[month - 1]);

/** Milliseconds since the epoch of a calendar moment read as UTC. Works for years 1 to 9999, which Date.UTC alone does not. */
function utcMillis(m: Moment): number {
  const date = new Date(Date.UTC(2000, 0, 1, m.hour, m.minute, m.second));
  date.setUTCFullYear(m.year, m.month - 1, m.day);
  return date.getTime();
}

/** The calendar moment in a time zone, for a moment given in milliseconds since the epoch. */
function inZone(millis: number, timeZone: string): Moment | null {
  let formatter: Intl.DateTimeFormat;
  try {
    formatter = new Intl.DateTimeFormat("en-GB", {
      timeZone,
      hourCycle: "h23",
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit",
      second: "2-digit",
    });
  } catch {
    return null; // a time zone this browser does not know
  }
  const parts = Object.fromEntries(formatter.formatToParts(new Date(millis)).map((part) => [part.type, Number(part.value)]));
  if ([parts.year, parts.month, parts.day, parts.hour, parts.minute, parts.second].some((value) => !Number.isFinite(value))) return null;
  return { year: parts.year, month: parts.month, day: parts.day, hour: parts.hour % 24, minute: parts.minute, second: parts.second };
}

/**
 * Formats a date given as ISO 8601 text. A value with Z or an offset names a moment and is shown in the
 * given time zone. A value without one, and a date with no time, is shown as written.
 */
export function formatDateText(format: DateFormat, text: string, timeZone = "UTC"): string | null {
  const match = DATE_TEXT.exec(text);
  if (!match) return null;
  const part = (group: number) => (match[group] ? Number(match[group]) : 0);
  let moment: Moment = { year: part(1), month: part(2), day: part(3), hour: part(4), minute: part(5), second: part(6) };
  if (moment.year < 1 || moment.month < 1 || moment.month > 12 || moment.day < 1 || moment.day > daysInMonth(moment.year, moment.month)) return null;
  if (moment.hour > 23 || moment.minute > 59 || moment.second > 59) return null;

  const offsetText = match[7];
  if (offsetText) {
    let offsetMinutes = 0;
    if (offsetText !== "Z") {
      const hours = Number(offsetText.slice(1, 3));
      const minutes = Number(offsetText.slice(-2));
      if (hours > 14 || minutes > 59) return null;
      offsetMinutes = (hours * 60 + minutes) * (offsetText[0] === "-" ? -1 : 1);
    }
    const shifted = inZone(utcMillis(moment) - offsetMinutes * 60_000, timeZone);
    if (!shifted || shifted.year < 1 || shifted.year > 9999) return null;
    moment = shifted;
  }

  const two = (value: number) => String(value).padStart(2, "0");
  const hour12 = moment.hour % 12 === 0 ? 12 : moment.hour % 12;
  const weekday = new Date(utcMillis({ ...moment, hour: 0, minute: 0, second: 0 })).getUTCDay();
  return format.parts
    .map((piece) => {
      if ("literal" in piece) return piece.literal;
      switch (piece.code + piece.count) {
        case "d1": return String(moment.day);
        case "d2": return two(moment.day);
        case "d3": return DAYS[weekday].slice(0, 3);
        case "d4": return DAYS[weekday];
        case "M1": return String(moment.month);
        case "M2": return two(moment.month);
        case "M3": return MONTHS[moment.month - 1].slice(0, 3);
        case "M4": return MONTHS[moment.month - 1];
        case "y2": return two(moment.year % 100);
        case "y4": return String(moment.year).padStart(4, "0");
        case "H1": return String(moment.hour);
        case "H2": return two(moment.hour);
        case "h1": return String(hour12);
        case "h2": return two(hour12);
        case "m1": return String(moment.minute);
        case "m2": return two(moment.minute);
        case "s1": return String(moment.second);
        case "s2": return two(moment.second);
        case "t2": return moment.hour < 12 ? "AM" : "PM";
        default: return "";
      }
    })
    .join("");
}

// ---------------------------------------------------------------------- applying a format to a value

/** A value as it prints when no format applies. Mirrors DataBinder.Text in the engine. */
export function plainText(value: unknown): string {
  if (typeof value === "string") return value;
  if (typeof value === "number" || typeof value === "boolean") return String(value);
  return "";
}

/**
 * The value as text, with the format applied when it suits the value. A value the format does not suit,
 * such as a name under a number pattern, prints as it was sent. Mirrors ValueFormatter.Apply.
 */
export function formatValue(format: Format | null, value: unknown, timeZone = "UTC"): string {
  let formatted: string | null = null;
  if (format?.kind === "number") {
    if (typeof value === "number" && Number.isFinite(value)) formatted = formatNumberText(format, String(value));
    else if (typeof value === "string" && PLAIN_NUMBER.test(value.trim())) formatted = formatNumberText(format, value.trim());
  } else if (format?.kind === "date" && typeof value === "string") {
    formatted = formatDateText(format, value.trim(), timeZone);
  }
  return formatted ?? plainText(value);
}

/** True when the format would change how this value prints: a number for a number pattern, an ISO date for a date pattern. */
export function formatSuits(format: Format, value: unknown): boolean {
  if (format.kind === "number") return (typeof value === "number" && Number.isFinite(value)) || (typeof value === "string" && PLAIN_NUMBER.test(value.trim()));
  return typeof value === "string" && formatDateText(format, value.trim()) !== null;
}

/** The format for a pattern, or null when there is none or it cannot be read. Saving checks patterns, so that is rare. */
export function formatOf(pattern: string | undefined | null): Format | null {
  if (!pattern) return null;
  const parsed = parseFormat(pattern);
  return parsed.ok ? parsed.format : null;
}

// ---------------------------------------------------------------------- patterns the designer offers

export type FormatPreset = { pattern: string; group: "Number" | "Money" | "Date" | "Date and time" };

/** The patterns in the inspector's list. Each is shown by an example the formatter itself produces. */
export const FORMAT_PRESETS: FormatPreset[] = [
  { pattern: "#,##0", group: "Number" },
  { pattern: "#,##0.00", group: "Number" },
  { pattern: "0.00", group: "Number" },
  { pattern: "#,##,##0.00", group: "Number" },
  { pattern: "0.0%", group: "Number" },
  { pattern: "BDT #,##0.00", group: "Money" },
  { pattern: "BDT #,##,##0.00", group: "Money" },
  { pattern: "$#,##0.00", group: "Money" },
  { pattern: "#,##0.00;(#,##0.00)", group: "Money" },
  { pattern: "dd/MM/yyyy", group: "Date" },
  { pattern: "dd-MMM-yy", group: "Date" },
  { pattern: "d MMM yyyy", group: "Date" },
  { pattern: "d MMMM yyyy", group: "Date" },
  { pattern: "dddd, d MMMM yyyy", group: "Date" },
  { pattern: "MMMM yyyy", group: "Date" },
  { pattern: "yyyy-MM-dd", group: "Date" },
  { pattern: "dd/MM/yyyy HH:mm", group: "Date and time" },
  { pattern: "d MMM yyyy, h:mm tt", group: "Date and time" },
  { pattern: "h:mm tt", group: "Date and time" },
];

/** What a pattern does to a typical value, for labels: 1,234,567.50 or 24 Dec 2026. */
export function exampleOf(pattern: string): string {
  const format = formatOf(pattern);
  if (!format) return pattern;
  if (format.kind === "date") return formatValue(format, "2026-12-24T14:30:00");
  const positive = formatValue(format, format.percent ? 0.125 : 1234567.5);
  // A pattern with its own form for negative numbers is best explained by showing one.
  return pattern.includes(";") ? `${positive} and ${formatValue(format, -1234567.5)}` : positive;
}
