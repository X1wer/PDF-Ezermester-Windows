# Változások / Changes

## 1.0.1 – 2026-12-30

Biztonsági javítás, a frissítés mindenkinek ajánlott. / A security fix; everyone should update.

- Word-, Excel- és PowerPoint-fájl PDF-fé alakításakor a fájlban lévő betűtípusnév egy mappára vagy egy másik gépre is
  mutathatott, és a program onnan próbálta betölteni a betűt. Egy rosszindulatú fájl így hálózati kapcsolatot
  indíthatott, amely a Windows-belépés adatait is kiszivárogtathatta. A program mostantól csak a gépre telepített
  betűtípusokat használja; ha egy név nem ilyen, hasonló betűtípust választ helyette.
- When converting a Word, Excel or PowerPoint file to PDF, a font name in the file could point to a folder or to another
  computer, and the program tried to load the font from there. A malicious file could start a network connection this
  way, which could also leak Windows sign-in data. The program now uses only the fonts installed on the computer; for
  any other name it picks a similar font.

## 1.0.0 – 2026-12-22

Az első Windowsos változat, a telefonos PDF Ezermester 1.0.0 mind a 14 eszközével. / The first Windows version, with
all 14 tools of the Android PDF Ezermester 1.0.0.

- Képből, Wordből, Excelből, PowerPointból PDF; PDF-ből kép, Word, Excel, PowerPoint; egyesítés, szétvágás, oldalak
  rendezése, szerkesztés (szöveg, kép, aláírás, kitakarás), oldalszámozás, vízjel; jelszavas PDF.
- Windowson: fájl behúzása az ablakba, „Megnyitás ezzel” menü, egyetlen ablak, billentyűzetes kezelés.
- Betűméret 70–250%, betűvastagság, ikonméret, világos és sötét színek, magyar és angol nyelv.
- Internet, reklám, követés nélkül.
