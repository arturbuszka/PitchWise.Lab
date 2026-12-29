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
  próbie z nagrywaniem to się nie powtórzyło. Ciąg dalszy w 6.2f.

## Cały mecz i kamera (krok 6.2f)

Host od 6.2f-1 raportuje kamerę: klatki zgubione przed programem (przerwy w znacznikach) z sekundami, czas
dekodowania i czas od złapania do zdekodowania w wątku kamery. Pomiary z 2026-12-21: stride 2, kolejka 1, nagrywanie
włączone, nic innego w tle.

### Całe nagranie przez Host a offline

Nagranie z kamery (2 min, MJPEG 120 fps) przez `--video`, a potem `foosball analyze --stride 2` na tym samym pliku
i na `match.avi` z Hosta. Wszędzie ta sama kalibracja (fragment A), więc dla fragmentu B jest przesunięta o 10 px.

| Przebieg | Gole (s, autor) | Strzały |
|---|---|---|
| Host, nagranie | 2,26 atak · 11,59 atak · 17,97 pomoc, 0:3 | 12 |
| offline, to samo nagranie | te same gole, czasy i autorzy | te same 12, km/h różne o ≤ 0,16 |
| offline, `match.avi` | 2,27 bez autora · 11,58 atak · 17,97 pomoc, 0:3 | 11: brak 2,13 i 46,22, dodatkowy 26,28 (3,2 km/h) |

- **Host daje to samo co offline** na tym samym pliku. Analiza zgubiła 2 klatki z 7118, tym razem poza strzałami.
- **`match.avi` przy stride 2 to inne klatki.** Plik ma na początku 1,456 s przerwy (rozruch kamery przy
  nagrywaniu), które `RecordingClock` wypełnia 175 powtórzeniami, a co ok. 12 s pomija jedną klatkę. Każde
  powtórzenie i pominięcie zmienia parzystość, więc analiza `match.avi` bierze na zmianę tę samą i drugą połowę klatek
  kamery: 2906 obserwacji piłki z tych samych klatek, 3306 z innych. Różnią się tylko słabe strzały i autor gola
  z 2,27 s (strzał 0,13 s przed golem). Gole i wynik są te same.
- Raport kamery dla nagrania pokazuje 176 klatek „zgubionych” w 1. sekundzie: to ta przerwa w pliku, nie strata.

### Kamera, 5 minut bez gry

Stół był przesunięty: żółta bramka wypadła z kadru (narożniki x = −39). Kalibrację wyznaczyłem z drążków, koła
środkowego i pola karnego. Linie drążków leżą względem prawdziwych drążków tak samo jak w kalibracji A. Gola do
lewej bramki ta próba nie zobaczy. Scena była ciemna.

| Próba | Czas | Analiza | Zgubione przez kamerę | Dekodowanie p50 / p99 / maks. | Złapanie → zdekodowanie p50 / p99 / maks. | Opóźnienie p50 / p99 / maks. | Wynik |
|---|---|---|---|---|---|---|---|
| nagranie (`--video`) | 119 s | 60 fps, 2 zgubione | – | 5,6 / 7,8 / 13,0 ms | 6,3 / 9,9 / 38 ms | 26 / 43 / 104 ms | 0:3 |
| kamera 1 | 264 s | – | kamera odłączona | – | – | – | – |
| kamera 2 | 291 s | 60 fps, 2 zgubione | 1098 (109.–200. s) | 5,5 / 12,1 / 15,2 ms | 13,9 / 52 / 70 ms | 34 / 72 / 97 ms | 0:0 |
| kamera 3 | 299 s | 60 fps, 3 zgubione | 26 (114., 149.–151., 218. s) | 5,3 / 8,0 / 14,7 ms | 13,6 / 18,8 / 55 ms | 34 / 44 / 100 ms | 0:0 |

- **Próba 1:** po 264 s kamera zniknęła z USB (`USB disconnect`), a po sekundzie wróciła sama, już jako SuperSpeed
  (USB 3). Wcześniej działała jako high-speed (USB 2). Wtyk nie trzyma pewnie. Host zakończył się wyjątkiem, jak
  przewiduje 6.2d.
- **Bez gry 0:0 i 0 strzałów** w obu pełnych próbach.
- **Straty idą w parze z ogonem dekodowania.** Gdy dekodowanie p99 przekracza 8,3 ms, wątek kamery zostaje w tyle
  (p99 do 52 ms). Cztery bufory V4L2 (`bufferCount`) to 33 ms, potem sterownik gubi klatki. Mediana dekodowania jest
  we wszystkich próbach ta sama (5,3–5,6 ms), różni się tylko ogon. W próbie 2 straty trwały ok. 90 s i ustały, tak
  jak w 6.2e (180.–260. s).
- **Obciążenie co 2 s (próba 3):** Host zajmuje ok. 1,9 rdzenia, cały procesor 42–49%, 3,0–3,5 GHz przy
  90–100 °C. GPU 73–74% na limicie mocy (ok. 58 W). Przy stratach w 149.–151. s Host miał krótki skok do 2,0
  rdzenia, ale temperatura i taktowanie nie odróżniają chwil ze stratami od reszty. Próba 2 nie była próbkowana.
- **Złapanie → zdekodowanie na kamerze ma medianę 13,6 ms, na nagraniu 6,3 ms.** Znacznik sterownika jest
  wcześniejszy niż chwila, gdy JPEG dociera do programu (przesył z kamery).
- Opóźnienie od złapania do wyniku: p50 34 ms, p99 44–72 ms. Analiza nadąża (60 fps) we wszystkich próbach.

Otwarte: wątek kamery dekoduje każdą klatkę, także pomijane przez stride, a ogon dekodowania przekracza okres
klatki. Kandydaci: dekodować tylko klatki brane do analizy (nagranie i tak bierze surowy JPEG) albo więcej buforów
V4L2.

## Tablica na TV (krok 6.3)

Pomiar z 2026-12-29: RTX 5060, stride 1, nagrywanie włączone, całe nagranie z kamery przez `--video`, strona w Firefoksie
bez okna (headless) na tym samym laptopie. `BoardState.FrameAt` to czas złapania klatki, która zmieniła stan. Strona
porównuje go z zegarem, gdy nowy wynik jest w dokumencie i po dwóch `requestAnimationFrame`.

| Gol | Złapanie klatki → nowy wynik na stronie | Od przekroczenia linii |
|---|---|---|
| 2,26 s | 17 ms | ok. 0,32 s |
| 11,58 s | 15 ms | ok. 0,32 s |
| 17,96 s | 12 ms | ok. 0,32 s |
| 2,26 s, drugi mecz w tym samym programie | 11 ms | ok. 0,32 s |

- **Prawie cały czas to `holdSeconds` (0,3 s):** gol jest uznawany dopiero, gdy piłka przez tyle nie wróci na stół. Druga
  kolumna to pomiar, trzecia to pomiar plus `holdSeconds` i zaokrąglenie do klatki.
- Pomiar nie obejmuje odświeżania ekranu (do ok. 2 klatek, 33 ms przy 60 Hz) ani opóźnienia telewizora.
- **Strona nie spowalnia analizy.** 14 236 klatek, 0 zgubionych, opóźnienie p50 / p99 / maks. 9 / 11 / 29 ms, jak bez strony.
  Wynik ten sam: 0:3, 11 strzałów. W trakcie meczu przeglądarka była odświeżona, zabita i otwarta od nowa, za każdym
  razem od razu z aktualnym stanem. W osobnej próbie była zamrożona na 20 s: 0 zgubionych, po odmrożeniu od razu 0:3.
- Po restarcie Hosta otwarta strona łączy się sama.

## Gracze (krok 6.4)

Próba z 2026-12-29: RTX 5060, stride 1, nagrywanie włączone, całe nagranie z kamery przez `--video`, strona TV i `/players`
w dwóch osobnych Firefoksach bez okna (headless) na tym samym laptopie.

- **Wynik ten sam co w 6.3:** 0:3, gole w 2,26, 11,58 i 17,96 s, 11 strzałów. Nicki wybrane po starcie meczu są w
  `players.json` i `result.json`, także po `foosball stats`.
- **Strony nie spowalniają analizy:** 14 236 klatek, 0 zgubionych, opóźnienie p50 / p99 / maks. 9 / 11 / 31 ms. W trakcie
  meczu obie strony były odświeżane, przeglądarka graczy zabita, a przeglądarka TV zamrożona na 20 s.
- **Log pokazuje 176 klatek zgubionych przez kamerę, 174 w pierwszej sekundzie.** Te 174 to przerwa w samym nagraniu: druga
  klatka ma czas 1,456 s. Host ich nie gubi.
- Układ `/players` sprawdzony w ramkach 360×640 i 320×568, TV w 1920×1080 i 1280×720.

Do sprawdzenia: prawdziwy telefon z klawiaturą ekranową, dwa okna z TV na HDMI, mecz z kamerą.

## Klipy goli (krok 6.5)

Pomiar z 2026-12-29: RTX 5060, stride 1, nagrywanie włączone, nagranie z kamery przez `--video`. Krótkie próby to pierwsze
30 s nagrania, w których padają wszystkie trzy gole.

| Próba | Klipy | Opóźnienie p50 / p99 / maks. | Zgubione przez analizę | Pamięć programu, maks. |
|---|---|---|---|---|
| 30 s | nie | 11 / 16 / 32 ms | 0 z 3431 | 1,34 GB |
| 30 s | tak | 11 / 19 / 31 ms | 0 z 3431 | 1,49 GB |
| do 3 goli | tak | 11 / 19 / 30 ms | 0 z 2020 | 1,54 GB |
| całe nagranie | tak | 11 / 16 / 36 ms | 0 z 14 236 | 1,49 GB |

- **Klipy nie gubią klatek.** Podnoszą p99 z 16 do 19 ms, gdy się kodują, i zajmują ok. 0,15–0,2 GB pamięci. Wynik całego
  nagrania ten sam: 0:3, 11 strzałów.
- Mediana była w 6.4 niższa (9 ms), ale tego dnia 11 ms daje też próba bez klipów, więc to nie ich skutek.
- **Klip pokazuje gola:** na klatce o czasie z `clips.json` piłka w każdym z trzech klipów właśnie mija linię. Klip 5 s ma
  601 klatek i ok. 10 MB.
- **Przeglądarka:** Firefox odtwarza klip 120 fps bez zgubionej klatki, także czterokrotnie zwolniony.
- **Koniec meczu po ostatnim golu** jest na tablicy 2,4 s po jego uznaniu, bo Host czeka na klip (zmienione w 6.6).
- Koder `libopenh264` nie zajmuje karty graficznej. `h264_nvenc` był szybszy (1,7 zamiast 2,3 s na klip), ale dekoder
  zgłosił błąd w jego pliku; przyczyna niezbadana.

## Powtórka na TV (krok 6.6)

Pomiar z 2026-12-29: RTX 5060, stride 1, klipy i nagrywanie włączone, nagranie z kamery przez `--video`, strona TV w Firefoksie
bez okna (headless) na tym samym laptopie. Próby po 30 s szły na przemian; wszystkie trzy gole padają w pierwszych 18 s.

| Próba | Powtórki | Opóźnienie p50 / p99 / maks. | Zgubione przez analizę | Pamięć programu, maks. |
|---|---|---|---|---|
| 30 s | nie | 9 / 11 / 28 ms | 0 z 3430 | 1,48 GB |
| 30 s | tak | 9 / 11 / 28 ms | 0 z 3430 | 1,45 GB |
| 30 s | tak | 9 / 11 / 28 ms | 0 z 3430 | 1,45 GB |
| 30 s | nie | 9 / 11 / 29 ms | 0 z 3430 | 1,44 GB |
| całe nagranie | tak | 9 / 11 / 27 ms | 0 z 14 236 | 1,46 GB |

- **Powtórka nie spowalnia analizy.** Wynik całego nagrania ten sam: 0:3, 11 strzałów, 3 klipy, 0 klatek zgubionych przez zapis.
- Opóźnienie jest niższe niż w 6.5 (tam p99 16–19 ms). Tego dnia dotyczy to też prób bez powtórek, więc to nie ich skutek.
  Klipy są teraz krótsze, ale przyczyna nie była badana.
- **Każdy gol ma jedną powtórkę**, 5,3–6,3 s, bez zgubionej klatki wideo.
- **Od zmiany wyniku do startu powtórki:** 3,3–3,5 s w środku meczu, 1,6–1,7 s po ostatnim golu. Przy klipach od 4 s przed linią
  było 4,6–5,2 s i 2,3–3 s, dlatego `clipSecondsBefore` to teraz 2.
- **„Wygrywa…” jest od razu po ostatnim golu**, nie po zakodowaniu klipu, i przerywa powtórkę wcześniejszego gola.
- Na stronie sprawdzone też: spacja w meczu i po nim, odświeżenie w połowie powtórki, brak pliku, wideo zatrzymane w
  połowie, nick z HTML. Za każdym razem zostaje tablica.

Do sprawdzenia: prawdziwy TV (płynność i czytelność z daleka), mecz z kamerą i czy goście nie wznawiają gry przed końcem
powtórki, ok. 10 s po golu.

## Do powtórzenia z kamerą

- fps i opóźnienie na prawdziwej kamerze nad oświetlonym stołem (6.2f);
- opóźnienie od światła do wyniku: tutaj liczone od znacznika klatki, bez czasu ekspozycji i przesyłu z kamery.
