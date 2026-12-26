"""Phase 0 checks: open the PDFs the proof of concept wrote and test what they actually contain.

Usage:  python verify.py [out-dir]
Needs:  pymupdf, pypdf
Writes: out/verify.json and PNG previews in out/preview/
"""
import json
import os
import re
import sys

import pymupdf
import pypdf

OUT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "out"))
PREVIEW = os.path.join(OUT, "preview")
os.makedirs(PREVIEW, exist_ok=True)
ENGINES = [e for e in ("chromium", "gotenberg", "questpdf") if os.path.exists(os.path.join(OUT, f"admit-card.{e}.pdf"))]
MM = 72 / 25.4


def pdf(name, engine):
    return os.path.join(OUT, f"{name}.{engine}.pdf")


def page_lines(page):
    """Visual lines of a page: words grouped by their vertical position."""
    rows = {}
    for x0, y0, x1, y1, word, *_ in page.get_text("words"):
        rows.setdefault(round((y0 + y1) / 2 / 2.5), []).append((x0, word))
    return [" ".join(w for _, w in sorted(ws)) for _, ws in sorted(rows.items())]


def basics(name, engine):
    doc = pymupdf.open(pdf(name, engine))
    first = doc[0].rect
    fonts = sorted({f[3].split("+")[-1] for p in doc for f in p.get_fonts()})
    return {"pages": doc.page_count, "pageMm": [round(first.width / MM, 1), round(first.height / MM, 1)],
            "fonts": fonts, "sizeKb": os.path.getsize(pdf(name, engine)) // 1024}


def paged_table(name, engine, title, column_head, group_prefix=None):
    """Header repeated on every page, correct 'Page X of Y', and no group heading stranded at a page end."""
    doc = pymupdf.open(pdf(name, engine))
    total = doc.page_count
    missing_title, missing_head, bad_numbers, stranded = [], [], [], []
    for i, page in enumerate(doc, start=1):
        text = page.get_text()
        flat = re.sub(r"\s+", " ", text)
        if title not in flat:
            missing_title.append(i)
        if column_head not in flat:
            missing_head.append(i)
        if f"Page {i} of {total}" not in flat:
            bad_numbers.append(i)
        if group_prefix:
            body = [l for l in page_lines(page) if not l.startswith("Page ") and "sales report" not in l]
            if body and body[-1].startswith(group_prefix):
                stranded.append(i)
    return {"pages": total, "pagesMissingTitle": missing_title, "pagesMissingColumnHeader": missing_head,
            "pagesWithWrongPageNumber": bad_numbers, "pagesEndingOnAGroupHeading": stranded}


def totals_check(name, engine):
    """The grand total printed in the PDF must equal the sum of the subtotals printed in the PDF."""
    doc = pymupdf.open(pdf(name, engine))
    lines = [l for p in doc for l in page_lines(p)]
    num = lambda s: float(s.replace(",", ""))
    subs = [l for l in lines if l.startswith("Subtotal:")]
    grand = [l for l in lines if l.startswith("Grand total")]
    if not grand:
        return {"error": "grand total row not found"}
    sub_sales = sum(num(re.findall(r"[\d,]+\.\d\d", l)[-2]) for l in subs)
    grand_sales = num(re.findall(r"[\d,]+\.\d\d", grand[0])[-2])
    return {"subtotalRows": len(subs), "sumOfSubtotals": round(sub_sales, 2), "grandTotal": grand_sales,
            "match": abs(sub_sales - grand_sales) < 0.01}


def wrap_compare():
    """Does each engine break lines where the browser does on screen?"""
    blocks = json.load(open(os.path.join(OUT, "wrap-test.blocks.json"), encoding="utf-8"))
    browser = {b["id"]: b["lines"] for b in json.load(open(os.path.join(OUT, "wrap-test.browser-lines.json"), encoding="utf-8"))}
    result = {}
    norm = lambda s: re.sub(r"\s+", " ", s).strip()
    for engine in ENGINES:
        doc = pymupdf.open(pdf("wrap-test", engine))
        stats = {"latin": {"blocks": 0, "sameBreaks": 0, "sameLineCount": 0}, "bengali": {"blocks": 0, "sameLineCount": 0}}
        examples = []
        if doc.page_count != len(blocks):
            result[engine] = {"error": f"expected {len(blocks)} pages, found {doc.page_count}"}
            continue
        for block, page in zip(blocks, doc):
            lines = [norm(l) for l in page_lines(page)]
            expected = [norm(l) for l in browser[block["Id"]]]
            s = stats[block["Font"]]
            s["blocks"] += 1
            s["sameLineCount"] += len(lines) == len(expected)
            if block["Font"] == "latin":
                same = lines == expected
                s["sameBreaks"] += same
                if not same and len(examples) < 3:
                    diff = next((i for i, (a, b) in enumerate(zip(lines, expected)) if a != b), min(len(lines), len(expected)))
                    examples.append({"widthMm": block["WidthMm"], "sizePt": block["SizePt"], "line": diff + 1,
                                     "browser": expected[diff] if diff < len(expected) else "(no such line)",
                                     "pdf": lines[diff] if diff < len(lines) else "(no such line)"})
        result[engine] = {**stats, "firstDifferences": examples}
    return result


def tagged():
    path = os.path.join(OUT, "grouped-sales.chromium.tagged.pdf")
    plain = pypdf.PdfReader(pdf("grouped-sales", "chromium")).trailer["/Root"]
    root = pypdf.PdfReader(path).trailer["/Root"]
    return {"untaggedHasStructure": "/StructTreeRoot" in plain, "taggedHasStructure": "/StructTreeRoot" in root,
            "markedAsTagged": bool(root.get("/MarkInfo", {}).get("/Marked", False)),
            "sizeKb": os.path.getsize(path) // 1024, "untaggedSizeKb": os.path.getsize(pdf("grouped-sales", "chromium")) // 1024}


def previews():
    made = []
    for engine in ENGINES:
        for name, pages in (("admit-card", [0]), ("grouped-sales", [0, 1]), ("attendance-matrix", [0])):
            doc = pymupdf.open(pdf(name, engine))
            for p in pages:
                if p < doc.page_count:
                    target = os.path.join(PREVIEW, f"{name}.{engine}.p{p + 1}.png")
                    doc[p].get_pixmap(dpi=80).save(target)
                    made.append(os.path.basename(target))
        # Close-up of the Bengali lines on the admit card: Unicode (top), then the two legacy fonts.
        page = pymupdf.open(pdf("admit-card", engine))[0]
        clip = pymupdf.Rect(12 * MM, (15 + 83) * MM, (12 + 150) * MM, (15 + 104) * MM)
        target = os.path.join(PREVIEW, f"bengali.{engine}.png")
        page.get_pixmap(dpi=200, clip=clip).save(target)
        made.append(os.path.basename(target))
    return made


report = {"engines": ENGINES, "documents": {}}
for name in ("admit-card", "admit-card-legal", "admit-cards-200", "grouped-sales", "attendance-matrix", "long-table-5000"):
    report["documents"][name] = {e: basics(name, e) for e in ENGINES}
report["groupedSales"] = {e: {**paged_table("grouped-sales", e, "Product-wise Sales Report", "Code Product Pack", "Region:"),
                              "totals": totals_check("grouped-sales", e)} for e in ENGINES}
report["longTable"] = {e: paged_table("long-table-5000", e, "Product-wise Sales Report", "Code Product Pack", "Region:") for e in ENGINES}
report["attendanceMatrix"] = {e: paged_table("attendance-matrix", e, "Day-wise Attendance", "No ID Name") for e in ENGINES}
if all(os.path.exists(pdf("many-groups", e)) for e in ENGINES):   # written by `dotnet run -- extras`
    report["manyGroups"] = {e: paged_table("many-groups", e, "Product-wise Sales Report", "Code Product Pack", "Region:") for e in ENGINES}
if os.path.exists(os.path.join(OUT, "extras.json")):
    report["extras"] = json.load(open(os.path.join(OUT, "extras.json"), encoding="utf-8"))
report["wrap"] = wrap_compare()
report["taggedPdf"] = tagged()
report["previews"] = previews()

json.dump(report, open(os.path.join(OUT, "verify.json"), "w", encoding="utf-8"), indent=2, ensure_ascii=False)
print(json.dumps({k: v for k, v in report.items() if k != "previews"}, indent=2, ensure_ascii=False))
