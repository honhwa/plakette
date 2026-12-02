# Symbols

The *Symbol* object draws a vector symbol from Plakette's built-in library (`library` and `symbolId` in the file). Every symbol lies in a 100 × 100 field and is fitted proportionally and centred into the object's frame; it prints as a graphic (`^GFA` in ZPL, part of the label image in every other printer language) in the object's colour (dark colours black, light colours white).

## Symbol library in the designer

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/symbol-library-dark.png">
  <img alt="The window “Insert symbol”: a search field, on the left the categories with their number of symbols (Electrical and IT chosen), on the right the symbols as tiles – plug, socket outlet, network port (marked), Wi-Fi, USB plug, optical fibre, server, earth, fuse, battery, power on/off, electricity, monitor, light bulb; below the marked symbol large with its name, “Size (mm)” 9 with the hint that 9 mm is suggested for a 60 × 12 mm label, “Appearance” Black or White on black area, the note that the symbols are not standardised signs, and Insert and Cancel." src="assets/screenshots/symbol-library-light.png" width="900">
</picture>

*Symbol* in the toolbox, in *Insert*, in the command palette and in the context menu of the work surface opens the **symbol library** (since 0.3): a search field, the categories on the left (*All symbols*, *Warning and safety*, *GHS hazard pictograms*, *Electrical and IT*, *Arrows*, *Packaging (handling)*, *Marks (check, info)*, *Recycling*, *Tools*, *Building and rooms*, *Communication*, each with its number of symbols) and the symbols as tiles with a preview and their name.

- **Search** finds a symbol by its name in any of the five languages of Plakette, by the name of its category and by its id, without regard to case and accents (*Stecker*, *plug*, *enchufe*, *fiche* and *插头* all find the plug; *gluhlampe* finds *Glühlampe*). Several words must all match. A search always looks in all categories.
- **Size (mm)** is the edge length of the square. It is suggested from the label: 15 mm, or three quarters of the shorter edge of a narrow label (9 mm on a 12-mm tape, 4.5 mm on a 6-mm tape).
- **Appearance**: *Black* inserts the symbol alone. *White on black area* inserts a group of a black filled rectangle (slightly rounded corners) and the symbol on it, inverted (`^FR`, 12 % margin); it prints the same in every printer language.
- <kbd>↓</kbd> in the search field moves into the symbols, <kbd>Enter</kbd> or a double click inserts the marked symbol in the middle of the label (one step that *Undo* takes back), <kbd>Esc</kbd> cancels. The library remembers the last category and appearance while Plakette runs.
- ***Choose symbol …*** in the property card of a symbol opens the library to swap the symbol; position, size, colour and the other settings stay.

The symbols are drawn with the same two line widths (8 and 6 units of the 100 × 100 field, a white gap of 16 where a bar crosses a motif), so they look equally strong next to each other and even at 4 mm on a 6-mm tape at 180 dpi keep lines about 2.3 printer dots and inner details about 1.7 printer dots wide. Very small symbols still lose fine details; see [limitations](limitations.md).

All symbols were drawn for Plakette and are part of Plakette under the MIT licence. No artwork files from other programs, standards bodies or symbol collections were copied.

- **GHS hazard pictograms**: own, simplified drawings of the motifs of the UN Globally Harmonized System (GHS). The official pictograms have a red diamond border; Plakette draws it black because label printers print in one colour. Where a regulation requires the official pictogram (size, red border on colour printers), check the printed label against it.
- **Arrows, recycling, packaging**: own drawings of generic motifs. They are not copies of standardised symbols (for example ISO 780 or ISO 7000); where a standard symbol is required, check the printed label against the standard.
- **Warning and safety** (since 0.3): own designs of general motifs (triangle, ring with bar, full disc). They are **not** safety signs that conform to ISO 7010 and use no colours; where a regulation requires a safety sign, use the standardised sign and check the printed label against it. *Not in household waste* is an own drawing of a crossed-out bin, not the marking of EN 50419.
- **Electrical and IT, marks, tools, building and rooms, communication** (since 0.3): own drawings of everyday motifs. No logos or trademarks (for example no USB or Bluetooth logo: *USB plug* shows a plug).

| Library (`library`) | Symbol (`symbolId`) | Motif | Origin and licence |
|---|---|---|---|
| `ghs` | `ghs01` | Exploding bomb | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs02` | Flame | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs03` | Flame over circle | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs04` | Gas cylinder | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs05` | Corrosion | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs06` | Skull and crossbones | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs07` | Exclamation mark | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs08` | Health hazard | own simplified drawing of the GHS motif, MIT |
| `ghs` | `ghs09` | Environment | own simplified drawing of the GHS motif, MIT |
| `arrows` | `arrow-up`, `arrow-right`, `arrow-down`, `arrow-left` | Arrow | own drawing, MIT |
| `arrows` | `arrow-up-down`, `arrow-left-right` | Double arrow | own drawing, MIT |
| `recycling` | `recycling` | Three arrows in a loop | own drawing, MIT |
| `packaging` | `fragile` | Glass with a crack | own drawing, MIT |
| `packaging` | `this-way-up` | Two arrows up over a bar | own drawing, MIT |
| `packaging` | `keep-dry` | Umbrella with rain drops | own drawing, MIT |
| `safety` | `warning-general` | General warning | own drawing, MIT |
| `safety` | `warning-voltage` | Electrical voltage | own drawing, MIT |
| `safety` | `warning-hot` | Hot surface | own drawing, MIT |
| `safety` | `warning-laser` | Laser beam | own drawing, MIT |
| `safety` | `warning-crush` | Crushing hazard (hand) | own drawing, MIT |
| `safety` | `warning-magnet` | Magnetic field | own drawing, MIT |
| `safety` | `prohibited` | Prohibited | own drawing, MIT |
| `safety` | `no-touching` | Do not touch | own drawing, MIT |
| `safety` | `read-manual` | Read the instructions | own drawing, MIT |
| `safety` | `wear-goggles` | Wear safety goggles | own drawing, MIT |
| `electrical` | `plug` | Plug | own drawing, MIT |
| `electrical` | `socket` | Socket outlet | own drawing, MIT |
| `electrical` | `network-port` | Network port (LAN) | own drawing, MIT |
| `electrical` | `wifi` | Wi-Fi | own drawing, MIT |
| `electrical` | `usb` | USB plug | own drawing, MIT |
| `electrical` | `fiber-optic` | Optical fibre | own drawing, MIT |
| `electrical` | `server` | Server | own drawing, MIT |
| `electrical` | `earth` | Earth (ground) | own drawing, MIT |
| `electrical` | `fuse` | Fuse | own drawing, MIT |
| `electrical` | `battery` | Battery | own drawing, MIT |
| `electrical` | `power` | Power on/off | own drawing, MIT |
| `electrical` | `lightning` | Electricity (lightning bolt) | own drawing, MIT |
| `electrical` | `monitor` | Monitor | own drawing, MIT |
| `electrical` | `light-bulb` | Light bulb | own drawing, MIT |
| `arrows` | `arrow-up-right` | Arrow up right | own drawing, MIT |
| `arrows` | `arrow-down-right` | Arrow down right | own drawing, MIT |
| `arrows` | `arrow-down-left` | Arrow down left | own drawing, MIT |
| `arrows` | `arrow-up-left` | Arrow up left | own drawing, MIT |
| `arrows` | `rotate-right` | Turn clockwise | own drawing, MIT |
| `arrows` | `rotate-left` | Turn anticlockwise | own drawing, MIT |
| `packaging` | `do-not-stack` | Do not stack | own drawing, MIT |
| `packaging` | `keep-from-heat` | Keep away from heat | own drawing, MIT |
| `packaging` | `no-hooks` | Do not use hooks | own drawing, MIT |
| `packaging` | `temperature-limit` | Temperature limits | own drawing, MIT |
| `marks` | `check` | Check mark | own drawing, MIT |
| `marks` | `check-circle` | Check mark in circle | own drawing, MIT |
| `marks` | `cross` | Cross | own drawing, MIT |
| `marks` | `cross-circle` | Cross in circle | own drawing, MIT |
| `marks` | `info` | Information | own drawing, MIT |
| `marks` | `question` | Question mark | own drawing, MIT |
| `marks` | `attention` | Attention (exclamation mark) | own drawing, MIT |
| `marks` | `plus-circle` | Plus in circle | own drawing, MIT |
| `marks` | `star` | Star | own drawing, MIT |
| `marks` | `flag` | Flag | own drawing, MIT |
| `recycling` | `waste-bin` | Waste bin | own drawing, MIT |
| `recycling` | `no-household-waste` | Not in household waste | own drawing, MIT |
| `recycling` | `compost` | Compostable (leaf) | own drawing, MIT |
| `tools` | `wrench` | Spanner (wrench) | own drawing, MIT |
| `tools` | `screwdriver` | Screwdriver | own drawing, MIT |
| `tools` | `hammer` | Hammer | own drawing, MIT |
| `tools` | `gear` | Gear (settings) | own drawing, MIT |
| `tools` | `ruler` | Ruler | own drawing, MIT |
| `tools` | `toolbox` | Toolbox | own drawing, MIT |
| `building` | `house` | House | own drawing, MIT |
| `building` | `door` | Door | own drawing, MIT |
| `building` | `stairs` | Stairs | own drawing, MIT |
| `building` | `elevator` | Lift (elevator) | own drawing, MIT |
| `building` | `key` | Key | own drawing, MIT |
| `building` | `lock` | Locked (padlock) | own drawing, MIT |
| `building` | `lock-open` | Unlocked (padlock) | own drawing, MIT |
| `communication` | `phone` | Telephone | own drawing, MIT |
| `communication` | `mobile-phone` | Mobile phone | own drawing, MIT |
| `communication` | `mail` | Mail (envelope) | own drawing, MIT |
| `communication` | `at-sign` | At sign (e-mail) | own drawing, MIT |
| `communication` | `chat` | Speech bubble (chat) | own drawing, MIT |
| `communication` | `location` | Location (pin) | own drawing, MIT |
| `communication` | `clock` | Clock | own drawing, MIT |
| `communication` | `calendar` | Calendar | own drawing, MIT |
| `communication` | `globe` | Globe (web) | own drawing, MIT |
| `communication` | `person` | Person | own drawing, MIT |

The definitions (SVG path data) of the symbols of 0.2 are in `src/Plakette.Core/Rendering/Drawings/Symbols/SymbolLibrary.cs` (names `Object_Symbol_<id>` in `ObjectStrings`), those added in 0.3 in `src/Plakette.Core/Symbols/SymbolSet.cs` (names `Symbol_<id>` and categories `Symbol_Library_<library>` in `SymbolStrings`). A new symbol needs a name in all five languages, the line widths of `SymbolShapes` and a row in this table; the tests check that every symbol is drawn, stays in its field, is readable at 4 mm and 180 dpi and prints as the preview.
