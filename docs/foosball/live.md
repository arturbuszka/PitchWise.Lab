# Analiza na żywo: ile klatek na sekundę (krok 6.2a)

Kamera daje 120 fps (MJPEG 1280 × 720, [`camera.md`](camera.md)). Tutaj sprawdzamy, ile z tego analiza przetworzy
na żywo, co się dzieje przy przeciążeniu i jak liczba klatek wpływa na strzały i gole. Sprzęt: laptop z
GTX 1660 Ti Max-Q, ONNX Runtime 1.24 CUDA EP, model `foosball-yolo11n-v4-736.onnx` (FP32).

## Wynik i decyzja

- **Przetwarzamy co drugą klatkę kamery (stride 2), czyli 60 fps.** Na tym laptopie sieć ma 13–15 ms na klatkę,
  więc całość nie przekracza ok. 62 fps. Przy stride 2 nic nie ginie, a opóźnienie od złapania klatki do detekcji
  wynosi ok. 21 ms (p99 53 ms).
- 120 fps wymaga sieci poniżej ok. 7 ms, czyli mocniejszej karty. Przy 120 fps reguły działają prawie tak samo
  jak przy 240, więc na docelowym sprzęcie warto wrócić do stride 1.
- FP16 nie pomaga: na tej karcie (bez rdzeni tensorowych) sieć jest dwa razy wolniejsza ([`eval.md`](eval.md),
  krok 3.11d). Do sprawdzenia dopiero na innym sprzęcie.
- Na żywo: `LiveFrameSource` z kolejką 1 i `Run` z `readAhead` 1 (krok 6.2b, niżej). Przy przeciążeniu
  klatki czekające w kolejkach nie dają nic poza opóźnieniem.

## Liczba klatek a reguły (analiza offline)

Filmy 4 i 5 (1920 × 1080, 240 fps), `foosball analyze` ze `--stride` 1, 2, 4 i 6, porównanie z ręcznymi listami
(`compare_shots.py`):

| stride | fps | Wynik |
|---|---|---|
| 1 | 240 | odniesienie |
| 2 | 120 | prawie bez zmian: +1 fałszywy strzał (film 5, 4.4) |
| 4 | 60 | autor gola zgodny tylko 2 z 4 na filmie 4, ginie jeden słaby strzał |
| 6 | 40 | gole jak niżej |

- Gole: 6 z 6 bez fałszywych przy każdym fps.
- Przy rzadszych klatkach rosną km/h (np. 3,8 → 5,4), bo wygładzanie prędkości (`BallSpeedMeter`) jest
  strojone pod 240 fps. Przy stałym stride 2 trzeba je przestroić albo zaznaczyć, że km/h nie są porównywalne
  z analizami 240 fps.
- Offline cała analiza 1080p robi ok. 60 klatek/s (16 ms na klatkę, prawie wszystko to sieć).

## Udawana kamera

Kamery nie ma przy stole (brak długiego kabla), więc zastąpiło ją nagranie:

- film 5 przekonwertowany ffmpeg do MJPEG 1280 × 720, co druga klatka (120 fps), z oryginalnymi czasami klatek;
- kalibracja przeskalowana ×2/3;
- narzędzie (file-based app w scratchpadzie) podaje klatki do `FoosballAnalysis.Run` przez `IFrameSource` w tempie
  nagrania: klatka jest dostępna dopiero w chwili swojego PTS. Bierze co stride-tą klatkę, a kolejka o długości
  `queueLength` wyrzuca najstarszą, gdy analiza nie nadąża;
- opóźnienie to czas od zaplanowanego złapania klatki do końca detekcji. Śledzenie dokłada do tego ok. 0,1–0,3 ms.

Pomiar nie jest pesymistyczny, choć na początku tak wyglądało. Plik ma ok. 58 Mb/s, a prawdziwa kamera nad
oświetlonym stołem 79–134 Mb/s ([`camera.md`](camera.md)). Te 17 Mb/s z kroku 6.1 to był prawie czarny obraz.
Dekodowanie obrazu z kamery zajmuje średnio 4,5 ms na klatkę (p99 6,7 ms) bez innego obciążenia, a musi się
zmieścić w 8,3 ms. Razem z analizą trzeba to zmierzyć na kamerze (6.2f).

### Wyniki

Cały film 5 (130 s, 15 601 klatek kamery):

| stride | kolejka | Przetworzone | Zgubione | Opóźnienie p50 / p99 / maks. | Strzały trafione / fałszywe | Gole, autor zgodny |
|---|---|---|---|---|---|---|
| 1 (120 fps) | 4 | 63,5 fps | 47% | 94 / 125 / 186 ms | 5 z 7 / 4 | 2 z 2, 1 z 2 |
| 1 (120 fps) | 1 | 62,2 fps | 48% | 71 / 148 / 181 ms | 5 z 7 / 2 | 2 z 2, 1 z 2 |
| 2 (60 fps) | 4 | 59,9 fps | 0 | 21 / 53 / 85 ms | 5 z 7 / 2 | 2 z 2, 1 z 2 |
| 3 (40 fps) | 4 | 39,9 fps | 0 | 20 / 23 / 49 ms | 6 z 7 / 5 | 2 z 2, 1 z 2 |

Czas na klatkę: sieć 13–15 ms, letterbox 6 ms przy 720p (9 ms przy przeciążeniu), śledzenie 0,1–0,3 ms.
Letterbox działa w wątku czytającym równolegle z siecią, więc o tempie decyduje sieć.

- **Przeciążenie (stride 1) przebiega łagodnie.** Analiza bierze, co zdąży, zwykle co drugą klatkę (przerwa
  2 klatki: 7 052 razy, 3 klatki: 137 razy, najdłuższa 4 klatki). Wynik jest taki sam jak przy stride 2,
  ale kolejki są stale pełne, więc opóźnienie rośnie do ok. 90 ms. Kolejka 1 zamiast 4 obniża medianę tylko do
  71 ms, bo w `Run` czekają jeszcze 2 klatki.
- **Stride 2** mieści się na styk: zapas ok. 2 ms na klatkę, w żadnej sekundzie mniej niż 59 klatek.
- **Autor gola na 119,0 (film 5)** jest „nieznany” we wszystkich przebiegach na żywo, ale też offline na tym
  samym pliku 720p przy pełnych 120 fps. Na 1080p przy 120 fps autor się zgadza (atak, 3,8 km/h). Tor piłki w
  obu wersjach różni się o tysięczne części. Strzał leży na samym progu reguły (`minKmh` 3,0, `minGainKmh` 2,0),
  więc drobna różnica w wygładzonej prędkości go wycina. To nie skutek gubienia klatek, tylko słaby strzał na
  granicy progów. Detekcję na 720p z prawdziwej kamery sprawdzimy w 6.2f.

## `LiveFrameSource` (krok 6.2b)

Udawana kamera z 6.2b podaje każdą klatkę do `LiveFrameSource` (stride i kolejka są tam, nie w narzędziu), z
czasem złapania na zegarze monotonicznym, jak sterownik V4L2. Wątek kamery dekoduje każdą klatkę, tak jak
`CameraFrameSource`, więc dekodowanie musi się zmieścić w 8,3 ms:

- dekodowanie przez ffmpeg (`VideoCapture` z pliku) to 6,3 ms na klatkę. Razem z obciążeniem procesora przez
  letterbox wątek nie nadążał i spóźniał się o sekundy;
- surowy JPEG i `imdecode`, czyli ścieżka backendu V4L2 dla MJPEG: 2,9 ms bez obciążenia, 3,4–4,2 ms w trakcie
  analizy (plik 58 KiB na klatkę). Wątek nie spóźnia się więcej niż o 18 ms. Na kamerze trzeba to sprawdzić (6.2f).

Cały film 5 przez `imdecode`:

| stride | kolejka | `readAhead` | Przetworzone | Zgubione | Opóźnienie p50 / p99 / maks. |
|---|---|---|---|---|---|
| 1 | 1 | 2 | 63,4 fps | 47% | 71 / 82 / 97 ms |
| 1 | 1 | 1 | 64,0 fps | 47% | 54 / 60 / 81 ms |
| 2 | 1 | 1 | 59,9 fps | 0 | 23 / 28 / 68 ms |
| 2 | 4 | 2 | 59,9 fps | 0 | 23 / 27 / 67 ms |

- `readAhead` 1 skraca opóźnienie przy przeciążeniu o ok. 17 ms i nie zmniejsza liczby przetworzonych klatek.
  Bez przeciążenia (stride 2) długość kolejek nie ma znaczenia, bo kolejki są puste.
- Strzały i gole we wszystkich czterech przebiegach jak przy stride 2 w 6.2a (5 z 7 i 2 fałszywe, gole 2 z 2,
  autor 1 z 2).

Udawana kamera jest teraz w repo jako `ReplayCameraSource` (krok 6.2d): nagranie MJPEG, klatka dostępna w chwili
swojego PTS, dekodowanie przez `imdecode`. Służy do powtarzalnych prób, a na żywo obraz daje `CameraFrameSource`.

## Host (krok 6.2d)

`PitchWise.Foosball.Host`, stride 2, kolejka 1, opóźnienie od złapania klatki do policzenia strzałów i goli
(2026-12-19):

| Źródło | Czas | Zgubione klatki | Opóźnienie p50 / p99 / maks. | Wynik |
|---|---|---|---|---|
| nagranie A (`ReplayCameraSource`) | 45 s | 4 z 2702 | 24 / 54 / 100 ms | 0:3, jak offline |
| nagranie B (`ReplayCameraSource`) | 40 s | 2 z 2402 | 24 / 34 / 82 ms | 0:0, jak offline |
| kamera, pusty stół | 54 s | 3 z 3217 | 32 / 49 / 106 ms | 0:0 |

- Zgubione klatki są tylko w pierwszych 0,4 s meczu (rozruch), potem nie ginie żadna.
- Na nagraniu A brakuje przez to strzału z 0,14 s, więc gol z 0,27 s nie ma autora. W prawdziwym meczu nikt nie
  strzela w pierwszej ćwierci sekundy.
- Cały mecz na kamerze, z grą, jest do sprawdzenia w 6.2f.

## Nagranie meczu (krok 6.2e)

Przy `record` true mecz zostawia `match.avi`: każda klatka kamery (120 fps, także te pomijane przez stride), ok. 1 GB na
minutę. `MatchRecorder` przekazuje JPEG-i z kamery do ffmpeg bez ponownego kodowania (kodowanie w OpenCV to ok. 25 ms
na klatkę).

- **Czas.** `t` w `world_state.jsonl` to pozycja w `match.avi`, z błędem do 0,75 klatki (6 ms). `RecordingClock` powtarza
  poprzednią klatkę w miejscu zgubionej i co ok. 12 s jedną pomija, bo zegar kamery jest o 0,07% szybszy.
  Numer klatki `f` to numer z kamery, a nie pozycja w nagraniu.
- **Awaria zapisu.** Mecz trwa dalej, w logu jest ostrzeżenie, a `session.json` nie wskazuje `match.avi` (przy kamerze
  nie powstaje wcale, przy `--video` wskazuje odtwarzane nagranie).
- **Brak ffmpeg** (albo `setsid`): Host nie startuje. ffmpeg działa w osobnej sesji, więc Ctrl+C nie ucina nagrania.

Pomiary (2026-12-19, stride 2, kolejka 1, laptop z GTX 1660 Ti):

| Źródło | Nagrywanie | Opóźnienie p50 / p99 / maks. | Zgubione przez kamerę | Powtórzone / pominięte |
|---|---|---|---|---|
| nagranie A, 45 s | tak | 26 / 62 / 101 ms | – | 0 / 3 |
| nagranie B, 40 s | tak | 26 / 61 / 104 ms | – | 0 / 3 |
| nagranie B, 40 s | nie | 24 / 29 / 81 ms | – | – |
| kamera, 5 min | tak | 32 / 62 / 87 ms | 129 z ok. 35 700 | 128 / 22 |
| kamera, 5 min | nie | 31 / 36 / 88 ms | 0 z 35 726 | – |
| kamera, 5 min | tak | 32 / 36 / 88 ms | 1 z 35 726 | 2 / 24 |

- Zapis nie zgubił żadnej klatki. Analiza zgubiła najwyżej 3 na mecz.
- Gole z A i B są te same co bez nagrywania. Każda klatka `match.avi` jest identyczna z klatką źródła i leży najwyżej
  6 ms od jej czasu. Analiza offline `match.avi` daje te same gole, w czasach różnych o najwyżej 13 ms. Na A różni się
  jeden słaby strzał: na żywo 44,2 s, offline 24,3 s.
- Plik 4,8 GB z kamery czyta się i przewija do ostatniej klatki, a rozjazd czasu po 5 min to ok. 1 ms.
- **Niewyjaśnione:** w pierwszej próbie na kamerze zginęło 129 klatek, prawie wszystkie między 180. a 260. sekundą. W drugiej
  próbie z nagrywaniem to się nie powtórzyło. Do obserwacji w 6.2f.

## Do powtórzenia z kamerą

- fps i opóźnienie na prawdziwej kamerze nad oświetlonym stołem (6.2f);
- opóźnienie od światła do wyniku: tutaj liczone od znacznika klatki, bez czasu ekspozycji i przesyłu z kamery.
