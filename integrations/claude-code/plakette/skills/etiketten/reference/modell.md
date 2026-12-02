<!-- SPDX-License-Identifier: MIT -->
# The Plakette label model – reference

A summary of the `.plakette` file format for writing `label_edit` operations. The complete and binding description is
the JSON schema: `schema_get` (sections `overview`, `setup`, `item:<type>`, `variable:<type>`, `function:<type>`,
`database`) or the resource `plakette://schema/file`; the prose documentation is `plakette://docs/file-format`.
Properties with their default value are not stored; `null` in a merge patch resets a property to its default.

## File and label

```text
file:   formatVersion, labels[], forms[], assets[], protection
label:  id, name, description, setup, variables[], functions[], databases[], databaseLinks[], pages[]
page:   id, role (body, header, footer), side (front, back), layers[], items[]
```

- Tools address labels by index (`label`, 0 = the first) and pages by `page`: `main` (front body page, the default),
  `back`, `header`, `footer` or a page ID.
- Layers: the first lies at the bottom; inside a layer the items are drawn in list order. `order` moves an item
  (`front`, `back`, `forward`, `backward`). An item without `layerId` belongs to the bottom layer. A layer with
  `designOnly` is never printed.
- `formatVersion` is written by Plakette (2, or 3 when a label is bound to cab JScript, Brother QL or Brother P-touch). Do not set it.
- `protection` holds the check value of a password protection. A protected label is read-only for AI assistants.

## Setup (`op: "setup"`)

| Property | Default | Notes |
|---|---|---|
| `widthMm`, `heightMm` | 100 × 50 | 5 … 400 × 5 … 1000 mm |
| `dpi` | 203 | 203, 300 or 600 |
| `media` | `gap` | `gap`, `continuous`, `blackMark` |
| `darkness` | missing | 0 … 30; missing = the printer's setting |
| `speedIps` | missing | 1 … 14 inches per second |
| `rotate180` | `false` | print the whole label turned |
| `offsetXMm`, `offsetYMm` | 0 | shift of the origin |
| `printMode` | missing | `tearOff`, `peelOff`, `cutter`, `delayedCut`, `rewind`, `applicator`, `kiosk` |
| `printer` | missing | binding: `printerId`, `printerName`, `language` (`zpl`, `epl2`, `cpcl`, `tspl`, `dpl`, `sbpl`, `jscript`, `brotherQl`, `brotherPt`, `raster`), `wholeLabelAsGraphic` |
| `layout`, `paper`, `cutter`, `variableLength`, `background`, `print` | | sheets and rolls, cutter, receipts, background image, job options – see `schema_get setup` |

Custom printer code (`zplBefore`, `zplAfter`, `fieldZpl`) cannot be set by AI assistants (`operation.excluded`).

## Common item properties

| Property | Default | Notes |
|---|---|---|
| `type` | – | required, fixed after creation |
| `id` | new | unique in the label; leave it out in `add` |
| `name`, `description` | `""` | shown in the designer |
| `x`, `y` | 0 | anchor point in mm |
| `anchor` | `topLeft` | `topLeft`, `topCenter`, `topRight`, `middleLeft`, `center`, `middleRight`, `bottomLeft`, `bottomCenter`, `bottomRight` |
| `angle` | 0 | degrees clockwise; 90/180/270 are the quarter turns |
| `relativeX`, `relativeY` | missing | position relative to an edge of the label or another item |
| `visible`, `printable`, `locked` | `true`, `true`, `false` | `printable: false` = shown but never printed |
| `condition` | missing | `{left, operator, right}` (`equal`, `notEqual`, `empty`, `notEmpty`, `contains`, `notContains`) or `{formula}`; the item prints only when it holds |
| `inverted` | `false` | white on black in the item's area |
| `printMode` | `auto` | `auto`, `alwaysElement`, `alwaysGraphic` |
| `color` | missing | `#RRGGBB`; label printers print black only |

## Item types

**`text`** – one line or a box: `content` (with placeholders, `\n` for new lines), `font` (`printer` or `graphic`),
`printerFont` (`0`, `A`…`H`), `fontHeightMm` (default 4), `fontWidthMm`, `fontFamily` (graphic font; default Inter),
`bold`, `italic`, `underline`, `alignment` (`left`, `center`, `right`, `justify`), `boxWidthMm` and `maxLines` (text
box), `autoFit` (`none`, `fontSize`, `fontScale`) with `autoFitMinFontMm`.

**`textBox`** – text in a fixed frame: the font properties plus `widthMm`, `heightMm`, `autoFit` (also `height`),
`autoFitMinFontMm`, `autoFitMaxFontMm`.

**`richText`**, **`arcText`** – formatted text and text on an arc; see `schema_get item:richText` / `item:arcText`.

**`barcode`** – `symbology`, `content`, `moduleWidthDots` (narrowest bar or 2D module in printer dots, default 2),
`heightMm` (1D bar height, default 15), `humanReadable` (`below`, `above`, `none`, …), `checkDigit`,
`qrErrorCorrection` (`l`, `m`, `q`, `h`), `ratio`, `quietZones`. Common symbologies and their content:

| `symbology` | Content |
|---|---|
| `code128` | any ASCII text |
| `gs1_128`, `gs1DataMatrix`, `gs1QrCode` | application identifiers in parentheses: `(01)04012345678901(10)ABC` |
| `ean13`, `ean8` | 12 or 13, 7 or 8 digits (check digit added or verified) |
| `upcA`, `upcE` | 11 or 12, 6 to 8 digits |
| `code39` | A–Z, 0–9, `- . $ / + %` and space |
| `interleaved2of5`, `itf14` | digits |
| `qrCode`, `dataMatrix`, `pdf417`, `aztec`, `microQrCode` | any text |
| `sscc`, `sscc18` | 17 or 18 digits |

Invalid content (a wrong check digit, a letter in an EAN) is an error on the item and is never printed. All other
symbologies: `schema_get item:barcode`.

**`line`** – `lengthMm`, `thicknessMm`, `style`; horizontal at `angle` 0, vertical at 90.

**`rectangle`**, **`ellipse`** – `widthMm`, `heightMm`, `thicknessMm`, `fillStyle` (`none`, `solid`, …),
`outlineStyle`, `rounding` (rectangle, 0 … 8). An ellipse with equal sides is a circle.

**`polygon`** – `points` (mm), `closed`, `thicknessMm`, `fillStyle`, arrows.

**`image`** – `path` (a linked file, absolute or relative to the label file; placeholders allowed) or an embedded
`assetId`; `widthMm`, `heightMm`, `fit` (`stretch`, `keepOriginal`, `proportional`, `proportionalFill`, `tile`),
`ditherMode`, `threshold`. Embedded image data is never shown to AI assistants; images on other computers are only read
from trusted hosts.

**`symbol`** – a symbol of a built-in library (`library`, `symbolId`, `widthMm`, `heightMm`).

**`inverse`** – an area that inverts what lies below it (`widthMm`, `heightMm`).

**`group`** – `items` (children with positions relative to the group), `widthMm`, `heightMm`. Create groups with the
operation `group` (keeps the children in place), dissolve with `ungroup`.

**`table`** – `columns` (`widthMm`), `rows` (`heightMm`, `cells` with `item`, `columnSpan`, `rowSpan`),
`borderThicknessMm`, `cellPaddingMm`. Items in cells can only be changed with `update` of the table.

**`tracingImage`** (designer only, never printed), **`rfid`**, **`nfc`** – see the schema. Permanently locking RFID
memory is never allowed for AI assistants.

## Data sources

Variables, functions and databases share one name space per label (not case-sensitive). Names: a letter or `_`, then
letters, digits or `_`, at most 50 characters. `{Name}` in `content` (texts, barcodes, image paths) inserts the value.

| Variable `type` | Main properties |
|---|---|
| `prompt` | `prompt` (question at print time), `defaultValue`, `required`, `maxLength`, `allowed` (`any`, `digits`, `alphanumeric`), `choices` |
| `counter` | `start`, `step`, `repeatEach`, `digits` (leading zeros), `promptForStart` |
| `datetime` | `format` (.NET pattern, e.g. `yyyy-MM-dd`), `offsetDays`, `offsetMonths`, … |
| `constant` | `value` |
| `special` | `value`: a value Plakette supplies (e.g. `labelNumber`, `quantity`, `printerName`) – see `schema_get variable:special` |

All variables also take `prefix`, `suffix`, `padding`, `minLength`, `fixedLength`, `sampleValue`.

| Function `type` | Main properties |
|---|---|
| `concatenate` | `parts` (texts with placeholders), `separator`, `ignoreEmpty` |
| `substring` | `input`, `mode`, `offset`, `length`, `delimiter`, `fieldNumber` |
| `formula` | `expression` |
| `gs1` | `elements` (application identifiers and values), `output` |
| `dateOffset`, `linear`, `hibc`, `mh10`, `transferSyntax`, `fileLink`, `objectLink`, `maxiCode`, `epc`, `nfc` | see `schema_get function:<type>` |

**Databases** (`addDatabase`): `name`, `kind` (`csv`, `excel`, `access`, `odbc`, `sqlServer`, `sqlite`, `postgreSql`,
`mySql`, `oracle`, `dbase`), `connection` (`filePath` relative to the label, or `server`/`database`; never a password),
`tables[0].fields`. Fields are `{Database.Field}`. Without `ai.readData` assistants see only placeholders, never
records; with it, `record` (1 = first) in `label_preview` and `data_resolve` picks a row of the first database.

## Results you will see

- **Outline** (`label_get` view `outline`, also in `label_new`/`label_open`): per item `id`, `type`, `name`, position
  and bounds in mm, short content.
- **Findings** (`label_check`, `issues` of `label_edit`): `severity` (`error`, `warning`), `code`, `itemId`, `label`,
  `page`, `message`.
- **Shortened results:** results above 40,000 characters are shortened (`truncated: true` with `…Total` counts) or come
  in pages (`nextCursor` → `cursor`).
