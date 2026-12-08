<sub><a href="../README.md">Plakette</a> › <a href="../README.md#documentation">Documentation</a> › File format</sub>

# File format `.plakette`

A Plakette file is a single JSON file with the extension `.plakette` (MIME type `application/x-plakette+json`). It contains everything needed to print its labels – setup, data sources, objects and embedded images. `.plakette` is an **open format**: plain JSON, described on this page and by the JSON schema, so scripts and other programs can read and write labels without Plakette – the file dialogs of the app call it *Plakette – open JSON format (\*.plakette)*. This page describes format version **3**. Version 3 differs from version 2 (Plakette 0.2) only by two printer languages, and Plakette writes version 3 only when a label binds one of them; every other file is still written as version 2 and stays readable for Plakette 0.2. Files of version 1 (Plakette 0.1) are read and converted without loss, see [Versions](#versions). The complete list of properties with their types and defaults is the JSON schema [`schema/plakette-3.schema.json`](schema/plakette-3.schema.json), generated from the model; [`schema/plakette-2.schema.json`](schema/plakette-2.schema.json) stays as it was for version 2.

**Contents:** [Encoding and syntax](#encoding-and-syntax) · [Structure](#structure) · [Units and coordinates](#units-and-coordinates) · [Setup](#setup) · [Objects](#objects) · [Variables](#variables) · [Data sources](#data-sources) · [Placeholders](#placeholders) · [Versions](#versions) · [Example](#example)

## Encoding and syntax

| | Writing | Reading |
|---|---|---|
| Encoding | UTF-8 **without** byte order mark | UTF-8, with or without byte order mark |
| Layout | indented with two spaces, line end `\n` (also on Windows), a line end after the last brace | any |
| Property names | `camelCase`; the properties of the base class first (`id`, `name`, position …), then those of the object type | not case-sensitive |
| Enumerations | text in `camelCase`, e.g. `"blackMark"`, `"qrCode"`, `"floydSteinberg"` | text |
| Defaults | a property that has its **default value is left out** (also `null`, empty lists and sub-objects whose properties all have their default) | missing properties get their default |
| Extras | – | comments (`//`, `/* */`) and a comma after the last element are allowed; `type` may stand anywhere in its object |

Leaving out defaults keeps files small and makes a change in the designer a change of a few lines in version control. The defaults are part of the format version: they are listed in the schema (`default`) and never change within a format version. `formatVersion` is always written.

Plakette writes the file **atomically**: first a temporary file in the same folder, flushed to disk, then it replaces the old file. The same label always gives the same bytes, so `.plakette` files work well in version control.

## Structure

```text
{
  "formatVersion": 2,
  "labels": [                      one or more labels; the first is the one Plakette opens and prints
    {
      "id": "label-1", "name": "…", "description": "…", "author": "…", "comments": "…", "revision": 0,
      "setup":         { … },      size, resolution, media, page layout, printer settings
      "variables":     [ { … } ],  prompts, counters, dates, constants, special and global variables
      "functions":     [ { … } ],  concatenate, substring, GS1, formula …
      "databases":     [ { … } ],  CSV, Excel, ODBC, SQL Server, SQLite … (no passwords)
      "databaseLinks": [ { … } ],  links between databases by key fields
      "pages": [                   front/back side, header/footer
        {
          "id": "page-1", "role": "body", "side": "front",
          "layers": [ { … } ],     bottom first; empty = one default layer
          "items":  [ { … } ]      objects; their layer in "layerId"
        }
      ]
    }
  ],
  "forms":             [ { … } ],  forms (operator screens), see Forms
  "startFormId":       "…",
  "solutionVariables": [ { … } ],  variables of the forms
  "assets":            [ { … } ],  embedded files referenced by "assetId", each stored once
  "protection":        { … }       password protection against editing (optional)
}
```

**Protection** (`protection`, optional): `method` (`pbkdf2-sha256`), `iterations` (100000), `salt` and `hash` (Base64) – the check value of the password, never the password itself. Plakette opens such a label locked until the password is entered; other programs see an ordinary file, and removing the field removes the protection (it is not encryption).

**Drawing order:** layers in their order (the first lies at the bottom), within a layer the objects in list order. An object without `layerId` belongs to the bottom layer. *Bring forward* and *Send backward* move an object in the list.

**Layers** have an `id`, a `name`, a `color` for the designer, `visibleInDesigner` (the eye; does not affect printing), `locked`, `designOnly` (shown in the designer, never printed) and a `printCondition`.

**Pages:** a label has one page per combination of `role` (`body`, `header`, `footer`) and `side` (`front`, `back`). Printing uses the front body page; the back body page is printed with double-sided printing (`print.duplex`), the header and footer pages with batches (`print.batch`) or variable length (`variableLength`). A page with objects that the chosen way of printing does not use is refused when printing ("… is not printed in this version yet"); header and footer pages of a batch have the size of the label (their own `heightMm` only for receipts with variable length).

## Forms

`forms` holds the forms of the file, `startFormId` the form run by `--run-form`, `solutionVariables` the variables of the forms. A label refers to its own print and store form with `printFormId` and `storeFormId`, and may carry a `scriptLanguage` (text only).

```json
{
  "id": "station", "name": "Print station",
  "properties": { "title": "Station", "width": "640", "height": "480" },
  "objects": [
    { "type": "editField", "id": "scan", "properties": { "variable": "Article", "scanField": "true", "left": "200", "top": "20" } },
    { "type": "button", "id": "print", "properties": { "caption": "Print", "isDefault": "true" },
      "events": [ { "event": "click", "actions": [
        { "type": "openLabel", "id": "a1", "parameters": { "label": "label-1" },
          "actions": [ { "type": "printLabel", "id": "a2", "parameters": { "quantityMode": "variable", "quantityVariable": "Quantity" } } ] } ] } ] }
  ]
}
```

Settings of forms and objects are `properties`, parameters of actions are `parameters` – both as name → text with placeholders; values equal to the default of the catalogue are not written. Groups have `items`, database tables `columns`, forms `databases` and `serialPorts`. Actions have `enabled`, `condition` (formula), `ignoreErrors`, `errorVariable`, `background`, sub-actions in `actions`, and the editor state `collapsed`/`editorHeight`. Variables have `onChange` with the actions that run when their value changes in a form. Unknown types, properties and parameters are kept.

## Units and coordinates

- All lengths are **millimetres** (`…Mm`), as decimal numbers. The display can switch to centimetres, inches, printer dots, screen pixels at 100 %, points (1/72 in) or mil (setting *Unit of measurement*, or `displayUnit` per label: `millimeter`, `centimeter`, `inch`, `dots`, `pixel`, `point`, `mil`); the file always stays in millimetres. Exceptions are marked: `moduleWidthDots` is in printer dots, `speedIps` in inches per second.
- The origin is the **top left corner** of the label; `x` grows to the right, `y` downwards.
- `x` and `y` of an object are the position of its **anchor point** (`anchor`, default `topLeft`) on the rectangle around the object **after** its rotation. With the default this is the top left corner, which is the field origin of the ZPL (`^FO`). With another anchor (e.g. `center`), content that grows keeps that point in place.
- `relativeX`/`relativeY` place the anchor point relative to an edge of the label or of another object in the same group or page (`reference`, `objectId`, `edge`, `offsetMm`); `x`/`y` then only hold the last stored value.
- Objects in a **group** use the coordinates of the group: their origin is the group's position.
- Millimetres become printer dots with one rule: `dots = round(mm × dots per mm)`, halves rounded away from zero, with the whole dots per millimetre of the print head: 203 dpi = 8, 300 dpi = 12, 600 dpi = 24 (other resolutions: dpi ÷ 25.4). 10 mm at 203 dpi are 80 dots, at 300 dpi 120, at 600 dpi 240. (Until 0.2 the rule was `mm × dpi / 25.4`; files keep their millimetres, so a label at 300 or 600 dpi now prints 1.6 % larger – at its correct size.)
- `angle` turns clockwise in degrees (0 ≤ angle < 360); 90, 180 and 270 are the quarter turns of Plakette 0.1.

## Setup

`setup` describes the label and the printer settings that travel with it.

| Property | Type | Default | Range after loading | Meaning |
|---|---|---|---|---|
| `widthMm` | number | `100` | 5 … 400 | label width |
| `heightMm` | number | `50` | 5 … 1000 | label height (length on the roll) |
| `dpi` | integer | `203` | 203, 300, 600 (others: the nearest, a tie the smaller) | resolution the label is designed and printed at |
| `media` | text | `gap` | `gap`, `continuous`, `blackMark` | die-cut labels with gap, continuous media, die-cut labels with black mark |
| `darkness` | integer or missing | missing | 0 … 30 | missing = the printer's setting |
| `speedIps` | integer or missing | missing | 1 … 14 | print speed in inches per second; missing = the printer's setting |
| `rotate180` | boolean | `false` | | print the whole label turned by 180° |
| `offsetXMm`, `offsetYMm` | number | `0` | 0 … 50 | shifts the origin of the label to the right and down |

The label itself also remembers the chosen entry of the [label catalog](#label-catalog): `stockId` (its ID) and `stockName` (its name when it was chosen, so the label names it even without that catalog).

Version 2 adds the page layout (`layout`: labels across and down, gaps, margins, corner radius), the media (`paper`: roll or sheet, paper format), variable length, cutter, print mode, background, printer binding (`printer`, including opaque driver data from an import), own ZPL before and after the label (`zplBefore`, `zplAfter`) and job options (`print`: copies, store/recall, duplex, batches). The ZPL output prints all of them; the other printer languages and raster printing print only what [Limitations › Printer languages](limitations.md#printer-languages-raster-printing-and-devices) lists and refuse the rest ("… is not printed in this version yet"). Settings that do not change the printout (display unit, printer binding, job name, the corner radius of the layout) never stop printing.

Plakette prints `setup.printer.language` (`zpl`, `epl2`, `cpcl`, `tspl`, `dpl`, `sbpl`, `raster`; version 3 adds `jscript` for cab JScript, `brotherQl` for Brother QL raster and `brotherPt` for Brother P-touch raster – see [Versions](#versions)) and, for raster printing, `layout`, `paper` and `print.duplex`/`print.rotateBack` with the back page of the label. `setup.printer.wholeLabelAsGraphic` (default `false`) prints the whole label as one graphic. Driver settings chosen in the designer are stored in `setup.printer.driverData` with `driverDataFormat` `windows-devmode` (Base64 DEVMODE) or `cups-options` (Base64 of `name=value` lines). A prompt variable can have `serialInput` (port settings and receive rules for a scale or scanner).

## Objects

Every element of `items` has a `type` and the common properties:

| Property | Type | Default | Meaning |
|---|---|---|---|
| `type` | text | – (required) | `text`, `barcode`, `line`, `rectangle`, `ellipse`, `image`; new in version 2: `textBox`, `richText`, `arcText`, `inverse`, `polygon`, `symbol`, `tracingImage`, `group`, `table`, `rfid`, `nfc` |
| `id` | text | new | text, unique in the label including all pages, groups and tables (not case-sensitive); Plakette creates 8 lowercase hexadecimal characters; a missing, empty or duplicate id gets a new one when loading, any other text is kept |
| `name` | text | `""` | name in the designer; empty is shown as e.g. *Text 1* |
| `x`, `y` | number | `0` | position in mm (see above), −10,000 … 10,000 |
| `description` | text | `""` | free text |
| `angle` | number | `0` | rotation clockwise in degrees |
| `anchor` | text | `topLeft` | anchor point (9 points, see above) |
| `relativeX`, `relativeY` | object | missing | relative position (see above) |
| `layerId` | text | missing | layer on the page; missing = the bottom layer |
| `visible` | boolean | `true` | `false`: not in the designer, preview or print, and not a reference for relative positions |
| `printable` | boolean | `true` | `false`: shown in the designer, never printed, still a reference |
| `locked` | boolean | `false` | cannot be moved in the designer |
| `condition` | object | missing | shown and printed only if the condition holds (`left`, `operator`, `right` with placeholders, or a `formula`) |
| `printMode` | text | `auto` | `auto` (printer element where it prints like the preview), `alwaysElement`, `alwaysGraphic` |
| `inverted` | boolean | `false` | printed inverted – black and white swapped in the object's area (ZPL `^FR`) |
| `color` | text | missing | colour `#RRGGBB` or `#AARRGGBB`; missing = black |
| `rules`, `sampleValue`, `keepAspectRatio`, `clip`, `fieldZpl` | | missing | content rules (allowed characters, length, content mask), sample value for the designer, keep aspect ratio, clipping polygon, own ZPL for the field |

The tables below list the properties of the object types of Plakette 0.1. All properties of the new types are in the schema. **What Plakette does not draw yet** – a new object type, or a property with a value other than its default that the preview and printing do not handle yet (for example a printer font P–V, a barcode type that is not encoded yet) – is shown as an error on the object (*The property “…” is not shown in this version yet.*) and the label is not printed, rather than leaving it out silently. Groups, layers, visibility, conditions, anchor points and relative positions are already evaluated.

### `text`

| Property | Default | Range | Meaning |
|---|---|---|---|
| `content` | `"Text"` | | text with [placeholders](#placeholders); `\n` separates lines |
| `font` | `printer` | `printer`, `graphic` | a printer font (see `printerFont`), or a font drawn by Plakette and sent as a graphic |
| `printerFont` | missing | `0`, `A` … `H`, `P` … `V`, `GS`, `E:NAME.TTF` | printer font; missing = `0`. P–V and GS are not shown yet |
| `fontHeightMm` | `4` | 1 … 100 | character height in mm (the designer also shows points, 1 pt = 25.4/72 mm) |
| `fontWidthMm` | missing | 1 … 100 | character width in mm; missing = the same as the height (printer font) or the natural width (graphic font) |
| `fontScalePercent` | `100` | 0.01 … 1000 | width factor in per cent (100 = normal, 200 = twice as wide), applied to `fontWidthMm` or, without it, to the height (printer font) or the natural width (graphic font); “reset scaling” = 100 |
| `fontFamily` | missing | | graphic font only: an installed font family; missing = Inter (built in) |
| `bold`, `italic`, `underline`, `strikeout` | `false` | | styles; with a printer font the text goes as a graphic |
| `characterSpacingMm` | `0` | −100 … 100 | extra space in **millimetres** between characters, added to the font's own spacing (convert points × 25.4/72, or per cent of the font size × `fontHeightMm`/100) |
| `lineSpacingMm` | `0` | −100 … 100 | extra space in **millimetres** between lines, added to the line height of the font (same conversions) |
| `mirror`, `rightToLeft`, `stacked` | `false` | | mirrored horizontally, paragraph from right to left (with text shaping), one character per line |
| `boxWidthMm` | missing | 0.1 … 400 | width of a text box; missing = one line, as wide as the content |
| `maxLines` | `1` | 1 … 99 | lines in the text box; text beyond them is cut off |
| `alignment` | `left` | `left`, `center`, `right`, `justify` | alignment in the text box (and of stacked characters) |
| `autoFit` | `none` | `none`, `fontSize`, `fontScale` | auto-fit in the text box (`height` only for text fields) |
| `autoFitMinFontMm` | missing | 1 … 100 | smallest height for auto-fit; missing = 1.4 mm (4 pt) |
| `autoFitMinScalePercent` | `10` | 1 … 100 | narrowest width for auto-fit in per cent of the set width |

The text field (`textBox`) has the same font properties, plus `widthMm`, `heightMm`, `autoFit` (also `height`), `autoFitMinFontMm`, `autoFitMaxFontMm` (missing = `fontHeightMm`), `autoFitMinScalePercent` and `autoFitMaxScalePercent` (per cent of the height), `ignoreOverflow`, `sizeGroup` and the contours `contourLeft`/`contourRight` with their cut-out sizes in mm.

### `barcode`

| Property | Default | Range | Meaning |
|---|---|---|---|
| `symbology` | `code128` | see below | barcode type |
| `content` | `"12345678"` | | content with [placeholders](#placeholders) |
| `moduleWidthDots` | `2` | 1 … 10 | width of the narrowest bar in **printer dots**; for 2D codes the module size |
| `heightMm` | `15` | 1 … 500 | bar height of 1D barcodes (2D codes get their size from the content) |
| `humanReadable` | `below` | `below`, `above`, `none`, `floatingAbove`, `floatingBelow` | the human-readable line of 1D barcodes (floating: outside the object's size) |
| `checkDigit` | `false` | | include the optional check digit (Code 39, Interleaved 2 of 5, Codabar, MSI); Interleaved 2 of 5 then needs an odd number of digits; for GS1 types it completes missing check digits of the keys |
| `ratio` | `3` | 2.0 … 3.0 | wide to narrow bars (Code 39 and its variants, Interleaved 2 of 5, ITF-14/16, Codabar, MSI, Plessey) |
| `qrErrorCorrection` | `m` | `l`, `m`, `q`, `h` | QR code error correction (about 7, 15, 25, 30 %) |

`symbology`: `code128`, `gs1_128`, `code39`, `code93`, `ean13`, `ean8`, `upcA`, `upcE`, `interleaved2of5`, `codabar`, `qrCode`, `dataMatrix`, `gs1DataMatrix`, `pdf417`, `aztec`. The content rules per type are in the [README](../README.md#barcodes); invalid content is not changed when loading, it is reported as an error on the object.

Version 2 adds the types `code128A`, `code128B`, `code128C`, `code32`, `code39FullAscii`, `code39TriOptic`, `dun14`, `ean14`, `itf14`, `itf16`, `sscc`, `sscc18`, `upcCaseCode`, `bookland`, `ean13Plus2`, `ean13Plus5`, `ean8Plus2`, `ean8Plus5`, `upcAPlus2`, `upcAPlus5`, `upcEPlus2`, `upcEPlus5`, `msi`, `plessey`, `anker`, `intelligentMail`, `gs1DataBar`, `gs1DataBarExpandedStacked`, `gs1QrCode`, `microQrCode`, `microPdf417`, `maxiCode`, `gs1DigitalLinkQr`, `gs1DigitalLinkDataMatrix`, `postnet`, `planet`, `royalMail4State`, `kix`, `pharmacode`, `bc412`, `codablockF`, `gridMatrix`, `upcE1`, and the options `spaceCorrectionDots`, `quietZones`, `descenderBars`, `humanReadableAlignment`, `humanReadableFont`, `humanReadableAutoScale`, `checkDigitProvided`, `checkDigitInText`, `checkDigitAlgorithm` (`mod10`, `luhn`, `mod1010`, `mod11`, `mod1110`, `mod43`, `mod16`, `mod7`, `crc`), `mirrorHorizontal`, `mirrorVertical`, `codePage`, `bearerBar`, `bearerBarThickness`, `interCharacterGap`, `showStartStop`, `quietZoneMarkers`, `upcENumberSystem`, `code128Mode`, `addOn`, the QR, Data Matrix, PDF417, MicroPDF417, Aztec, MaxiCode and DataBar settings and `tildeEscapes` (2D codes: `~dNNN`, `~xHH`, `~eNNNNNN`, `~~`). `humanReadable` also takes `floatingAbove` and `floatingBelow`. Ranges and defaults are in the schema; what is not printed yet is in [Limitations › Barcodes](limitations.md#barcodes).

### `line`, `rectangle`, `ellipse`

| Property | Default | Applies to | Meaning |
|---|---|---|---|
| `lengthMm` | `30` | line | length; lines are horizontal at `angle` 0, vertical at 90 or 270, oblique at other angles (the two end points follow from position, length and angle) |
| `widthMm`, `heightMm` | `30` × `20` (rectangle), `20` × `20` (ellipse) | rectangle, ellipse | size; an ellipse with equal sides is a circle |
| `thicknessMm` | `0.5` | all three | line thickness |
| `fillStyle` | `none` | rectangle, ellipse | `none`, `solid` (Plakette 0.1 `filled`; with `inverted` a filled rectangle becomes an inverting area), and hatches, grey tones and `erase` (not drawn yet) |
| `outlineStyle` | `solid` | rectangle, ellipse | `solid`, `none`, `dotted`, `dashed` … (only `solid` is drawn yet) |
| `rounding` | `0` | rectangle | corner rounding 0 … 8 |

All sizes and thicknesses are brought into 0.1 … 1000 mm when loading.

### `image`

| Property | Default | Range | Meaning |
|---|---|---|---|
| `imageBase64` | `""` | | the image file as Base64 (Plakette 0.1); takes precedence over `assetId` and `path` |
| `assetId` | `null` | | id of an embedded file in `assets` (SHA-256 of the data); what the designer writes |
| `path` | `null` | | linked file, absolute or relative to the folder of the label file; with placeholders (e.g. `{Image}`) the value of the data source is a path, Base64 or a `data:` URI |
| `originalFileName`, `originalWidthMm`, `originalHeightMm` | `null` | | file name and natural size when the picture was inserted |
| `widthMm`, `heightMm` | `30` × `30` | 0.1 … 1000 | the frame |
| `fit` | `stretch` | `stretch`, `keepOriginal`, `proportional`, `proportionalFill`, `tile` | how the picture lies in the frame; with `keepOriginal` the anchor point decides where |
| `clipToFrame` | `true` | | crop to the frame; `false` lets `keepOriginal` and `proportionalFill` grow the object to the picture |
| `clipContours` | `null` | | further clip polygons in mm relative to the unrotated object (rule "nonzero") |
| `threshold` | `128` | 0 … 255 | pixels darker than this become black |
| `ditherMode` | `floydSteinberg` | `floydSteinberg`, `threshold`, `ordered`, `auto` | conversion to 1 bit; `auto` chooses threshold for line art and Floyd–Steinberg for photos |
| `mirrorHorizontal`, `mirrorVertical` | `false` | | mirror |
| `colorize` | `false` | | every non-white pixel takes the object's `color` (black if none) |
| `page` | `1` | 1 … 9999 | page of a TIFF or PDF file |
| `storeInPrinter` | `null` | `ram`, `flash`, `card` | send once per job with `~DG` and recall with `^XG` instead of `^GFA` with every label |

Formats: PNG, JPEG, BMP/DIB/RLE, GIF, TIFF, WebP, ICO/CUR, PCX, PSD/PSB, Targa, PNM/PAM, JPEG 2000, raw G3 fax, SVG/SVGZ, PDF, EMF/WMF (Windows only). Embedded pictures are stored once in `assets`, so a `.plakette` file needs no other files. The background (`setup.background`) has the same picture fields (`imageBase64`, `assetId`, `imagePath`, `page`, `ditherMode`, `threshold`, mirroring, `colorize` with `imageColor`) plus `color` (material colour, designer only), `fit` (`center`, `fit`, `stretch`, `tile`), `rotation` (0/90/180/270) and `print`.

## Variables

Every element of `variables` has a `type` (`prompt`, `counter`, `datetime`; new in version 2: `constant`, `special`, `global`), a `name` and a `description` (free text, default `""`). Names start with a letter or `_`, followed by letters, digits or `_`, at most 50 characters, and must be unique regardless of case. An invalid name is **not** repaired when loading – placeholders refer to it – but reported as an error when printing.

| Type | Property | Default | Range | Meaning |
|---|---|---|---|---|
| all | `allowed`, `maxLength`, `minLength`, `fixedLength`, `minimum`, `maximum`, `prefix`, `suffix`, `padding`, `padCharacter`, `multiline`, `culture`, `rememberLastValue`, `sampleValue` | | | common rules and output (new in version 2; `allowed` and `maxLength` as in Plakette 0.1) |
| `prompt` | `prompt` | `""` | | question when printing; empty = the name |
| | `defaultValue` | `""` | | value when nothing is entered |
| | `required` | `false` | | an empty input (or only spaces) is an error |
| | `maxLength` | missing | 1 … 4000 | maximum number of characters; missing = no limit |
| | `allowed` | `any` | `any`, `digits`, `alphanumeric` | allowed characters (digits = ASCII 0–9) |
| `counter` | `start` | `1` | 64-bit integer | first value |
| | `step` | `1` | not 0 (0 becomes 1) | added per value, may be negative |
| | `repeatEach` | `1` | ≥ 1 | each value applies to this many labels |
| | `digits` | `0` | 0 … 20 | pad with leading zeros to this many digits; 0 = no padding |
| | `promptForStart` | `false` | | ask for the start value when printing (`--start` on the command line) |
| `datetime` | `format` | `"dd.MM.yyyy"` | empty becomes the default | .NET date and time format pattern, e.g. `yyyy-MM-dd HH:mm` |
| | `offsetDays` | `0` | −36500 … 36500 | days added to the moment of the job |

Version 2 adds data types, input and output formats, choices, counter modes and rollover, more date offsets, printer counter and printer clock; see the schema. The data engine evaluates every variable type, property and function; a value that cannot be computed is an error on the object, and the label is not printed.

The counter value of label *i* (counted from 0 in the job) is `start + step × (i ÷ repeatEach)`, rounded down; a value outside the 64-bit range is an error, never a wrap-around. A date is formatted with the regional format of the computer that prints; all labels of a job use the moment the job started.

## Data sources

Variables, functions and databases share one set of names (unique regardless of case). **Functions** (`concatenate`, `substring`, `linear`, `dateOffset`, `gs1`, `hibc`, `mh10`, `transferSyntax`, `nfc`, `formula`, `fileLink`, `objectLink`, `maxiCode`, `intelligentMail`, `epc`) take their inputs as text with placeholders. **Databases** describe the connection without secrets: files relative to the label, server, DSN and user name may be stored, passwords never (`authentication`: `none`, `integrated`, `prompt`, `credentialStore`); a connection parameter that looks like a password is reported as an error. `needsReconnect` marks a database whose connection has to be set up again, for example after an import; it is not opened until the connection is chosen again. `savedSource` (`{ "id": "ds-…", "name": "Article database" }`) refers to a [saved data source](#saved-data-sources): if it exists on the computer (by `id`, otherwise by `name`, regardless of case), its `kind`, `connection` and `textFile` are used and the ones in the label are only the copy for other computers; without it the copy applies. Files without `savedSource` work exactly as before; older Plakette versions keep the reference as an unknown field and use the copy, so the format version stays 2. Functions and databases are evaluated (see [Using › Databases](usage.md#databases)).

A database reads one table (or its own `query`); `tables[0].fields` are its fields, `column` names the column in the source (`#1`, `#2` … for text files without header row), `offset`/`width` cut fixed-width text. `textFile.codePage` (e.g. `850`) overrides `encoding`, `connection.timeoutSeconds` (1–600) overrides the time limits, `field.nativeType` only records the type the driver reported, and `filter.logic` may be `and`, `or` or `xor` (with `negate`: NAND, NOR, XNOR). Filter values and query parameters are passed as parameters, never inserted into the SQL text.

Data sources can be exchanged between labels as `.plakette-data` (variables and functions in the same form as here, schema `docs/schema/plakette-data-1.schema.json`); print values as `.plakette-values` (schema `docs/schema/plakette-values-1.schema.json`) – see [Export and exchange](export.md).

## Placeholders

### Saved data sources

The page *Data sources* stores the data sources of a user in `datenquellen.json` next to the settings file (Windows `%LocalAppData%\Plakette`, Linux `~/.config/plakette`, macOS `~/Library/Application Support/Plakette`; on Linux and macOS readable only by the user). A template library may contain a file of the same name, and the setting `DataSourcesFile` (policy `dataSources.file`) names a company file; both are only read. Schema: [`schema/plakette-datasources-1.schema.json`](schema/plakette-datasources-1.schema.json).

```text
{
  "plaketteDataSources": 1,
  "dataSources": [
    {
      "id": "ds-3f2a9c41b0e7",          stays the same when the data source is renamed
      "name": "Article database",        unique regardless of case, at most 80 characters
      "description": "…",
      "definition": { … }                a database as in a label (no password; relative file paths count from the folder of the file)
    }
  ]
}
```

`definition.name` is the name of the fields in labels (`{Articles.Number}`). Unknown fields are kept. A shared file written by hand may leave out `id`; the data source then gets one derived from the file and the name.

`{Name}` in the `content` of a `text` or `barcode` stands for the value of the data source *Name* (not case-sensitive); `{Database.Field}` stands for a database field. `{{` and `}}` are literal braces. An unknown name, an empty `{}`, an unclosed `{` or a single `}` is an error on the object; such a label is not printed.

## Versions

- `formatVersion` is the version of the format; Plakette reads versions 1, 2 and 3. It writes the **lowest version the file needs**: `3` only when a label binds a printer language that needs version 3 – `setup.printer.language` **or** one of `setup.alternativePrinters[].language` is `jscript`, `brotherQl` or `brotherPt` – otherwise `2`. The version is written as an integer; when reading, `2.0` and `"2"` are accepted too. Removing the last such binding writes version 2 again. A value that is not a number (such as `"NaN"`, `true` or `null`) makes the file unreadable (*unexpected value at $.formatVersion*). Without `formatVersion`, a file with `labels` counts as version 2, otherwise as version 1.
- **Version 1** (Plakette 0.1) is converted when it is read, without loss: `setup`, `variables`, `items` and `description` move into the first label (`labels[0]`, objects on its front body page), `rotation` becomes `angle` in degrees, `filled` becomes `fillStyle`, `dither` becomes `ditherMode`. Unknown properties stay where they were. Error messages for a version 1 file name the position in that file (e.g. `$.items[0].fontHeightMm`). Saving writes version 2 (or 3, see above).
- **Version 2 → 3** needs no conversion: version 3 only adds the values `jscript`, `brotherQl` and `brotherPt` of the printer language. The conversion runs as a chain 1 → 2 → 3.
- **Plakette 0.2 and version 3:** Plakette 0.2 refuses a version 3 file with *The label was created with a newer version of Plakette …* instead of printing it as ZPL. Because only files that bind cab JScript, Brother QL raster or Brother P-touch raster get version 3, all other files made with Plakette 0.3 stay readable for Plakette 0.2. `plakette migrieren`/`migrate` (library migration) only rewrites a file whose version is lower than the one it needs; a version 2 file without a new printer language stays byte for byte as it is (no `.v2.bak`).
- **Printer language a version does not know:** an unknown number or text in `setup.printer.language` or `setup.alternativePrinters[].language` is **not** replaced by ZPL. It stays in the label as an unknown value and is written back exactly as it was read (a number as the number, a text as the same text), so a later Plakette that knows the language still finds the binding; the validation reports it (`setup.printer.language`), and printing refuses the label. Saving such a file writes the highest version this Plakette reads (3), so that Plakette 0.2 refuses it instead of printing it as ZPL. `null` and an empty text are not unknown: as in Plakette 0.2 they mean the default `zpl`, so such a file prints as ZPL and is saved as version 2 (without the property).
- A file with a **higher** version (4 or more) is refused with a message (*The label was created with a newer version of Plakette …*), so an older Plakette never prints a label it does not fully understand.
- **Missing** properties get their default; values outside their range are brought into it, and an enumeration value that Plakette does not know – a number outside the defined values, `null`, or an **unknown text** such as a barcode type or media type that only a later version knows – becomes the default of that property (except the printer language, see above); the rest of the file is read as usual. Enumeration texts are read without regard to case.
- **Unknown properties** – at any level – are kept and written back when saving, so a file from a later version with additional fields keeps them when edited. This includes properties whose name starts with `$` (such as `$comment`). Importers may store raw data of the source in properties starting with `x-`.
- An **unknown `type`** of an object, variable or function is an error: new kinds come only with a new format version.
- After loading, Plakette can check the rules of the format (references to layers, objects and data sources, loops in relative positions and functions, required values); a file with findings still opens, the findings are shown on the objects.

## Label catalog

The label catalog (built-in entries, company catalog, own entries, import and export) uses its own small, open JSON format – UTF-8, two spaces of indentation, `\n` line ends, comments and trailing commas allowed when reading, at most 16 MB and 20,000 entries:

```json
{
  "format": "plakette-label-catalog",
  "version": 1,
  "name": "ACME internal",
  "stocks": [
    {
      "id": "acme.shelf.90x30",
      "name": "Shelf 90 × 30",
      "family": "shelf",
      "manufacturer": "ACME",
      "partNumber": "R-90-30",
      "description": "Removable adhesive",
      "flags": ["thermalTransfer", "shelf"],
      "widthMm": 90,
      "heightMm": 30,
      "columns": 2,
      "horizontalGapMm": 3,
      "marginLeftMm": 1.5,
      "marginRightMm": 1.5
    }
  ]
}
```

| Property | Default | Meaning |
|---|---|---|
| `id` | – (required) | unique in the catalog; built-in entries start with `plakette.` |
| `name` | `""` | name; empty = the size (“100 × 50 mm”, with “· 3 × 8” for several labels); unique per family and manufacturer |
| `family`, `manufacturer`, `partNumber`, `title`, `description`, `author`, `flags` | empty | material family (built-in keys `roll`, `rollInch`, `shipping`, `lab`, `shelf`, `continuous`, `receipt`, `sheetA4`, `sheetLetter` are translated, other texts shown as they are), manufacturer or supplier, part number, title, description, author, properties (built-in keys such as `tube`, `freezer`, `directThermal` are translated) |
| `unit` | `millimeter` | unit in which the entry is shown; the values are always millimetres |
| `widthMm`, `heightMm` | `100`, `50` | size of one label |
| `media` | `gap` | `gap`, `continuous`, `blackMark` |
| `dpi` | missing | recommended resolution (203, 300, 600); taken over only when the label is not bound to a printer |
| `paper`, `paperFormat`, `paperWidthMm`, `paperHeightMm`, `orientation` | `roll`, missing, missing, missing, `portrait` | roll or sheet (`sheet` needs width and height), paper format name |
| `marginLeftMm`, `marginTopMm`, `marginRightMm`, `marginBottomMm` | `0` | margins (on a sheet, right and bottom result from the paper size) |
| `columns`, `rows`, `horizontalGapMm`, `verticalGapMm`, `order`, `startCorner` | `1`, `1`, `0`, `0`, `horizontal`, `topLeft` | labels across and down, gaps, processing order |
| `cornerRadiusXMm`, `cornerRadiusYMm` | `0` | rounded corners (at most half the width or height) |
| `rotate180`, `printOffsetXMm`, `printOffsetYMm` | `false`, missing, missing | printed turned by 180°, origin shift (`^LH`) |
| `printer`, `background`, `inventory` | missing | driver, device, port, default quantity, default printer, opaque settings, pages; background picture (embed, print, fit, path, data, rotation); stock on the roll, minimum quantity and its action – kept and shown, but not applied |

Defaults are not written. Unknown properties (also `x-…` and `$comment`) are kept on every level. An entry with a missing ID, a size outside 5 … 400 × 5 … 1000 mm, 0 or more than 100 labels across or down, negative margins, gaps or radii, a print offset outside 0 … 50 mm or a sheet without paper size is skipped with a message; a file with another `format` or a higher `version` is refused. Choosing an entry for a label sets its size, media, layout, paper, rotation and offsets, and stores `stockId` and `stockName` in the label.

## Example

A 100 × 50 mm label with a prompt, a counter and a date (three objects; properties with their default are left out):

```json
{
  "formatVersion": 2,
  "labels": [
    {
      "description": "Shipping label",
      "variables": [
        { "type": "prompt", "name": "Customer", "maxLength": 40, "prompt": "Customer name", "defaultValue": "Sample Ltd", "required": true },
        { "type": "counter", "name": "Serial", "digits": 4, "promptForStart": true },
        { "type": "datetime", "name": "Date", "format": "yyyy-MM-dd" }
      ],
      "pages": [
        {
          "items": [
            { "type": "rectangle", "id": "1a2b3c4d", "name": "Frame", "x": 1, "y": 1, "widthMm": 98, "heightMm": 48, "thicknessMm": 0.4, "rounding": 2 },
            { "type": "text", "id": "3c4d5e6f", "name": "Serial", "x": 5, "y": 12, "content": "No. {Serial} · {Date}", "fontHeightMm": 3.5 },
            { "type": "barcode", "id": "4d5e6f70", "name": "Barcode", "x": 5, "y": 20, "content": "LS-{Serial}", "heightMm": 12 }
          ]
        }
      ]
    }
  ]
}
```

Plakette writes each property on its own line; the example is compacted for reading. The ZPL Plakette makes of it is shown in [ZPL output › Example](zpl-output.md#example).

---

<p align="center"><sub>
<a href="installation.md">Installation</a> · <a href="usage.md">Using the app</a> · <a href="command-line.md">Command line</a> · <a href="settings.md">Settings</a> · <b>File format</b> · <a href="zpl-output.md">ZPL output</a> · <a href="how-it-works.md">How it works</a> · <a href="data-and-privacy.md">Data &amp; privacy</a> · <a href="limitations.md">Limitations</a> · <a href="development.md">Development</a><br>
<a href="../README.md">← Back to Plakette</a>
</sub></p>
