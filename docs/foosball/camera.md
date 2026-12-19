# Kamera na żywo (krok 6.1)

## Kamera

Decxin 3081 V1 (`DECXIN-3081V1-USB3.0`), USB ID `1bcf:2d50` (Sunplus):

| | |
|---|---|
| Sensor | AR0234, migawka globalna, 1920 × 1200 |
| Obiektyw | 4,1 mm, F2.0, pole widzenia 80° po przekątnej, 71° w poziomie, 48° w pionie, dystorsja < 1% |
| Złącze | USB-C na płytce, ale kamera zgłasza się jako USB 2.1 (`bcdUSB 2.10`, 480 Mb/s) |

Szerokość boiska (342 mm) mieści się w kadrze od ok. 0,45 m nad boiskiem, ale na styk: obraz 720p
jest niższy niż sensor i ma ok. 44° w pionie. Nad stołem testowym kamera wisi na ok. 0,55 m. Widać wtedy ok.
80 × 45 cm, czyli boisko z bramkami i kilkoma centymetrami zapasu.

### Tryby

| Format | Rozmiar | fps |
|---|---|---|
| MJPEG | 1920 × 1200 | 30, 10 |
| MJPEG | 1920 × 1080 | 60, 30, 10 |
| MJPEG | 1280 × 720 | **120**, 80, 60, 30, 10 |
| YUYV | 1920 × 1200 / 1920 × 1080 / 1280 × 720 | 5 / 10 / 30 |

120 fps jest tylko w MJPEG 1280 × 720 i ten tryb jest w `configs/foosball/camera.json`. YUYV na USB 2 daje
najwyżej 30 fps. Detektor był trenowany na 1920 × 1080 z telefonu. Piłka w 720p ma w pikselach ok. 2/3 tamtego
rozmiaru, a jak to wpływa na detekcję, sprawdzimy w 6.2.

### Ustawienia (V4L2)

- **Ekspozycja i wzmocnienie**: domyślnie automatyczne. W configu są ustawione ręcznie: `exposure` 200, `gain` 128.
  Skąd te wartości, patrz „Dobór ekspozycji” niżej.
- **Fokus**: domyślnie ciągły autofokus. `focus` w configu wyłącza go i ustawia fokus na stałe (0–1023). Wartość do
  dobrania nad stołem.
- `exposure_dynamic_framerate` jest wyłączone, więc kamera nie obniża fps przy słabym świetle.

Na szybki podgląd i strojenie:

```bash
v4l2-ctl --list-devices
ffplay -f v4l2 -input_format mjpeg -video_size 1280x720 -framerate 120 -fflags nobuffer /dev/video2
v4l2-ctl -d /dev/video2 -c auto_exposure=1 -c exposure_time_absolute=200 -c gain=128
v4l2-ctl -d /dev/video2 -c focus_automatic_continuous=0 -c focus_absolute=800
v4l2-ctl -d /dev/video2 -c auto_exposure=3 -c focus_automatic_continuous=1   # z powrotem automat
```

Ustawienia z `v4l2-ctl` zostają w kamerze do odłączenia. `CameraFrameSource` ustawia przy otwarciu tylko to, co
nie jest `null` w configu.

### Dobór ekspozycji (2026-12-19)

Stół testowy, jedna lampa, 1280 × 720 przy 120 fps. V4L2 podaje ekspozycję w jednostkach 100 µs, ale ta kamera
się tego nie trzyma:

- `exposure` rozjaśnia obraz do ok. 520, wyżej nic się nie zmienia, a fps zostaje 120. Stare 80 miało znaczyć 8 ms,
  a dawało prawie czarny obraz;
- `gain` działa do ok. 255, choć skala idzie do 1023. Przy 0 obraz jest bardzo ciemny przy każdej ekspozycji.

Nieruchoma scena (jasność boiska 0–255, piłka wykryta na 100% sprawdzonych klatek):

| `exposure` / `gain` | Jasność | Szum | Pewność piłki |
|---|---|---|---|
| automat | 56 | 1,3 | 0,90 |
| 250 / 64 | 53 | 4,4 | 0,88 |
| **200 / 128** | 49 | 6,8 | 0,87 |
| 160 / 128 | 25 | 5,5 | 0,80 |

Piłka w ruchu, po 40 s:

| | 200 / 128 | automat |
|---|---|---|
| Rozmycie przeliczone na czas (przedział 90%) | 1,6 ms (1,0–2,2) | 6,0 ms (3,8–7,5) |
| Dane z kamery | 134 Mb/s | 79 Mb/s |
| Dekodowanie JPEG (`imdecode`, bez innego obciążenia), średnio / p99 | 4,5 / 6,7 ms | 3,7 / 5,6 ms |
| Zgubione klatki | 0 | 0 |

Rozmycie policzono z tego, o ile ramka detekcji wydłuża się z prędkością. To przybliżenie, bo ramka może nie objąć
całej smugi, ale stosunek ok. 1 : 4 jest wyraźny. Piłka toczyła się najwyżej ok. 8 km/h, więc mocne strzały są
jeszcze niesprawdzone. Inne światło wymaga ponownego doboru. Druga lampa pozwoli skrócić czas albo zmniejszyć szum.

## Źródło klatek

`CameraFrameSource` (`Foosball.Vision/Frames`) to `IFrameSource` dla kamery, więc `FoosballAnalysis.Run` bierze ją
tak samo jak plik:
- `device` to ścieżka `/dev/videoN` albo część nazwy kamery. Numer zmienia się po ponownym podłączeniu, więc w
  configu jest nazwa. Kamera ma dwa węzły o tej samej nazwie i wybierany jest ten z obrazem (V4L2 `index` 0).
- Ustawienia są odczytywane z powrotem. Te, których kamera nie przyjęła, są w `Mismatches`, a `foosball camera`
  wypisuje je jako ostrzeżenia. Szerokość i wysokość sprawdzane są razem, bo sama szerokość przy starej wysokości
  daje rozmiar, którego kamera nie ma, i kamera go podmienia.
- Czas klatki to znacznik sterownika (moment złapania obrazu), liczony od pierwszej klatki. Klatka odebrana później
  zachowuje swój czas, a klatki zgubione przez sterownik zostawiają przerwę.
- Gdy kamera przestanie dawać klatki (np. odłączona), odczyt kończy się wyjątkiem po ok. 10 s. To wbudowany timeout
  OpenCV. OpenCvSharp nie daje go zmienić.

## Pomiar stabilności

`FrameRateMeter` liczy ze znaczników czasu:
- średni fps;
- najmniej klatek w pełnej sekundzie;
- zgubione klatki: przerwa dłuższa niż `gapPeriods` okresów to `round(przerwa × fps) − 1` zgubionych;
- najdłuższą przerwę.

Pierwsze `warmupSeconds` są pomijane.

```bash
dotnet run --project src/PitchWise.Cli -c Release -- foosball camera [--seconds 600] [--snapshot frame.png]
```

Komenda tylko czyta i wyrzuca klatki, więc mierzy samo źródło, bez detekcji. Co 10 s wypisuje linię, na końcu
podsumowanie i `STABLE` albo `NOT STABLE` (kod wyjścia 0 albo 1). Ctrl+C kończy wcześniej z podsumowaniem.
`--snapshot` zapisuje pierwszą klatkę po rozgrzaniu, np. do kalibracji.

### Progi (`camera.json`, sekcja `stability`)

| Parametr | Wartość | Dlaczego |
|---|---|---|
| `warmupSeconds` | 3 | Pierwsza klatka przychodzi ok. 1,5 s po otwarciu, czasem z dłuższą przerwą po niej. |
| `minSecondFps` | 118 | Granica sekund przesuwa się względem klatek, więc pełna sekunda ma 119–121 klatek. |
| `maxDroppedShare` | 0.001 | 0,1%, czyli ok. 7 klatek na minutę. |
| `gapPeriods` | 1.5 | Znaczniki sterownika drgają: odstępy 8,0–12,0 ms przy okresie 8,33 ms (do 1,44 okresu). Zgubiona klatka daje ≥ 2 okresy. |

## Wynik

`foosball camera --seconds 600` (2026-12-05, laptop z GTX 1660 Ti, kamera na USB 2, config z repo):

| Klatki | Czas | Średnio | Najmniej w sekundzie | Zgubione | Najdłuższa przerwa |
|---|---|---|---|---|---|
| 72 047 | 600 s | 120,08 fps | 119 | 0 | 12,1 ms |

**Stabilne.** Każde 10 s miało 120,1–120,2 fps. Średnia 120,08 zamiast 120,00 to zegar kamery, który chodzi ok.
0,07% szybciej niż zegar komputera, a nie dodatkowe klatki.

**Scena była ciemna.** Zrzut z tego pomiaru jest prawie czarny (kamera nie była nad stołem, a `exposure` 80 bez wzmocnienia daje czarny obraz nawet przy lampie).
Ciemne klatki w MJPEG ważą ~19 kB, czyli ok. 18 Mb/s. Obraz oświetlonego stołu będzie cięższy: więcej danych na
USB 2 i dłuższe dekodowanie. Pomiar trzeba powtórzyć nad stołem, przy docelowym świetle.

## Ograniczenia

- **Detekcja nie nadąża.** Na GTX 1660 Ti analiza robi ok. 20 klatek/s, a kamera daje 120. `FoosballAnalysis.Run`
  czeka dziś na detektor, a kamera w tym czasie gubi klatki w sterowniku. To temat kroku 6.2: świadome pomijanie
  klatek, mniejsze wejście albo mocniejszy sprzęt.
- **720p zamiast 1080p**: detektor trenowany na większym obrazie, do sprawdzenia w 6.2.
- **Ciemna scena w pomiarze**: patrz wyżej, do powtórzenia nad oświetlonym stołem.
