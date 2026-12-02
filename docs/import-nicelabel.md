# Importing ZebraDesigner 3 / NiceLabel labels

Plakette opens label files of ZebraDesigner 3 and NiceLabel (and of the older NiceLabel 5/6 and ZebraDesigner 2) so that
you can take over **your own** labels. The import is built in: it is part of every Plakette package, like the ZPL import.
It only reads – Plakette never writes these formats; after the import the label is saved as `.plakette`.

ZebraDesigner and NiceLabel are trademarks of their owners; they are named here only to describe the file formats.

## What is read

| File | What is read |
|---|---|
| `.nlbl` (label), `.nsln`/`.slnz` (solution) | ZIP container with AES encryption: manifest, all labels, forms with objects, events and actions. Thumbnails, triggers and translations are listed in the report but not used. |
| `.slnx` (or its folder) | Expanded solution: the same content as above, unpacked into a folder. No password is needed. |
| `.lbl` | Older labels (OLE compound file): header, version, label password check, machine-bound usage lock, document texts (title, comment, author) and the list of streams. |
| `.xff` | Old forms: general settings, window, variables, databases and objects; object types, events and script actions are mapped by name. |

Reading happens in two steps: the file is read into an intermediate model, which is then mapped to the Plakette model
(format version 2). The import report says for every element of the source whether it was **taken**, **approximated** or
**missing** (not taken), with its location and – where there is one – the object in the new label. The report texts exist
in all five languages of Plakette.

## Mapping to Plakette

| Source | Plakette |
|---|---|
| Lengths in µm, font sizes in pt | mm; module width → `moduleWidthDots` at the resolution of the label |
| Position, anchor, rotation | The source rotates around the anchor point, Plakette anchors the rotated bounding box: quarter turns are exact (the anchor moves to the matching corner); free angles are exact for objects with a known size and approximated for text and barcodes |
| Designs, back side, layers, groups | `pages` (role body/header/footer, side front/back), `layers` + `layerId`, nested groups with children relative to the group frame; relative positions across containers become absolute |
| Objects | text → `text`/`textBox`/`arcText`/`richText` (RTF → paragraphs and runs; font scaling, character and line spacing), barcode (all 46 data classes of the source → `symbology`; legacy FNC characters → FNC1–FNC4), rectangle (radius → rounding 0–8), line, ellipse, inverse area, picture (embedded → deduplicated asset, linked → path, variable → `{Name}`; clipping polygons → `clipContours`), RFID tag → `rfid` object; unknown objects → raw data of the page |
| Printer fonts | `ZEBRA 0`/`A`–`H`/`P`–`V`/`GS` → `printerFont`; other fonts → graphic font |
| Contents | data source → `{Name}`, embedded sources `[Name]` → `{Name}`, link to an object → private `objectLink` function, visibility condition → label condition |
| Data sources | one name space; invalid names are corrected (`Order No` → `Order_No`) and reported; variables (prompt, counter, date/time, special, global; value from another source, enabled, content mask, ZPL snippet, change actions), functions (concatenate, GS1 with application identifiers where they are known, substring, date offset, linear, file link; HIBC, MaxiCode, Intelligent Mail, EPC and DataBar with the parameters recognised by name), scripts translated into formulas (never executed), databases (kind, connection **without secrets**, `needsReconnect` with a hint, text file settings, tables and fields, filter and sorting, record selection; one Plakette database per table) |
| Printing | resolution (203/300/600 dpi), paper, layout, correction, variable length, cutter, 180°, duplex, print to file, recall, merging of graphics, custom ZPL before/after, printer binding with opaque driver data, printer language from the driver name, further print scenarios → alternative printers |
| Forms | 19 object types with position, font, colours, binding, value sources and events; the actions of the source onto the actions of Plakette's forms with parameters, conditions and scripts (translated when the form runs); unknown actions → switched-off group |
| Label | stock name, display units, script language, store form |
| Everything else | `x-nicelabel` raw data on the owning object, never evaluated by Plakette |

## Password

Files from ZebraDesigner 3 and NiceLabel (`.nlbl`, `.nsln`, `.slnz`) are protected with **the manufacturer's standard
password**. Plakette does **not** contain this password. When you open such a file, Plakette asks for it:

- a short note explains that the files are protected with the manufacturer's standard password and that Plakette opens
  the label as a new, unsaved label – it is stored in Plakette's own format when you save it;
- the password field is masked;
- **Remember password** stores it in Plakette's protected storage for secret values (Windows: DPAPI, macOS: keychain,
  Linux: secret service – see [settings](settings.md)); without it the password only applies until Plakette is closed. It
  is on by default, except when the storage is only a file protected by file permissions (Linux without a keyring): then it
  is off, and the dialog shows the same note as the settings page;
- a wrong password asks again with an error note (the note appears only after a password typed in the dialog, not because
  a remembered one did not fit) and keeps your choice for *Remember password*; **Cancel** leaves the open label unchanged.

This works for every way of opening: the page *Start*, *Open …*, recent files, the library, dragging onto the window,
*Open with* (also when it starts Plakette – the prompt appears as soon as the main window is open), a new tab (the tab
that was open stays as it is; on *Cancel* the new tab closes again), the batch conversion on the page *Start* (asked
once for the folder – the files are checked in order until one needs the password or an encrypted one can be read, so a
damaged or unencrypted first file does not prevent the prompt; the prompt stays in front of the conversion window, which
cannot be used or started twice meanwhile) and *Import data sources and replace …* in the data sources menu of the designer (variables and functions taken from
such a file). After the password, Plakette shows an opened label in the designer. A file opened while the prompt for
another file is still open is not opened; a note says to open it again afterwards. The remembered password can be changed
or deleted under *Settings › Secret values › Password for ZebraDesigner 3 / NiceLabel files*; *Delete password* also
forgets a password entered without *Remember* for the running session. It never appears in a message, log, trace, report
or label file.

Expanded solutions (`.slnx`) and unencrypted containers need no password. Only the password check of the container counts
as a wrong password; a container whose encrypted data is damaged is reported as damaged, without asking again.

**Label password of `.lbl` files:** an `.lbl` that was protected with a password in the original program is opened only with
the password you enter (own dialog text; *Remember password* is off by default, because the password was set by a user, not
by the manufacturer). Plakette never bypasses this protection: the password is only checked, and it can
only be checked with the verification key of the label password (secret value `lblPasswordKey` of the import
`nicelabel`, set under *Settings › Secret values*). Without the key, with an invalid key or without a readable stored password such files are rejected
as “cannot be checked” (Plakette then does not ask for the password again); only a password that was checked and differs counts
as wrong. Labels with a machine-bound
usage lock and locked forms are always rejected. Encrypted fields (for example database passwords) are not decrypted; the
database is marked “reconnect” instead.

## Command line

The commands that use importers – `import`, `convert --batch`, `export` and `compare` – take the password from, in this
order:

1. `--password-file <file>` / `--passwort-datei <datei>` (all four commands): the first non-empty line of the file, spaces
   at both ends removed. A file that cannot be read or is empty ends the command right away;
2. the environment variable `PLAKETTE_NLBL_PASSWORD_FILE` (a file as above – the safer way for scripts, the password is not
   in the environment). The file is read only when an encrypted ZebraDesigner 3/NiceLabel container needs the password, so
   an outdated value does not disturb other imports (ZPL, unpacked solutions `.slnx`, unencrypted containers, `.lbl`,
   `.xff`);
3. the environment variable `PLAKETTE_NLBL_PASSWORD` (the password itself; spaces at both ends removed like in a file, a
   value of only spaces counts as not set);
4. the password remembered in Plakette.

The first of these that is given is used, even if it does not work: with `--password-file`, both environment variables are
ignored, and with `PLAKETTE_NLBL_PASSWORD_FILE` set, `PLAKETTE_NLBL_PASSWORD` is ignored – also when that file cannot be
read (the import that needs the password then fails with a message about the file). The remembered password is used only
when none of the three is given.

There is no option that takes the password as plain text on the command line. Messages about a password file that cannot be
read do not repeat the value that was given (in case it is the password itself by mistake). Without a password – or with a
wrong one – the file fails with the usual exit code for errors and a translated message that names these ways; in a batch
the other files are still converted, and `--json` adds `"problem": "PasswordRequired"` or `"PasswordWrong"` to the file.

```powershell
Plakette.exe import Label.nlbl Label.plakette --password-file C:\secure\nlbl-password.txt
$env:PLAKETTE_NLBL_PASSWORD_FILE = "C:\secure\nlbl-password.txt"
Plakette.exe convert --batch C:\old-labels C:\new-labels --recursive
```

## For developers

- The importer has the id `nicelabel`; the container password is the secret value `zipPassword`, the label password of
  `.lbl` files `labelPassword`, the verification key `lblPasswordKey` (`ISecretSource`). Missing or wrong passwords end in a
  `LabelImportException` with `Problem` = `PasswordRequired` or `PasswordWrong` and the `SecretKey`, so that user interface
  and command line can ask for exactly that value.
- The assembly `Plakette.Import.NiceLabel.dll` is marked as built in (`AssemblyMetadata("Plakette.Module", "built-in")`);
  `ModuleCatalog.LoadFrom` therefore does not load it a second time as an optional module.
- Tests build their own containers with a test password. Tests with original labels are optional: they read the folder from
  `PLAKETTE_NLBL_SAMPLES` (`.nlbl` files or expanded solutions in sub-folders) and the password from the file in
  `PLAKETTE_NLBL_PASSWORD_FILE`, and skip themselves otherwise. Containers are read into memory; a folder unpacked for a
  test is deleted at the end of the test run. Expected values of the original labels are read from the source at run time,
  not written into the tests. Original labels and the password never go into the repository.

## Limits

- **`.lbl` content records** (printer, databases, variables, functions, objects and label settings beyond title, comment and
  author) are not decoded: their layout is known only roughly and there is no reference file. They are reported as missing;
  the fallback is to print the label to a ZPL file in the original program and import that.
- The verification of the `.lbl` label password works per byte with the verification key and still needs confirmation with a
  real file.
- Several default values of the source format are assumptions; files that omit such a value are flagged as approximated in
  the report.
- Raw enumeration values are kept as numbers where the full table is unknown (Data Matrix/Aztec/MicroPDF formats, RFID data
  types, week rollover day).
- GS1 application identifiers are stored as catalogue ids of the original program. Only the ids for AI 01 and AI 10 are
  known and reported as approximated; all others leave the AI empty (label check error, reported as `function.gs1.ai`).
- The parameter names of HIBC, MaxiCode, Intelligent Mail, EPC and DataBar functions are recognised where they match; the
  rest are raw data. NFC, MH10 and transfer-syntax functions are typed shells with raw parameters.
- Database filters are taken over where the entries are recognised; anything else stays raw.
- Scripts that Plakette's translator cannot translate stay empty formulas (label check error) with the script as raw data.
- `.xff` form properties are raw data; functions of a solution are not available to forms; serial ports and record usage of
  forms are raw. The built-in print form of ZebraDesigner 3 binds label and quantity only at run time – the report names
  these gaps (`form.check`). `.xlbl` and `.dvv` files are not read.
- Rendering fidelity has not yet been compared with the output of the original program.
