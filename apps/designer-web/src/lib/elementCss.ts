import type { CSSProperties } from "react";
import type { Element, ReportTemplate, TextElement, TextStyle } from "./types/template";

/**
 * How a text element becomes CSS on the canvas. The engine has the same mapping in C#
 * (src/ReportEngine/ElementCss.cs). Both are tested against schema/fixtures/style-parity.json,
 * so the canvas and the PDF cannot drift apart unnoticed.
 */

export type ResolvedTextStyle = Required<TextStyle>;

/** The style every text element starts from when a template sets nothing. Mirrors TextStyle.Fallback. */
export const FALLBACK_STYLE: ResolvedTextStyle = {
  fontFamily: "Noto Sans",
  fontSize: 10,
  fontWeight: "normal",
  italic: false,
  underline: false,
  color: "#111111",
  align: "left",
  verticalAlign: "top",
  lineHeight: 1.3,
};

/** At most three decimals, halves rounded away from zero. Mirrors ElementCss.Number. */
export function formatNumber(value: number): string {
  const rounded = (Math.sign(value) * Math.round(Math.abs(value) * 1000)) / 1000;
  return String(Object.is(rounded, -0) ? 0 : rounded);
}

/** The element's own style, over the template default, over the fallback. */
export function resolveStyle(element: TextElement, template: Pick<ReportTemplate, "defaultStyle">): ResolvedTextStyle {
  return { ...FALLBACK_STYLE, ...defined(template.defaultStyle), ...defined(element.style) };
}

/** The properties of an object that are set, so that spreading it over defaults never overwrites one with nothing. */
export function defined<T extends object>(value: T | undefined | null): Partial<T> {
  if (!value) return {};
  return Object.fromEntries(Object.entries(value).filter(([, entry]) => entry !== undefined && entry !== null)) as Partial<T>;
}

export function textClasses(element: TextElement, style: ResolvedTextStyle): string {
  return `ur-el ur-text ur-va-${style.verticalAlign}` + (element.overflow === "grow" ? " ur-grow" : "");
}

/** The inline style of a text element. Declaration order is part of the contract with the engine. */
export function textStyleDeclarations(element: TextElement, style: ResolvedTextStyle): string {
  const height = element.overflow === "grow" ? "min-height" : "height";
  return (
    `left:${formatNumber(element.x)}mm;top:${formatNumber(element.y)}mm;width:${formatNumber(element.width)}mm;` +
    `${height}:${formatNumber(element.height)}mm;` +
    `font-family:'${style.fontFamily}';font-size:${formatNumber(style.fontSize)}pt;` +
    `font-weight:${style.fontWeight === "bold" ? 700 : 400};font-style:${style.italic ? "italic" : "normal"};` +
    `text-decoration:${style.underline ? "underline" : "none"};color:${style.color};` +
    `text-align:${style.align};line-height:${formatNumber(style.lineHeight)}`
  );
}

/** Stroke a line or a rectangle is drawn with when it sets none. Mirrors the defaults in ElementCss.cs. */
export const DEFAULT_STROKE = { width: 0.3, color: "#111111", style: "solid" } as const;

/** The CSS classes of an element the engine renders. Mirrors ElementCss.Classes. */
export function elementClasses(element: Element, template: Pick<ReportTemplate, "defaultStyle">): string {
  switch (element.type) {
    case "text":
      return textClasses(element, resolveStyle(element, template));
    case "image":
      return `ur-el ur-image ur-fit-${element.fit ?? "contain"}`;
    case "line":
      return "ur-el ur-line";
    case "rectangle":
      return "ur-el ur-rect";
    default:
      throw new Error(`Elements of type '${element.type}' have no CSS mapping yet.`);
  }
}

/** The inline style of an element the engine renders. Mirrors ElementCss.Declarations. */
export function elementDeclarations(element: Element, template: Pick<ReportTemplate, "defaultStyle">): string {
  switch (element.type) {
    case "text":
      return textStyleDeclarations(element, resolveStyle(element, template));
    case "image":
      return `left:${formatNumber(element.x)}mm;top:${formatNumber(element.y)}mm;width:${formatNumber(element.width)}mm;height:${formatNumber(element.height)}mm`;
    case "line": {
      const stroke = `${formatNumber(element.stroke?.width ?? DEFAULT_STROKE.width)}mm ${element.stroke?.style ?? DEFAULT_STROKE.style} ${element.stroke?.color ?? DEFAULT_STROKE.color}`;
      return element.direction === "vertical"
        ? `left:${formatNumber(element.x)}mm;top:${formatNumber(element.y)}mm;width:0;height:${formatNumber(element.length)}mm;border-left:${stroke}`
        : `left:${formatNumber(element.x)}mm;top:${formatNumber(element.y)}mm;width:${formatNumber(element.length)}mm;height:0;border-top:${stroke}`;
    }
    case "rectangle":
      // The border is drawn inside the box (.ur-el is border-box), so the box is exactly as large as its width and height say.
      return (
        `left:${formatNumber(element.x)}mm;top:${formatNumber(element.y)}mm;width:${formatNumber(element.width)}mm;height:${formatNumber(element.height)}mm;` +
        `border:${formatNumber(element.stroke?.width ?? DEFAULT_STROKE.width)}mm ${element.stroke?.style ?? DEFAULT_STROKE.style} ${element.stroke?.color ?? DEFAULT_STROKE.color};` +
        `background-color:${element.fill ?? "transparent"};border-radius:${formatNumber(element.radius ?? 0)}mm`
      );
    default:
      throw new Error(`Elements of type '${element.type}' have no CSS mapping yet.`);
  }
}

/** Turns "left:10mm;font-size:10pt" into a React style object, so the canvas uses the exact declarations. */
export function declarationsToStyle(declarations: string): CSSProperties {
  const style: Record<string, string> = {};
  for (const declaration of declarations.split(";")) {
    const colon = declaration.indexOf(":");
    if (colon < 0) continue;
    const name = declaration.slice(0, colon).trim();
    // A custom property (--ur-line) keeps its name; any other becomes the camel-case name React expects.
    const property = name.startsWith("--") ? name : name.replace(/-([a-z])/g, (_, letter: string) => letter.toUpperCase());
    style[property] = declaration.slice(colon + 1).trim();
  }
  return style as CSSProperties;
}
