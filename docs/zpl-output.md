<sub><a href="../README.md">Plakette</a> › <a href="../README.md#documentation">Documentation</a> › ZPL output</sub>

# ZPL output

Plakette writes the ZPL itself – no printer driver is involved. This page describes what it writes: the commands of a label, how a job with several labels is built, how field data is escaped, and when an object is sent as a graphic instead of a printer command. Everything here applies equally to *Print*, *Save as ZPL …*, the test label and the command line; `Plakette.exe convert label.plakette -` shows the result.

**Contents:** [Principles](#principles) · [One label](#one-label) · [A job](#a-job) · [Field data](#field-data) · [Objects](#objects) · [Barcodes](#barcodes) · [Graphic instead of a command](#graphic-instead-of-a-command) · [Limits](#limits) · [Example](#example)

## Principles

- **Same input, same bytes.** The output is deterministic: invariant number format, every command on its own line ending in `\n`, no time stamps. That is what the golden files in the tests rely on.
- **UTF-8.** Each label starts with `^CI28`, and all text is sent as UTF-8 without byte order mark.
- **The preview is the reference.** Positions, sizes and the human-readable line are computed with the same layout as the designer; where a printer command would print something else than the preview, Plakette sends the preview itself as a graphic.
- **Never silently wrong.** Invalid data, invalid barcode content, broken images or an object placed left of or above the label (or more than 32,000 dots away) stop the whole job with a message – nothing is sent.
- **The label's resolution counts.** All dots are computed for the `dpi` of the label, whatever the printer is set to, as whole dots per millimetre of the print head: 203 dpi = 8, 300 dpi = 12, 600 dpi = 24 dots/mm.

## One label

```text
~SD20          only when the label sets a darkness (0–30), before ^XA
^XA
^CI28          UTF-8
^PW800         print width = label width in dots
^LL400         label length = label height in dots
^LH0,0         label home = the label offset in dots
^MNY           media: Y gap, N continuous, M black mark
^PON           print orientation: N normal, I rotated by 180°
^PR4           only when the label sets a print speed (1–14 in/s)
^FO…           the objects, in drawing order
…
^PQ1,0,1,Y     quantity of this block
^XZ
```

Each object is one field: `^FO{x},{y}` (its field origin in dots, see [File format › Units](file-format.md#units-and-coordinates)), `^FR` when it is printed inverted, then its commands and `^FS`. After the data of `^FD` and `^GFA`, `^FS` stands on the same line; after `^GB`, `^GE` and `^GC` on a line of its own.

## A job

| The label … | ZPL |
|---|---|
| has no counter – all labels are the same | **one** block with `^PQ{quantity × copies}` |
| uses a counter (any content depends on the label number) | **one block per label** with `^PQ{copies}` |

Identical labels in a row are merged into one block (`^PQ` with their count), for example the copies of a database record or a counter that repeats its value. With several labels per row or page a block holds a whole row (roll) or sheet, each label after its own `^LH`. A cutter adds `^MMC` and cuts with `^PQ q,p,r,Y` after every `p` labels (`^XB` on blocks without a cut); a pause uses `^PQ q,p,r,N`. Batches add a header and footer block around their labels, double-sided printing a back block after each front block, and a receipt with variable length stacks header, body and footer in one block with its computed `^LL`. Store writes `^XA^DF{drive}:{NAME}.ZPL^FS` with numbered fields (`^FN`), recall `^XA^XF…^FS` with `^FN{n}^FH\^FD…^FS` (`^FH_` for fields with a field block) and `^PQ`; the stored format itself has no `^FH` before its `^FN` fields.

After the header of 0.1 come the print mode `^MM`, the corrections `^LT`/`^LS` and the label's own ZPL; the own ZPL after the label comes before `^PQ`. RFID tags write `^RS`, `^RW`, `^RR`, `^RFW` and `^RLM`/`^RLB` in the order of the objects.

Prompts are filled in once for the whole job, and all date values use the moment the job started. With a counter every block repeats all fields, including the data of images and graphic text – see [Limits](#limits).

## Field data

Text content is sent under `^FH\` – in fields with a field block (`^FB`) under `^FH_`, so that the hex indicator does not consume the backslash of the line break `\&` – with these escapes, so that no content can be read as a command:

| Character | Sent as |
|---|---|
| `^` | `\5E` (fields with `^FB`: `_5E`, likewise for the others) |
| `~` | `\7E` |
| `\` | `\5C` (fields with `^FB`: not sent as text, see [Graphic instead of a command](#graphic-instead-of-a-command)) |
| `_` in fields with `^FB` | `_5F` |
| control characters U+0000–U+001F and U+007F (e.g. a tab in Code 128) | `\XX` (hexadecimal) |
| a lone UTF-16 surrogate | U+FFFD |

Everything else, including umlauts and other scripts, goes as UTF-8.

## Objects

| Object | Commands |
|---|---|
| **Text, printer font** | `^A0{o},{height},{width}` (dots; width = height if not set), `^FH\`, `^FD…^FS`. Without a text box the text is one line; line breaks become spaces. |
| **Text, printer font in a text box** | additionally `^FB{box width},{max lines},0,{L\|C\|R\|J},0`; the lines of the preview are separated by `\&` under `^FH_`. Only the lines the preview shows are sent, so text beyond *Maximum lines* does not overprint the last line. Rotated, the field origin is the origin of the bounding box (the printer puts the rotated block there); only a text field frame taller than its lines moves it by the difference. |
| **Text, graphic font** | always a graphic (`^GFA`), drawn by Plakette with the chosen font – exactly as in the preview. |
| **Image** | a graphic (`^GFA`): placed, mirrored and coloured as in the preview, then converted to 1 bit (threshold, Floyd–Steinberg, ordered or automatic). With *Send to the printer: store once* it is downloaded once per job before the first `^XA` that needs it (`~DGR:Pxxxxxxx.GRF,…`, also `E:` or `B:`) and recalled in each label with `^XGR:Pxxxxxxx.GRF,1,1`. A printed background picture is the first field (`^FO0,0` and `^GFA` of the label size). |
| **Line** | solid or *clear*: `^GB{w},{h},{t},{B\|W},0` with the thickness as the smaller side, so a short thick line stays a line. At an angle of at least 30° from the horizontal: `^GD{w},{h},{t},{B\|W},{L\|R}` (the preview draws the same parallelogram, `t` is the horizontal thickness). Other angles and dashed or dotted lines: graphic. |
| **Rectangle** | fill and outline of the styles none, solid and clear: one `^GB{w},{h},{t},{B\|W},{rounding}` for the fill (thickness of the smaller side) and one for the outline; a solid fill with an outline of the same colour is one filled `^GB`. Grey, hatched fills and dashed or dotted outlines: graphic. |
| **Ellipse, circle** | `^GE{w},{h},{t},{B\|W}`, or `^GC{d},{t},{B\|W}` when width and height are equal; fill (half the smaller side) and outline as for the rectangle. |
| **Inverse area** | `^FR` and a filled `^GB{w},{h},{t},B,0`. |
| **Table** | the frame as `^GB` and every line between cells as its own `^GB` (dashed or dotted lines: one graphic of all lines); the text and barcodes in the cells are their own fields like any other object. |
| **Polygon, arrow, formatted text, text on arc, symbol** | always a graphic. |
| **RFID, NFC tag** | not printed yet: a label with such a tag is not printed (error on the object). |
| **Tracing image** | never printed. |
| **Barcode** | `^BY{module},{ratio},{height}` and the barcode command for the bars, the human-readable line as `^A0` text fields, longer guard bars and bearer bars as `^GB` boxes – see below. |

`{o}` is the orientation of the object: rotation 0° → `N`, 90° → `R`, 180° → `I`, 270° → `B`. **Any other angle** (free rotation) is sent as a graphic for every object type except the diagonal line; with *Always printer element* that is an error on the object.

**Colours** are printed in black and white: a colour whose brightness (77 R + 150 G + 29 B) / 256, after mixing its transparency with white, is below 128 prints black, otherwise white (`W`, like *clear*). White parts of an inverted object (`^FR`) are left out, as they would not change anything.

**Graphics** (`^GFA,{total},{total},{bytes per row},{data}`) are drawn by the same renderer as the preview, rotated as on the label, converted to 1 bit with the threshold 128 (images are already 1 bit) and sent as uncompressed hexadecimal in capital letters.

### Text and text fields

| Font | Command |
|---|---|
| font 0 | `^A0o,h,w` (h, w in dots, at least 10) |
| bitmap font A–H | `^Afo,h,w` with h and w rounded to whole multiples of the font matrix (e.g. `^AAN,18,10` for font A twice as large) |
| loaded font | `^A@o,h,w,E:NAME.TTF` |
| character spacing (no box) | `^FPH,g` after the font |
| box or text field | `^FBwidth,lines,line spacing,L/C/R/J,0`; the lines of the preview separated by `\&` (justified: paragraphs, wrapped by the printer) |

Styles, mirror, right to left, stacked text, contours, negative spacing, spacing in a box and characters outside the printer font's character set make the text a `^GFA` graphic of the preview (with fallback fonts and text shaping). Auto-fit and size groups are computed by Plakette; the printer gets the resulting size. The content mask is applied before sending.

## Barcodes

The printer draws only the **bars** with its barcode command (without its own human-readable line). Everything else is placed by Plakette at the position the preview has it: the **human-readable line** as `^A0{o},{h},{h}` with `^FB{width},1,0,{L|C|R},0` over the width of the bars (EAN/UPC: one field per digit group, the leading digit in front of the bars), **descender (guard) bars** of EAN/UPC and **bearer bars** of ITF-14 as `^GB` boxes, the **add-on** of EAN/UPC as its own `^BS` field. Quiet zones are white space inside the object; the field origin of the bars lies after them.

| Type | Command | Data |
|---|---|---|
| Code 128, Code 128-A/B/C, GS1-128, EAN-14, DUN-14, UPC Case Code, SSCC, SSCC-18 | `^BC{o},{h},N,N,N,N` | the symbol characters of the preview with explicit code sets: `>9`/`>:`/`>;` start A/B/C, `>5`/`>6`/`>7` switch to C/B/A, `>8` FNC1, `>2`/`>3` FNC3/FNC2, `>4` Shift; code sets A and C as pairs of digits (A: the symbol value, e.g. `33` for `A`, also after Shift), code set B as characters with `>0` for `>`, `><` for `^`, `>=` for `~`, `>1` for DEL – the printer encodes exactly the same characters, so the barcode is as wide as in the preview |
| Code 39, Code 39 Full ASCII, Tri-Optic, Code 32 | `^B3{o},N,{h},N,N` | the characters of the symbol: with check character if chosen, Full ASCII as the pairs (`+A` …), Code 32 as the six base-32 characters |
| Code 93 | `^BA{o},{h},N,N,N` | the content |
| EAN-13, Bookland, EAN-8, UPC-A, UPC-E (number system 0) | `^BE…`, `^B8…`, `^BU…`, `^B9…` with `N,N` | 12, 7, 11 digits resp. the 10 digits of manufacturer and item number – the printer adds the check digit |
| EAN/UPC add-on (+2, +5) | `^BS{o},{h},N,N` | the 2 or 5 digits, 9 modules to the right of the main symbol |
| Interleaved 2 of 5, ITF-14, ITF-16 | `^B2{o},{h},N,N,N` | the digits with check digit |
| Codabar | `^BK{o},N,{h},N,N,{start},{stop}` | without start and stop, which go into the command; with check character if chosen |
| MSI | `^BM{o},{A\|B\|C\|D},{h},N,N,N` | without check digits: A none, B Modulo 10, C Modulo 10/10, D Modulo 11/10 |
| Plessey | `^BP{o},N,{h},N,N` | the hex digits (the printer adds the CRC) |
| QR code, GS1 Digital Link (QR) | `^BQN,2,{module}` | `{error correction}A,{content}` (Digital Link: the URI) |
| Data Matrix, GS1 DataMatrix, GS1 Digital Link (Data Matrix) | `^BX{o},{module},200,{columns},{rows},,{escape},{1\|2}` | the content; GS1 with `_1` (FNC1); the size of the preview (square or rectangular) |
| PDF417 | `^B7{o},{row height},{security},{columns},{rows},{Y\|N}` | the content; size, security level and truncation as set or as chosen by the preview |
| MicroPDF417 | `^BF{o},{row height},{mode}` | the content; the mode is the size of the preview (columns × rows) |
| Aztec | `^BO{o},{module},N,{size},{Y\|N}` | the content; size 101–104 compact, 201–232 full with that many layers, 300 Aztec Rune |
| MaxiCode | `^BD{mode},1,1` | the content; modes 2 and 3: service class, country code and postal code first (mode 2: nine digits, mode 3: six characters padded with spaces), then the rest of the message; the printer prints the fixed size of the standard |
| POSTNET, PLANET | `^BZ{o},{h},N,N,{0\|1}` | only with *Always printer element* (see below) |
| GS1 DataBar | `^BR{o},{type},{module},1,{h},{segments}` | only with *Always printer element* (see below) |

`{h}` is the bar height in dots. `^BY` carries the module width, the ratio (with one decimal: the smallest that gives the wide elements of the preview, which are ratio × module cut to whole dots) and the bar height.

Details that keep the print at the position of the preview:

- **QR code** – `^BY` gets the height 10 and the field origin lies 10 dots above the symbol, because the printer places a QR code that far below its origin.
- **PDF417** without a set security level – the level is derived from the size (recommendation of ISO/IEC 15438).
- **POSTNET, PLANET and GS1 DataBar** have no geometry that Plakette can match exactly (bar pitch, half-bar height, row heights of the stacked variants are chosen by the printer). They are sent as a graphic; only *Always printer element* sends `^BZ`/`^BR` and accepts the printer's geometry.

## Graphic instead of a command

These barcodes are sent as a `^GFA` graphic of the preview (with a floating human-readable line included), because the printer command would print them differently or not at all. They are not errors – the label prints as the preview shows it, but the job is larger and the human-readable line uses the preview's font. With *Always printer element* they are an error on the object instead; the designer shows the reason under *Barcode* (“Printed as a graphic (…)”).

| Content | Reason |
|---|---|
| Mirrored barcode, space correction, own font for the human-readable line, Code 39 inter-character gap above 1 | no printer command for it |
| Code page other than UTF-8, tilde sequences | the data are bytes that the printer commands do not take |
| QR code rotated by 90°, 180° or 270° | `^BQ` has only the normal orientation |
| QR code closer than 10 dots to the top edge | its field origin would lie above the label |
| QR code with a fixed version | `^BQ` chooses the version itself |
| QR code, Data Matrix, PDF417, MicroPDF417, Aztec or MaxiCode with characters above U+007F | the preview encodes them as UTF-8 with an ECI marker; the printer commands send no ECI |
| Data Matrix with `~`, GS1 DataMatrix with `_` | escape characters of `^BX` |
| Data Matrix in a DMRE size | not supported by `^BX` |
| MaxiCode rotated | `^BD` has no orientation |
| MaxiCode mode 2 with a postal code of other than nine digits | `^BD` needs exactly nine digits (“0000” without extension) – that would be another postal code than in the preview |
| Code 93 with characters other than 0–9, A–Z, `- . $ / + %` and space (e.g. lowercase letters) | `^BA` would need shift characters for them |
| UPC-E with number system 1, UPC-E1 | `^B9` knows only number system 0 |
| MSI with Modulo 11 alone | not offered by `^BM` |
| Micro QR, GS1 QR, Pharmacode, RM4SCC, KIX; POSTNET, PLANET and GS1 DataBar (see above) | no or no matching printer command |
| Human-readable line with a backslash | `^FB` reads every backslash as a control sequence; `\\` is a backslash only under `^CI13` |
| Printer-font text in a text box with a backslash | the same |
| Ellipse with a line under 2 dots, or a side under 3 or over 4,095 dots | outside the ranges of `^GE`/`^GC` |
| Line at an angle of less than 30° from the horizontal, or a diagonal box under 3 dots | `^GD` would need a very wide horizontal thickness |
| Dashed, dotted, dash-dot lines and outlines; grey and hatched fills | the printer has no command for them |
| Any object at an angle that is not a multiple of 90° | the printer commands know only four orientations |

Text with the **graphic font** and **images** are always graphics.

## Limits

| Limit | Value |
|---|---|
| Quantity per job | 1 – 99,999 |
| Copies per label | 1 – 999 |
| Field origin | 0 – 32,000 dots from the top left corner; an object left of or above the label, or further away, is an error |
| Job size | 512 MiB (UTF-8); larger jobs are refused with a message – print in several parts |

With a counter every label repeats all fields, including the hexadecimal data of images and graphic text: a 50 × 30 mm logo at 203 dpi plus a counter allows about 22,000 labels per job.

What can differ from a physical printer – the printer font, symbol sizes chosen by the printer, the font of the human-readable line – is listed in [Limitations › ZPL output](limitations.md#zpl-output).

## Example

The label from [File format › Example](file-format.md#example), there shortened to three objects, here with all five – frame, customer, serial number and date, Code 128 and a QR code – printed twice from start value 41 (`--quantity 2 --start Serial=41 --var Customer="Sample Ltd"`); the counter makes one block per label. The first block:

```text
^XA
^CI28
^PW800
^LL400
^LH0,0
^MNY
^PON
^FO8,8
^GB784,384,3,B,2
^FS
^FO40,32
^A0N,40,40
^FH\
^FDSample Ltd^FS
^FO40,96
^A0N,28,28
^FH\
^FDNo. 0041 · 2026-11-27^FS
^FO40,160
^BY2,3.0,96
^BCN,96,N,N,N,N
^FH\
^FD>:LS->50041^FS
^FO40,256
^A0N,18,18
^FB202,1,0,C,0
^FH_
^FDLS-0041^FS
^FO576,134
^BY3,3.0,10
^BQN,2,3
^FH\
^FDMA,https://example.org/0041^FS
^PQ1,0,1,Y
^XZ
```

The second block is the same with `0042`. Without a counter, the same label would be one block ending in `^PQ2,0,1,Y`.

---

<p align="center"><sub>
<a href="installation.md">Installation</a> · <a href="usage.md">Using the app</a> · <a href="command-line.md">Command line</a> · <a href="settings.md">Settings</a> · <a href="file-format.md">File format</a> · <b>ZPL output</b> · <a href="how-it-works.md">How it works</a> · <a href="data-and-privacy.md">Data &amp; privacy</a> · <a href="limitations.md">Limitations</a> · <a href="development.md">Development</a><br>
<a href="../README.md">← Back to Plakette</a>
</sub></p>
