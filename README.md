# PDF Ezermester – Windows

[English version](README.en.md)

PDF-eszköztár Windowsra, **teljesen internet nélkül**: képekből, Word-, Excel- és PowerPoint-fájlokból PDF-et
készít, a PDF-et képpé, Word-, Excel- vagy PowerPoint-fájllá alakítja, egyesít, szétvág, oldalakat rendez, és
szöveget, képet, aláírást, oldalszámot vagy vízjelet tesz a PDF-re. Minden a gépen történik; a fájlok nem kerülnek fel
sehova. Nagy gombok, nagy betűk, állítható betű- és ikonméret: idősebbeknek, gyengébben látóknak is.

A [telefonos PDF Ezermester](https://github.com/X1wer/PDF-Ezermester) testvére: ugyanazok az eszközök, ugyanazok a
szavak, Windowsra szabva.

> **Letöltés:** a [kiadások oldalán](https://github.com/X1wer/PDF-Ezermester-Windows/releases/latest)
> (`PdfEzermester-<verzió>-Windows-x64-portable.zip`, mellette az ellenőrző összeg a `SHA256SUMS` fájlban). Kibontás
> után a `PdfEzermester.exe` telepítés nélkül indul. A [RepoShelf Windows](https://github.com/X1wer/reposhelf-windows)
> appboltból egy gombbal telepíthető és frissíthető, amint a katalógusába bekerül.

<p>
<img src="docs/screenshots/01-kezdolap.png" width="400" alt="Kezdőlap">
<img src="docs/screenshots/02-szerkesztes.png" width="400" alt="Szerkesztés">
</p>

## Mit tud?

**PDF készítése**
- **Képből PDF** – JPG, PNG, BMP, GIF, TIFF (és WebP, HEIC, ha a Windowsban megvan hozzá a bővítmény); sorrend,
  forgatás, oldalméret (A4, Letter, a kép mérete), tájolás, margó. A JPEG-fényképek változatlanul, minőségromlás nélkül
  kerülnek a PDF-be; a fényképezőgép elforgatási jelzését is figyelembe veszi.
- **Wordből PDF** (.docx) – bekezdések, betűtípusok, címsorok, felsorolások, táblázatok, képek, élőfej és élőláb
  oldalszámmal, oldaltörések, szakaszok.
- **Excelből PDF** (.xlsx) – minden látható munkalap új oldalon; oszlopszélességek, betűk, színek, szegélyek, összevont
  cellák, számformátumok (pénznem, dátum, százalék…), nyomtatási terület; a széles táblázatot az oldal szélességéhez
  kicsinyíti, szükség szerint fekvő oldalon.
- **PowerPointból PDF** (.pptx) – minden (nem rejtett) dia egy oldal: mintadia, elrendezés, hátterek, szövegdobozok,
  felsorolások, képek, alakzatok, táblázatok, csoportok.

**PDF átalakítása**
- **PDF-ből kép** – oldalanként JPG vagy PNG, normál (150 dpi) vagy nyomtatási (300 dpi) felbontásban, az összes vagy a
  megadott oldalakról.
- **PDF-ből Word** – a szöveg bekezdésekbe rendezve, címsorokkal, félkövér és dőlt betűvel; a beszkennelt oldalak
  képként.
- **PDF-ből Excel** – a táblázatok sorokba és oszlopokba rendezve; a számok, a pénzösszegek („120 000 Ft”), a
  százalékok és a dátumok valódi számként kerülnek a cellákba.
- **PDF-ből PowerPoint** – minden oldalból egy dia (képként), a szöveg a dia jegyzetébe kerül.

**PDF-műveletek**
- **Egyesítés**, **szétvágás** (minden oldal külön, megadott részek, egyforma részek, kiválasztott oldalak),
  **oldalak rendezése** (forgatás, törlés, sorrend), **szerkesztés** (szöveg, kép, egérrel rajzolt aláírás,
  kitakarás), **oldalszámozás**, **vízjel**.
- Jelszóval védett PDF-et is megnyit (a jelszót megkérdezi).

**Windowson**
- A fájlt az ablakba is be lehet húzni; a program megkérdezi, mit csináljon vele (képeknél, Word-, Excel- és
  PowerPoint-fájlnál, két vagy több PDF-nél egyből a megfelelő eszköz nyílik meg).
- Jobb gombbal egy PDF-, Word-, Excel-, PowerPoint- vagy képfájlra: **Megnyitás ezzel › PDF Ezermester**. Ez a
  felhasználó saját beállítása (rendszergazdai jog nélkül); az alapértelmezett PDF-megnyitót nem változtatja meg, és a
  Beállításokban kikapcsolható.
- Egyszerre egy ablak fut: ha már nyitva van, az újabb fájl ugyanabba az ablakba érkezik.
- Billentyűzettel is kezelhető: Tab a gombok között, Enter, Esc = vissza; a szerkesztőben a nyilak mozgatják a
  kiválasztott elemet, a Delete törli, a Page Up / Page Down lapoz.

## Amit érdemes tudni (korlátok)

- Az Office-fájlokat a program **saját, egyszerűsített megjelenítéssel** alakítja át: nem használja a Microsoft
  Office-t, és a LibreOffice-t sem. Az egyszerű dokumentumok jól mutatnak; ami eltérhet vagy hiányzik: diagramok,
  képletek (egyenletek), feltételes formázás, szövegdobozok pontos helye, EMF/WMF-képek, függőleges szöveg, effektek.
  A program a Windows betűtípusaival rajzol (a dokumentum betűtípusát, ha megvan a gépen; az Aptos helyett Calibrit).
- Az Excel-képletek nem számolódnak újra: az az eredmény látszik, amelyet az Excel legutóbb a fájlba mentett.
- Csak az új formátumok (.docx, .xlsx, .pptx); a régi .doc, .xls, .ppt nem, és a jelszóval védett Office-fájl sem.
- A PDF → Word/Excel a PDF-ben tárolt szövegből dolgozik; beszkennelt (fényképezett) oldalakról szöveget felismerni nem
  tud. A PDF → PowerPoint diái képek, a szövegük nem írható át.
- A PDF-ben meglévő szöveget nem lehet átírni, csak letakarni, és új szöveget írni fölé. **A kitakarás csak eltakar:
  a letakart szöveg a fájlban megmarad**, kimásolható. Bizalmas adatot így ne tüntess el.

## Adatvédelem

- A program nem használja az internetet. Nincs benne reklám, követés, fiók.
- Csak azokat a fájlokat olvassa, amelyeket kiválasztasz vagy behúzol. Az eredeti fájlokat nem módosítja: az eredmény
  mindig új fájlba kerül.
- Az eredmények a **Letöltések › PDF Ezermester** mappába kerülnek (több fájl egy almappába), vagy oda, ahova
  választod (Beállítások: „Kérdezze meg, hova mentsen”). A Letöltések mappát – a Dokumentumokkal ellentétben – a
  OneDrive mappavédelme nem tölti fel.
- A munkához készült másolatok a Windows ideiglenes mappájában vannak, és a feladat végén törlődnek. Az aláírást csak
  akkor őrzi meg, ha kéred (`%LOCALAPPDATA%\PdfEzermester\signature.png`); a beállítások ugyanebben a mappában vannak.

## Beállítások

Betűméret (70–250%), betűvastagság (normál, félkövér, vastag), az ikonok és oldalképek mérete (kicsi, közepes, nagy,
nagyon nagy), színek (a Windows szerint, világos, sötét), nyelv (a Windowsé, magyar, angol), a mentés helye, a
„Megnyitás ezzel” menü.

## Követelmények

Windows 10 (2004-es vagy újabb) vagy Windows 11, 64 bites. Telepíteni nem kell: a ZIP-ből kibontott
`PdfEzermester.exe` magában elindul (a .NET is benne van). A [RepoShelf Windows](https://github.com/X1wer/reposhelf-windows)
egy gombbal telepíti és frissíti. A program nincs digitálisan aláírva, ezért az első indításkor a Windows SmartScreen
figyelmeztethet.

## Fordítás

Szükséges: .NET SDK 10, Windows. A parancsok a repó gyökeréből:

```
dotnet test PdfEzermester.slnx                         # a tesztek
python -X utf8 -I tools/check_project.py               # szövegek, licencek, forrás
dotnet run --project src/PdfEzermester.App -- --data-dir <próbamappa>
powershell -ExecutionPolicy Bypass -File tools/build-release.ps1   # dist/PdfEzermester-<verzió>-Windows-x64-portable.zip + SHA256SUMS
```

A `--data-dir <mappa>` próbaüzem: a beállítások, az eredmények és a munkafájlok mind abba a mappába kerülnek, és a
program nem módosítja a Windowst (nincs „Megnyitás ezzel” bejegyzés).

**Ablakos próba**: `PDFEZERMESTER_NO_ACTIVATE=1` mellett
`PdfEzermester.exe --data-dir <mappa> --ui-test tests/PdfEzermester.Tests/testdata` – a program a többi ablak mögött
indul (nem veszi el a billentyűzetet), végigmegy az eszközökön a mintafájlokkal, lefuttatja őket, képet ment minden
lépésről a `<mappa>\ui-test` alá, és a `report.txt`-be írja az eredményt (kilépési kód 0 = minden rendben).

## Felépítés

- `src/PdfEzermester.Core` – a feldolgozó logika (a felülettől független, tesztelt):
  - `Pdf/` – PDFium (oldalképek, szöveg, jelszavas és sérült PDF-ek) és PDFsharp (egyesítés, szétvágás, rendezés,
    rárajzolás, képből PDF);
  - `Office/` – a .docx/.xlsx/.pptx biztonságos beolvasása (nincs DTD, méret- és ZIP-korlátok), `Office/Writing/` az
    írók;
  - `Render/` – Office → PDF: saját sortördelő, betűtípus-helyettesítés, rajzolás PDFsharppal (a szöveg kereshető);
  - `Text/` és `Convert/` – sorok, bekezdések és táblázatok kinyerése a PDF karaktereiből, PDF → Office;
  - `Platform/`, `Settings/`, `Util/` – mappák, fájlnevek, „Megnyitás ezzel”, beállítások, oldaltartományok.
- `src/PdfEzermester.App` – a WPF-felület (`ViewModels/`, `Views/`, szövegek: `Localization/Strings.hu.json` és
  `Strings.en.json`), és az ablakos próba (`UiTest.cs`).
- `tests/PdfEzermester.Tests` – xunit-tesztek a mintafájlokkal (`testdata/`).

## Licenc

GNU General Public License 3.0 vagy későbbi (GPL-3.0-or-later), lásd [LICENSE](LICENSE). A felhasznált összetevők
licencei: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
