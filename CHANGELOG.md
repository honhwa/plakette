# Changelog

All notable changes to Plakette. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), versions follow [Semantic Versioning](https://semver.org/). The release notes of each version are its section below.

## [Unreleased]

### Added

- **Saved data sources**: the new page *Data sources* (full view) sets up a database or list once – the database wizard with the new last step *Name and save* –, tests it (*Test connection* counts the records), shows its connection, sign-in, tables, fields, filter, sorting and search field, opens its records, copies and deletes it. Labels **refer** to a data source (`databases[].savedSource`) instead of copying it: a new server, path or user applies to every label at once; tables, fields, filter and selection stay those of the label. The label keeps a copy of the definition without a password, updated on every save, so it still works on other computers and when it is passed on. In the designer: *Databases › + › Saved data source*, *Save as data source* and *Remove reference to data source*; an empty database list points to the data sources. Passwords stay in the protected credential store only. Own data sources are kept in `datenquellen.json` next to the settings ([schema](docs/schema/plakette-datasources-1.schema.json)).
- **Print label from data source** on the page *Start* (and on the page *Data sources*): choose a data source and a label – recently used labels that use it first, others are connected to it for the print – and the page *Print* opens with the record browser to search, filter and choose the records. *New label with this data source* creates a label with a text object per field.
- **Shared data sources**: a `datenquellen.json` in a template library and the company file of the new setting `DataSourcesFile` (policy `dataSources.file`, also in the ADMX templates) offer data sources read only; servers and files on other computers of own data sources and company defaults count as confirmed.
- Command line: `data-sources` (`datenquellen`) lists the saved data sources, `--data-source [<database>=]<name>` (`--datenquelle`) connects a database of the label to one for a run; labels with a reference resolve it in `print`, `convert` and `check`. MCP: the read-only tool `datasource_list` with a ready database object for `label_edit`.

## [1.1.0] – 2026-12-03

### Added

- **Simple view** for occasional users: at a normal start Plakette asks *How would you like to use Plakette?* – *Simple* (design and print a label, just the essentials) or *Full* (all features) – until *Don't show again* is ticked; on the first start the question is also the welcome. The switch *Simple view* at the bottom left of the navigation and *Settings › Appearance › View* change it at once, without a restart. The simple view hides *Forms*, *Library* and *History*, the expert cards of the page *Start*, most Designer commands and tools, variables, databases, the live ZPL view, the label check list and the expert property cards, and the job options of the page *Print*; labels keep everything. A label that uses features of the full view shows a hint with *Show full view*. New settings `ViewMode` and `HideViewModePrompt` (policies `ui.viewMode`, `ui.hideViewModePrompt`); existing settings files keep the full view.

## [1.0.0] – 2026-12-02

The first public version of Plakette: design labels on screen and print them on label printers in their own language, or on any printer through its system driver – on Windows, Linux and macOS.

### Added

- **Designer** – what you see is what is printed: the label at the printer's resolution in black and white, with rulers, grid, zoom, undo and redo. Text (also on an arc and as rich text), text fields, barcodes, images (PNG, JPEG, BMP, GIF, TIFF, SVG and more, dithered to 1 bit), lines, rectangles, ellipses, polygons, inverse areas, tables, symbols, RFID and NFC tags. Layers, groups, anchor points, relative positions, conditions, several pages and labels per file, a label check with fixes, and a built-in label catalog.
- **Printer languages** – ZPL, EPL2, CPCL, TSPL/TSPL2, DPL, SBPL, cab JScript, Brother QL raster and Brother P-touch raster, each written from the manufacturer's public programming manual and checked by an independent reference reader, plus ten profiles for the ZPL and DPL emulations of other manufacturers (cab, Honeywell, SATO, Toshiba, Printronix, Brother TD/RJ, Bixolon, Godex, Citizen). Any other printer prints the label as raster through its system driver, also label sheets, double-sided and in batches.
- **Printers** – system queues (Windows print spooler, CUPS on Linux and macOS), network printers on port 9100 (optionally TLS), serial ports and files; Brother P-touch directly over USB. Printer search on the network with a language suggestion, status queries, test labels, printer families with the formats that fit, and the overview *Supported printers*.
- **Barcodes** – the common 1D and 2D codes (Code 128, GS1-128, Code 39, Code 93, EAN/UPC with add-ons, ITF, Codabar, MSI, Plessey, postal codes, QR code, Micro QR, Data Matrix, PDF417, MicroPDF417, Aztec, MaxiCode, GS1 DataBar, GS1 Digital Link), encoded with zxing-cpp; invalid content is an error on the object and is never printed.
- **Data** – prompts, counters, dates and times, functions and formulas, and databases (CSV, Excel, dBASE, SQLite, SQL Server, PostgreSQL, MySQL/MariaDB, ODBC, Access on Windows): one label per record, passwords never stored in the label.
- **Forms and print station** – operator screens with fields, lists, database search, label preview and actions; a print station that offers only released templates.
- **Template library** – versions, check-in and check-out, approvals and a recycle bin, in a local folder or on a network drive.
- **Production and automation** – hash-chained print log with reprints and reasons, signed approvals and approval lock, read-only operator mode, hotfolders, job files and a local print API.
- **Import** – ZPL files and captured print jobs become editable labels with a report; labels of ZebraDesigner 3 and NiceLabel (`.nlbl`, `.nsln`, `.slnx`, `.lbl`, `.xff`) are imported without a built-in manufacturer password. Print files in the other printer languages (EPL2, CPCL, TSPL, DPL, SBPL, cab JScript) become editable labels too; Brother QL and P-touch raster data and image files (PNG, BMP, JPEG, GIF, TIFF) become labels with the picture. The language is recognised from the content.
- **Export** – PDF, PNG and SVG, the data model and print values for other programs; printer data as a file.
- **Command line** – `print`, `convert`, `export`, `import`, `check`, `status`, `compare`, library, production and device commands with JSON output and fixed exit codes; start switches for pages, forms and the print station; `--form-only` shows only a form, without the main window, and the page *Forms* creates a desktop shortcut for it.
- **AI assistants** – an MCP server (`Plakette.exe mcp`) with which Claude Code and other MCP clients design, check, preview and save labels, a live connection to the running app after you agree there, and a Claude Code plugin; printing through an assistant is off by default.
- **Symbols** – a library of warning, prohibition, mandatory, electrical, IT, handling and disposal symbols, searchable in five languages, black or white on a black area.
- **User interface in five languages** – English, German, Spanish, French and Chinese (simplified); the last three are machine translations. Help on every page with <kbd>F1</kbd>, offline.
- **Open file format** – `.plakette` is indented UTF-8 JSON in millimetres with a published JSON schema; unknown fields of newer versions are kept.
- **Packages** – MSI (silent installation with `msiexec /qn`, group-policy templates), a single `Plakette.exe`, a framework-dependent ZIP, `.deb` and `tar.gz` for Linux (x64 and arm64), `Plakette.app` for macOS (Apple Silicon and Intel), checksums, a software bill of materials and GitHub build attestations.

### Security

- Files on other computers, database servers and custom printer commands need confirmation; one path guard checks every file a label names, in every notation.
- All print paths share one gate for operator mode, policies, printer lists and feature switches; approvals can be signed (ECDSA P-256) and the print log chain is protected with HMAC-SHA256.
- Passwords and other secrets are never written into labels or settings; they go to the protected store of the system (Windows DPAPI, the macOS keychain, the Secret Service on Linux).
- AI assistants are limited by guard rails (`ai.*` settings, allowed folders, a confirmation of every print in Claude Code); the live connection accepts only the same user on the same computer.
- Machine-wide defaults and policies count only when only administrators can change them.
- No telemetry: Plakette connects only to the printers and data sources you set up, and to GitHub only when you switch the version check on.
