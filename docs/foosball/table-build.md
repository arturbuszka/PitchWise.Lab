# Własny stół — wymiary (krok 0.1)

Pełnowymiarowy stół, 8 drążków. Wszystkie wymiary w mm.

## Skrzynia z MDF 18 mm (surowy, cięty na wymiar)

| Element | Wymiar | Szt. | Status |
|---|---|---|---|
| Boisko | 1200 × 700 | 1 | do zamówienia teraz |
| Banda długa | 1236 × 300 | 2 | później, z otworami CNC |
| Banda krótka | 700 × 300 | 2 | później, z otworem bramki |

- Boisko leży na ramie 2020 wewnątrz skrzyni, bandy stoją wokół niego.
- Długie bandy zachodzą na krótkie (1200 + 2 × 18).
- Pod boiskiem 150 mm na skrzynki bramek, IR, podajnik i elektronikę. Górna powierzchnia boiska jest 168 mm od dolnej krawędzi bandy.

## Drążki

- Rozstaw 150 mm, pierwszy 75 mm od krótkiej bandy.
- Kolejność od lewej bramki: L bramkarz, L obrona, P atak, L pomoc, P pomoc, L atak, P obrona, P bramkarz.
- Oś drążka 80 mm nad boiskiem (do potwierdzenia pomiarem na pełnowymiarowym stole).
- Środki otworów w długiej bandzie, od jej końca: 93, 243, 393, 543, 693, 843, 993, 1143; 248 od dolnej krawędzi.

| Drążek | Figurki | Odstęp |
|---|---|---|
| Bramkarz | 1 | — |
| Obrona | 2 | ~240 |
| Pomoc | 5 | ~120 |
| Atak | 3 | ~200 |

## Piłka

Ø 35 mm, matowa, w kolorze, którego nie ma na stole.

## Otwarte

- Średnica drążka (standard: rura stalowa 16 mm).
- Tuleje lub łożyska, a z nich średnica otworu w bandzie (tuleje z kołnierzem ok. 22–25).
- Wymiary i położenie otworu bramki w krótkiej bandzie.
- Miejsca na kamery na szynach, kamery za bramkami, ekrany LCD, oświetlenie, prowadzenie kabli.

## Nogi i stelaż kamery (szkic, krok 0.3)

Rysunki: `docs/foosball/drawings/rama.pdf` (stelaż, nogi, złożenie, aksonometria, detale, lista cięcia),
generowane przez `python tools/table/frame_drawings.py docs/foosball/drawings`.

Dwa osobne zespoły, najdłuższy element 1653 mm:

- Nogi: 4 × 4040 L=687 w narożnikach skrzyni pod boiskiem, przykręcone przez obie bandy (M5 + nakrętki młoteczkowe),
  rama H z 2040 na 130–170 nad podłogą, bez poprzeczek po stronach graczy.
- Stelaż kamery: dwie bramki „П” przy krótkich bandach. Słupki 4040 L=1653 (od dolnej krawędzi bandy do 2235),
  60 mm od lica długich band, przykręcone przez bandę krótką do płytki dociskowej pod boiskiem + 2 śruby stożkowe
  nad boiskiem. Rama górna 2040 na sztorc, belka kamery 556 w poprzek, 8 zastrzałów 2020 45°.
- Kamera na głowicy kulowej pod belką kamery, obiektyw 2105 nad podłogą (h = 1355 przy boisku na 750).
- Do potwierdzenia: wysokość boiska nad podłogą, wysokość sufitu (~2,4 m do montażu), czy narożniki pod boiskiem
  są wolne od skrzynek bramek.

## Mocowanie kamery na belce drewnianej

Stelaż z profili jest odłożony. Na razie kamera wisi pod belką z kantówki 50×50, na mocowaniu z druku 3D z regulacją
na trzech śrubach M4.

Rysunki: `docs/foosball/drawings/kamera-mocowanie.pdf` (złożenie, detale z montażem i regulacją, wydruki i lista
zakupów), generowane przez `python tools/table/camera_mount_drawings.py docs/foosball/drawings`. Model (SCAD, STL) jest
poza repo, w `PROJEKTP/mocowanie_kamery`.
