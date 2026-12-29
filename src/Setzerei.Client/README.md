# Setzerei.Client

Zugriff auf den Label-Print-Server Setzerei: Anmeldung eines Geräts, Ablage mit Fassungen und Auschecken, Freigabe, Drucker,
Druck und Änderungen. MIT-Lizenz, © ICT Baden GmbH, keine weiteren Bibliotheken. Der Server ist kostenlos und
Open Source: <https://github.com/ict-baden/setzerei>. Plakette braucht ihn nicht und spricht ihn nur an, wenn seine Adresse
eingetragen ist.

**Herkunft:** von ICT Baden GmbH zusammen mit dem Server entwickelt und von dort übernommen (`src/Setzerei.Client` im Repository
der Setzerei), Stand 24.12.2026, Schnittstelle Version 1. Was Plakette davon enthält, liegt vollständig in diesem Ordner. Die
`.cs`-Dateien sind in beiden Repositorys dieselben; Projektdatei und diese Datei sind an das jeweilige Repository angepasst (hier
kein eigenes Paket, kein Paket-Readme).

**Ändern:** Die `.cs`-Dateien werden beim Server gepflegt und danach hier neu übernommen (Stand oben nachtragen). Wer hier einen
Fehler findet, meldet ihn als Issue von Plakette. Nur `src/Plakette` verweist auf dieses Projekt, `Plakette.Core` nicht.
