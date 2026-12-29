# PitchWise.Foosball — architektura i plan budowy

System statystyk dla piłkarzyków 1v1 w barze. Kamera nad stołem i YOLO śledzą piłkę i figurki,
czujniki IR liczą gole, a podajnik sam wprowadza piłkę. Goście widzą wynik i statystyki na żywo
na telewizorze, a bar może robić rankingi (np. najszybszy strzał wieczoru).

## Założenia

- Mecze 1v1, jeden stół (mniejszy), jaskrawa **matowa piłka** dobrana pod kamerę, w kolorze, którego nie ma na stole.
- Do testów służy mały stół: boisko 585 × 342 mm, 6 drążków po 3 figurki (`configs/foosball/table.json`).
  Liczba drążków pochodzi z konfiguracji, więc docelowy stół w barze to tylko inny plik.
- Bar to nie laboratorium: własne oświetlenie LED stołu, elektronika schowana, start jednym przyciskiem.
- Obsługuje to barman, więc system kalibruje się raz i potem działa bez ingerencji.
- **Gol liczy czujnik IR** (źródło prawdy). Kamera tylko go potwierdza i dostarcza resztę statystyk.
- Opóźnienie ekranu do ~1 s jest akceptowalne (to wyświetlanie, nie sterowanie).
- Poza zakresem na teraz: kamery boczne i w bramkach. Architektura je przewiduje (bufor wideo, zdarzenie „gol” jako wyzwalacz).

## Sprzęt

| Element | Rola |
|---|---|
| Kamera z migawką globalną, 120+ fps, USB3 | Obraz z góry stołu |
| Stelaż + oświetlenie LED | Stała geometria i światło niezależne od baru |
| Mini PC z kartą NVIDIA (albo Jetson Orin) | YOLO na żywo, cały system |
| ESP32 + 2 bariery IR | Wykrywanie goli |
| Podajnik (silnik/serwo) | Wprowadzanie piłki po golu |
| Telewizor | Tablica wyników |
| Laptop, później telefon lub tablet | Wybór graczy na stronie `/players` |

## Przepływ danych

```mermaid
flowchart LR
    CAM[Kamera 120 fps] --> CAP[Przechwytywanie]
    CAP --> YOLO[YOLO: piłka + figurki]
    CAP --> BUF[Bufor wideo]
    YOLO --> TRK[Śledzenie: piłka, drążki]
    TRK --> OBS[FrameObservation]
    OBS --> ENG[Engine + reguły piłkarzyków]
    ESP[ESP32: IR, podajnik] <--> HW[Hardware]
    HW --> ENG
    ENG --> EV[Zdarzenia i statystyki]
    EV --> DB[(Foldery meczów)]
    EV --> LIVE[SignalR: TV, strona graczy]
    EV -- gol --> BUF
    BUF --> CLIP[Klip powtórki]
    DB -- rankingi --> LIVE
    CLIP --> LIVE
```

Kontrakt między wizją a logiką gry to `FrameObservation` z `PitchWise.Engine`:
pozycja piłki i „zawodników” w metrach. **Engine nigdy nie widzi pikseli.**
Drążki trafiają do Engine jako wirtualni zawodnicy (stała współrzędna drążka, druga współrzędna
z obrazu), dzięki czemu `PossessionTracker` działa bez zmian.

## Projekty

| Projekt | Zależy od | Odpowiedzialność |
|---|---|---|
| `PitchWise.Engine` | — | **Bez zmian.** Filtr piłki, posiadanie, silnik reguł |
| `PitchWise.Foosball` | Engine | Model stołu (wymiary, drążki), konfiguracja, `EngineConfig` dla piłkarzyków, reguły: gol, strzał, prędkość, podanie między drążkami |
| `PitchWise.Foosball.Vision` | Foosball, OpenCvSharp4, OnnxRuntime | Źródła klatek (plik, kamera), detektor YOLO, kalibracja stołu, śledzenie piłki i drążków, budowa `FrameObservation` |
| `PitchWise.Foosball.Hardware` | Foosball | Protokół szeregowy z ESP32: gole IR, podajnik, przyciski |
| `PitchWise.Foosball.Host` | wszystkie powyższe | Usługa w barze: pipeline na żywo, SignalR dla TV i strony graczy, bufor wideo i klipy |
| `PitchWise.Cli` | + Foosball.Vision | Komenda `foosball` do analizy nagrań offline, ten sam format wyjścia co `analyze` |
| `firmware/` | — | Kod ESP32 |
| `tools/training/` | — | Dataset i trening YOLO (Python), eksport do ONNX |
| `tests/PitchWise.Foosball.Tests` | — | Testy jednostkowe i testy na oznaczonych klatkach |

Zasady:
- `PitchWise.Engine` i `PitchWise.GameState` nie są modyfikowane. Foosball dodaje rzeczy obok.
- Biblioteki Foosball nie zależą od `PitchWise.GameState` ani `PitchWise.App.Core`.
- Wyjście offline jest zgodne z komendą `analyze`: `result.json`, `world_state.jsonl`, wideo z nakładką.
  Dzięki temu działa `WorldStateReplay` i aplikacja desktopowa.

## Statystyki

Gole, strzały i celność, prędkość strzału (maks. i średnia), posiadanie per drążek i gracz,
podania między drążkami, mapa cieplna piłki, czas meczu. Później: wykrywanie niedozwolonego kręcenia (z obrotu drążków).

---

## Plan budowy

Każdy krok ma **cel** (po co), **zakres** (co dokładnie) i **gotowe, gdy** (jak sprawdzić).
Jeden krok = jeden mały commit. Kroki odhaczamy tutaj.

### Etap 0 — Własny stół (równolegle z etapami 1–2)

Budujemy pełnowymiarowy stół (boisko ok. 1,2 × 0,7 m, 8 drążków), od początku zaprojektowany pod system.
Do tego czasu dane zbieramy na stole testowym.

- [ ] **0.1 Wymagania i wymiary**
  - Cel: jedna lista wszystkiego, co stół ma pomieścić, zanim powstanie projekt.
  - Zakres: wymiary boiska i drążków; miejsca na kamerę górną, kamery na szynach do powtórek, kamery za bramkami,
    bariery IR, podajnik, ekrany LCD na reklamy, oświetlenie, elektronikę i prowadzenie kabli.
  - Gotowe, gdy: `docs/foosball/table-build.md` z wymiarami i listą.
- [ ] **0.2 Projekt CAD i lista zakupów**
  - Cel: wiedzieć, co kupić i wydrukować.
  - Zakres: rama z profili 2020 (z nogami i stelażem kamery jako jedna konstrukcja), części do druku, lista zakupów z kosztami.
  - Gotowe, gdy: model CAD i lista zakupów w `docs/foosball/table-build.md`.
- [ ] **0.3 Rama, nogi i stelaż kamery**
  - Gotowe, gdy: rama złożona, poziom i kąty sprawdzone, kamera wisi sztywno nad środkiem boiska.
- [ ] **0.4 Boisko, drążki i figurki**
  - Gotowe, gdy: da się zagrać mecz, drążki chodzą lekko i bez luzu, figurki wytrzymują mocne strzały.
- [ ] **0.5 Bramki z miejscem na IR i podajnik**
  - Gotowe, gdy: piłka po golu trafia w miejsce, gdzie zmieszczą się bariery IR (5.2) i podajnik (5.4).
- [ ] **0.6 Konfiguracja stołu**
  - Gotowe, gdy: `configs/foosball/table.json` opisuje nowy stół, zmierzony miarką, i testy przechodzą.

### Etap 1 — Szkielet i dane

- [x] **1.1 Szkielet projektów**
  - Cel: mieć miejsce na kod, zanim powstanie kod.
  - Zakres: puste projekty `PitchWise.Foosball`, `PitchWise.Foosball.Vision`, `tests/PitchWise.Foosball.Tests`, dodane do `PitchWise.slnx`.
  - Gotowe, gdy: `dotnet build` i `dotnet test` przechodzą, jeden test-placeholder jest zielony.
- [x] **1.2 Model stołu**
  - Cel: jedno miejsce prawdy o geometrii stołu (jak `PitchModel` dla boiska).
  - Zakres: wymiary boiska, położenia drążków (liczba z konfiguracji), przypisanie drążków do graczy, wymiary bramek. Wartości z konfiguracji.
  - Gotowe, gdy: testy sprawdzają, że drążki leżą na boisku i są symetryczne między stronami.
- [x] **1.3 Nagrania testowe**
  - Cel: materiał do pracy niezależny od baru.
  - Zakres: 10–20 min gry z góry (najlepiej docelową kamerą, ewentualnie telefon w slow-mo), w tym mocne strzały, zasłonięcia, gole.
  - Gotowe, gdy: pliki opisane w `docs/foosball/recordings.md` (co jest na którym, fps, rozdzielczość). Wideo poza repo.
- [x] **1.4 Wycinanie klatek do oznaczania**
  - Cel: dane do treningu YOLO.
  - Zakres: skrypt w `tools/training/` wybierający różnorodne klatki (co N-ta + klatki z szybkim ruchem).
  - Gotowe, gdy: ~500–1000 klatek w katalogu, gotowych do importu w CVAT albo Roboflow.
  - Zrobione inaczej: klatki próbkuje Roboflow przy uploadzie (~3/s), bez własnego skryptu.
- [x] **1.5 Oznaczenie danych**
  - Cel: zbiór uczący.
  - Zakres: klasy `ball` i `figure`. Podział train/val/test.
  - Gotowe, gdy: eksport w formacie YOLO i krótki opis klas i zasad oznaczania w `tools/training/README.md`.

### Etap 2 — YOLO

- [x] **2.1 Pierwszy trening**
  - Cel: działający model, nawet słaby.
  - Zakres: mały model (np. YOLO11n), domyślne ustawienia, trening w Colab albo lokalnie.
  - Gotowe, gdy: zapisane mAP dla `ball` i `figure` na zbiorze val.
- [x] **2.2 Eksport do ONNX**
  - Cel: model gotowy do .NET.
  - Zakres: eksport, opis w `docs/MODELS.md`, plik modelu poza repo (jak reszta modeli).
  - Gotowe, gdy: model ładuje się w ONNX Runtime i zwraca wyjście o oczekiwanym kształcie.
- [x] **2.3 Ocena na trudnych przypadkach**
  - Cel: wiedzieć, gdzie model zawodzi, zanim zbudujemy na nim resztę.
  - Zakres: recall piłki osobno dla: piłka swobodna, szybki strzał, częściowe zasłonięcie.
  - Gotowe, gdy: tabela wyników w `docs/foosball/eval.md` i decyzja: wystarczy / dooznaczyć dane.
- [ ] **2.4 Klasa `hand`**
  - Cel: reguły pomijają chwile, gdy ktoś przenosi piłkę ręką (w 4.3 ręka dawała fałszywe strzały; na razie
    odcina je heurystyka ostrego narastania prędkości, `shots.md`).
  - Zakres: dooznaczenie rąk na obecnych klatkach (plus klatki z rękami z filmów 4 i 5), dotrenowanie od `best-v4.pt`
    z trzema klasami, eksport do ONNX 1280×736, detektor zwraca ręce, a informacja „ręka nad stołem” trafia do reguł (jak, do ustalenia: `FrameObservation` jest w Engine).
  - Gotowe, gdy: recall piłki i figurek nie gorszy niż v4 (`eval.md`), ręce wykrywane na filmach 4 i 5.

### Etap 3 — Vision na nagraniach

- [x] **3.1 Źródło klatek z pliku**
  - Cel: jednolity sposób podawania klatek (później podmienimy na kamerę).
  - Zakres: interfejs źródła klatek + implementacja dla pliku wideo, z numerem klatki i znacznikiem czasu.
  - Gotowe, gdy: test czyta krótkie wideo i zgadza się liczba klatek oraz fps.
- [x] **3.2 Detektor YOLO**
  - Cel: piłka i figurki na pojedynczej klatce, w pikselach.
  - Zakres: interfejs detektora + implementacja ONNX (preprocessing, NMS). Bez śledzenia.
  - Gotowe, gdy: test na kilku oznaczonych klatkach znajduje piłkę w zadanej tolerancji.
- [x] **3.3 Komenda CLI z nakładką**
  - Cel: zobaczyć detekcję na całym nagraniu.
  - Zakres: `foosball detect wejście.mp4 wyjście.mp4` rysuje boksy i wypisuje % klatek z piłką.
  - Gotowe, gdy: wideo z boksami i liczba na wyjściu.
- [x] **3.4 Kalibracja stołu**
  - Cel: przejście z pikseli na metry.
  - Zakres: 4 narożniki boiska → homografia, zapis do pliku kalibracji. Narożniki podawane ręcznie (z pliku/argumentu).
  - Gotowe, gdy: test: narożniki obrazu mapują się na narożniki modelu stołu z błędem < 2 mm.
- [ ] **3.5 Korekcja dystorsji**
  - Cel: proste linie stołu na obrazie z szerokiego obiektywu.
  - Zakres: kalibracja szachownicą (jednorazowa), parametry w pliku, zastosowanie przed homografią.
  - Gotowe, gdy: błąd reprojekcji zapisany, linie boiska proste na podglądzie.
  - **Odłożone do kamery docelowej** (2026-11-23). Na iPhonie 13 mini (film 5) długie krawędzie stołu
    wyginają się o 0,8–1,8 px, w tę samą stronę u góry i u dołu, więc to nie dystorsja. Dopasowany k1
    zmienia pozycje na boisku o ok. 0,3 mm (ostrożnie do 1,5 mm), a paralaksa piłki to ok. 8 mm przy
    bramce. Nagrania szachownicy (IMG_0454–0458) nie obejmują brzegów kadru i są prawie bez pochyleń,
    więc nie nadają się do kalibracji.
- [x] **3.6 Śledzenie piłki**
  - Cel: gładka trajektoria, która przeżywa krótkie zasłonięcia.
  - Zakres: detekcja → `BallObservation` → `BallFilter` z `EngineConfig` dla piłkarzyków.
  - Gotowe, gdy: na nakładce widać trajektorię, a w krótkich zasłonięciach pozycja jest przewidywana.
- [x] **3.7 Pozycje drążków**
  - Cel: wiedzieć, gdzie są figurki każdego drążka.
  - Zakres: figurki z detektora przypisane do drążków po współrzędnej wzdłuż stołu, przesunięcie drążka z ich położenia.
  - Gotowe, gdy: na nakładce każdy drążek ma swoją pozycję i nie skacze między klatkami.
- [x] **3.8 Budowa `FrameObservation`**
  - Cel: zamknąć kontrakt wizja → Engine.
  - Zakres: piłka + drążki jako wirtualni zawodnicy. Zapis `world_state.jsonl` jak w `analyze`.
  - Gotowe, gdy: plik odtwarza się przez `WorldStateReplay`.
- [x] **3.9 Podgląd w PitchWise.App**
  - Cel: oglądać wynik śledzenia w aplikacji, a nie tylko w pliku wideo.
  - Zakres: wybór nagrania piłkarzyków; brak kalibracji → klikanie 4 rogów na klatce (2 przy żółtej bramce,
    2 przy czerwonej, lupa, strzałki, podgląd obrysu i drążków), brak analizy → liczenie z podglądem na żywo. Obraz z piłką, śladem, drążkami i figurkami, obok stół
    z góry w metrach. Pauza, przewijanie, włączanie warstw. App korzysta z `Foosball.Vision`, nie odwrotnie.
  - Gotowe, gdy: film 5 odtwarza się w App z nakładką.

- [x] **3.10 Poprawka domyślnych przełączników w App (piłka nożna)**
  - Cel: pierwsza klatka analizy piłkarskiej z nakładką.
  - Zakres: `OverlayOptions.Default => new()` na `record struct` daje same `false` (struktura pomija
    wartości domyślne), więc do pierwszego kliknięcia przełącznika nakładka jest wyłączona. Ten sam błąd
    złapał test w 3.9a dla `FoosballOverlayOptions`.
  - Gotowe, gdy: test, że `OverlayOptions.Default` ma włączone warstwy, i pierwsza klatka z nakładką.

- [x] **3.11 Wydajność analizy**
  - Cel: ~25–30 klatek/s analizy na GTX 1660 Ti, bez TensorRT.
  - Zakres, po kolei, bo pomiar decyduje o reszcie:
    - 3.11a pomiar czasu na klatkę: dekodowanie, letterbox, sieć, dekodowanie wyników, śledzenie, nakładka;
    - 3.11b dekodowanie i letterbox w osobnym wątku niż sieć;
    - 3.11c wejście ONNX 1280×736 zamiast 1280×1280 (ponowny eksport z `best-v4.pt`);
    - 3.11d FP16 na CUDA EP: odrzucone, na GTX 1660 Ti sieć jest dwa razy wolniejsza (`eval.md`).
  - Gotowe, gdy: cel osiągnięty albo zmierzone, co go blokuje; detekcje po 3.11c i 3.11d porównane z obecnymi.
  - Wynik: 16 → 60 klatek/s na filmie 5 (bez renderu), detekcje bez zmian.

### Etap 4 — Reguły i statystyki

- [x] **4.1 Posiadanie per drążek i gracz**
  - Cel: pierwsza statystyka z Engine.
  - Zakres: `PossessionTracker` na wirtualnych zawodnikach, dostrojone parametry.
  - Gotowe, gdy: suma posiadania obu graczy ≈ czas z widoczną piłką, wynik w `result.json`.
  - Wynik: posiadanie strefowe, gracze razem 87% (film 5) i 83% (film 4) czasu z widoczną piłką, reszta sporna
    lub luźna. Progi i ograniczenia: `possession.md`.
- [x] **4.2 Prędkość piłki**
  - Cel: dane do „najszybszego strzału”.
  - Zakres: prędkość z filtra, wygładzona, w km/h.
  - Gotowe, gdy: na nakładce prędkość, wartości zgodne z ręcznym pomiarem na kilku strzałach.
  - Wynik: `BallSpeedMeter`, napis przy piłce w `render.mp4` i w App. Na filmach 4 i 5 szczyty w ±7% pomiaru
    ręcznego (1 z 12 −12%, przy odbiciu), ale tylko do ~8 km/h. Mocne strzały do sprawdzenia na nowym nagraniu
    (`speed.md`).
- [x] **4.3 Reguła: strzał**
  - Cel: zdarzenie strzału z prędkością i autorem.
  - Zakres: nagły wzrost prędkości po kontakcie z drążkiem gracza, kierunek ku bramce rywala.
  - Gotowe, gdy: na oznaczonym fragmencie wykryte strzały zgadzają się z ręcznie policzonymi.
  - Wynik: `ShotRule` ze strzałem, autorem, km/h i wynikiem (OnTarget, Wide, Blocked) w `result.json`. Na
    filmach 5 i 4 trafione 6 z 7 i 6 z 10, fałszywe 2 i 1, wynik zgodny 3 z 6 i 6 z 6. Przegapione to słabe strzały
    poniżej 3 km/h. Sprawdzianem będzie nowe nagranie normalnej gry (`shots.md`).
- [x] **4.4 Reguła: gol z obrazu**
  - Cel: gol bez czujników (na nagraniach) i późniejsze potwierdzenie IR.
  - Zakres: piłka znika w strefie bramki po strzale.
  - Gotowe, gdy: wszystkie gole z nagrań wykryte, zero fałszywych.
  - Wynik: `GoalRule` z wynikiem meczu, czasem i autorem (strzał z 4.3) w `result.json`. Na tym stole piłka po golu
    leży widoczna w kieszeni bramki, więc gol to piłka za linią w świetle bramki, która przez 0,3 s nie wróciła na
    stół. Na filmach 4 i 5 wykryte 6 z 6 goli, 0 fałszywych (piłka nad bramką odrzucona), autor zgodny 6 z 6.
    Stół w barze (piłka znika) i potwierdzenie IR do sprawdzenia (`goals.md`).
- [ ] **4.5 Reguła: podanie między drążkami**
  - Cel: dodatkowa statystyka.
  - Zakres: zmiana posiadania między drążkami tego samego gracza.
  - Gotowe, gdy: zdarzenia widoczne w `result.json` i zgodne z nagraniem.
- [x] **4.6 Mapa cieplna i podsumowanie meczu**
  - Cel: pełny `result.json` dla meczu.
  - Zakres: mapa cieplna piłki, statystyki per gracz.
  - Gotowe, gdy: komenda `foosball analyze` daje komplet plików jak `analyze`.
  - Wynik: `heatmap` (czas zmierzonej piłki w komórkach 15 mm i udział połów) i `players` (gole, strzały,
    posiadanie, połowa per gracz) w `result.json`, `heatmap.png` w folderze analizy, tabelka w CLI. Na filmach 4 i 5
    piłka trzyma się jednej bandy, prawdopodobnie przez przechylony stół (`heatmap.md`).
- [x] **4.6c Mapa cieplna w PitchWise.App**
  - Cel: zobaczyć mapę i podsumowanie meczu tam, gdzie ogląda się analizę.
  - Zakres: warstwa „mapa cieplna” na widoku stołu z góry, z `result.json`; podsumowanie per gracz obok.
  - Gotowe, gdy: mapa filmu 5 widoczna w App i zgodna z `heatmap.png`.
  - Wynik: przełącznik „Heatmap” rysuje mapę całego meczu jako tło minimapy (obróconej jak stół na wideo, więc
    względem `heatmap.png` film 5 jest obrócony o 180°), a pod tytułem jest linia z podsumowaniem L / R. Folder bez
    aktualnego `result.json` ma przełącznik wyłączony i podpowiedź, żeby uruchomić `foosball stats`.

### Etap 5 — Sprzęt

- [ ] **5.1 Protokół ESP32 ↔ PC**
  - Cel: ustalony format wiadomości, zanim powstanie kod po obu stronach.
  - Zakres: opis w `docs/foosball/protocol.md` (gol, przycisk, polecenia podajnika, heartbeat).
  - Gotowe, gdy: dokument zaakceptowany.
- [ ] **5.2 Firmware: bariery IR**
  - Cel: pewne wykrywanie gola.
  - Zakres: odczyt barier, eliminacja drgań, wysyłanie zdarzeń.
  - Gotowe, gdy: 50 wrzuconych piłek = 50 zdarzeń.
- [ ] **5.3 `Foosball.Hardware`: odczyt zdarzeń**
  - Cel: gole z IR w .NET.
  - Zakres: połączenie szeregowe, parser, ponowne łączenie po odłączeniu.
  - Gotowe, gdy: test z symulowanym portem + test na prawdziwym ESP32.
- [ ] **5.4 Firmware + sterowanie podajnikiem**
  - Cel: wprowadzanie piłki po golu.
  - Zakres: polecenie „podaj”, potwierdzenie wykonania, zabezpieczenie przed zacięciem.
  - Gotowe, gdy: 20 podań bez zacięcia.

### Etap 6 — Na żywo w barze

- [x] **6.1 Źródło klatek z kamery**
  - Cel: ten sam pipeline na żywo.
  - Zakres: implementacja źródła klatek dla kamery, pomiar rzeczywistego fps.
  - Gotowe, gdy: stabilne 120 fps przez 10 minut.
  - Kamera: Decxin 3081 V1 (AR0234, migawka globalna), MJPEG 1280×720 przy 120 fps. Mimo złącza „USB3.0” zgłasza
    się jako USB 2, ale to wystarcza: nad oświetlonym stołem strumień ma 79–134 Mb/s i 120 fps bez zgubionych klatek.
  - [x] 6.1a `FoosballAnalysis.Run` przyjmuje dowolne `IFrameSource`. `IFrameSource.FrameCount` jest `null` dla
    źródła bez końca, a postęp ma wtedy `Planned` = 0.
  - [x] 6.1b `CameraFrameSource` (V4L2 przez OpenCV) i `configs/foosball/camera.json` (urządzenie po nazwie, tryb,
    ekspozycja, wzmocnienie, fokus). Ustawienia, których kamera nie przyjęła, są w `Mismatches`. Czas klatki to
    znacznik ze sterownika: średnio 8,33 ms, maks. 12 ms. Brak klatek kończy się wyjątkiem po ok. 10 s (timeout
    OpenCV, nie da się go ustawić z OpenCvSharp).
  - [x] 6.1c `FrameRateMeter` i komenda `foosball camera`, progi w sekcji `stability` w `camera.json`.
  - Wynik: 10 minut, 72 047 klatek, 120,08 fps, najmniej 119 w sekundzie, 0 zgubionych (`camera.md`). Pomiar był na
    ciemnej scenie, więc trzeba go powtórzyć nad oświetlonym stołem. Detekcja nie nadąża za 120 fps (ok. 20 klatek/s),
    to temat 6.2.
- [x] **6.2 Host: pipeline na żywo**
  - Cel: działający system bez UI.
  - Zakres: usługa łącząca kamerę, detekcję i Engine. Gol z obrazu (`GoalRule`); bariery IR dojdą w etapie 5.
  - Gotowe, gdy: mecz na żywo daje poprawny `result.json`, opóźnienie zmierzone.
  - [x] 6.2a Pomiar fps przetwarzania (`live.md`). Na udawanej kamerze (film 5 w 720p, 120 fps) analiza robi
    najwyżej ok. 62 fps, bo sieć zajmuje 13–15 ms. Decyzja: stride 2 (60 fps), 0 zgubionych klatek, opóźnienie
    p50 21 ms. Przy stride 1 ginie 47% klatek, a opóźnienie rośnie do ok. 90 ms. FP16 pominięte (3.11d).
  - [x] 6.2b `LiveFrameSource`: własny wątek na kamerze, stride, kolejka wyrzucająca najstarsze, czas złapania
    (`VideoFrame.CapturedAt`, zegar monotoniczny jak w V4L2), `Run` z `readAhead`. Na udawanej kamerze przy
    stride 2: 60 fps, 0 zgubionych, opóźnienie p50 23 ms. Przy stride 1, kolejce 1 i `readAhead` 1: p50 54 ms
    (`live.md`).
  - [x] 6.2c `FoosballMatch`: mecz liczony klatka po klatce, ten sam kod dla nagrania (`FoosballResult.FromWorldState`)
    i na żywo. `Add` zwraca nowe strzały i gole, `Score` to bieżący wynik. `Run` ma `onObservation` z czasem złapania
    klatki. `result.json` czterech analiz nagrania z kamery jest identyczny jak przed zmianą.
  - [x] 6.2d Projekt `PitchWise.Foosball.Host` i `configs/foosball/live.json`.
    - [x] 6.2d-1 `ReplayCameraSource` (nagranie MJPEG w tempie kamery, do powtarzalnych prób bez gry przy stole),
      `LiveFrameSource.Stop` (koniec meczu bez wyjątku) i `FoosballAnalysis.SaveFolder` wspólne dla `analyze` i Host.
    - [x] 6.2d-2 Host: `live.json`, jeden mecz na uruchomienie, koniec po golach, czasie albo Ctrl+C. Na nagraniu
      z kamery (fragmenty A i B) te same gole co offline, na kamerze 60 fps i opóźnienie p50 32 ms (`live.md`).
  - [x] 6.2e Nagranie meczu (`match.avi`) i zgodność czasu z nagraniem.
    - [x] 6.2e-1 `MatchRecorder`: surowe JPEG-i z kamery (`VideoFrame.Jpeg`) trafiają przez ffmpeg do AVI bez ponownego
      kodowania, w osobnym wątku. `RecordingClock` trzyma klatkę na miejscu jej czasu (tolerancja 0,75 klatki, bo
      zwykłe zaokrąglenie przy drganiach znaczników gubiło 3,7% klatek). AVI 4,9 GB czyta się i przewija co do klatki.
    - [x] 6.2e-2 Nagrywanie w Host: klucze `record` i `recordQueueLength`, `session.json` wskazuje `match.avi`, awaria
      zapisu nie przerywa meczu, a bez ffmpeg Host nie startuje. Na A i B te same gole na żywo i offline z `match.avi`,
      5 min na kamerze z rozjazdem czasu ok. 1 ms (`live.md`).
    - [x] 6.2e-3 Odtwarzacz w App przy stride 2. Liczył klatki jako liczbę obserwacji, więc pokazywał tylko pierwszą
      połowę nagrania, a zegar brał czas obserwacji o numerze klatki wideo. Teraz gra całe nagranie do ostatniej
      obserwacji, a czas bierze ze zdekodowanej klatki.
  - [x] 6.2f Mecz na żywo na kamerze: lista, porównanie z offline, opóźnienie.
    - [x] 6.2f-1 Host raportuje kamerę: klatki zgubione przed programem (przerwy w znacznikach, próg `gapPeriods` z
      `camera.json`) z sekundami, czas dekodowania i czas od złapania do zdekodowania w wątku kamery (`CameraReport`).
    - [x] 6.2f-2 Całe 2-minutowe nagranie przez Host daje te same gole, autorów i strzały co offline na tym samym
      pliku. Offline z `match.avi` przy stride 2 bierze częściowo inne klatki, więc różnią się słabe strzały, a gole
      zostają. Kamera 5 min bez gry: 0:0, 60 fps, opóźnienie p50 34 ms. Klatki gubione przez kamerę (26 i 1098 w dwóch
      próbach) idą w parze z ogonem dekodowania w wątku kamery (p99 8,0 i 12,1 ms przy limicie 8,3) (`live.md`).
- [x] **6.3 Tablica wyników na TV**
  - Cel: wrażenia dla gości.
  - Zakres: SignalR + prosta strona: wynik, ostatni strzał (km/h), ranking wieczoru.
  - Gotowe, gdy: wynik na ekranie zmienia się < 1 s po golu.
  - [x] 6.3a Host działa cały wieczór: mecz po meczu, start i koniec przyciskiem na stronie (`MatchControl`), awaria
    kamery kończy tylko mecz. `MatchBoard` trzyma aktualny stan tablicy, a mecz nigdy nie czeka na stronę.
  - [x] 6.3b `EveningRanking`: najszybsze strzały wieczoru i liczba meczów z zapisanych `result.json`, od
    `eveningStartHour`. Bez nicków, ranking graczy po 6.4. Mecze z `--video` idą do `data/matches-video`.
  - [x] 6.3c `BoardHub` (SignalR) i strona w `wwwroot` bez frameworka, klient SignalR w repo. Każda wiadomość to cały
    stan, wysyłany też zaraz po połączeniu. TV to przeglądarka na tym samym komputerze przez HDMI (`url` w `live.json`).
  - [x] 6.3d Pomiar na nagraniu: nowy wynik w przeglądarce 11–17 ms po złapaniu klatki, na której gol został uznany,
    czyli ok. 0,32 s po przekroczeniu linii (`holdSeconds` 0,3 s) (`live.md`). Na prawdziwym TV i z kamerą nad stołem
    do sprawdzenia.
- [x] **6.4 Logowanie graczy**
  - Cel: statystyki przypisane do osób.
  - Zakres: wybór graczy i stron stołu na stronie `/players`, którą serwuje Host, osobnej od strony TV. Na razie na tym
    samym laptopie; układ jest na mały ekran i dotyk, więc na telefonie lub tablecie zadziała bez przebudowy.
  - Odłożone: QR, tablet i otwarcie na sieć. Przyciski i wybór graczy nie mają zabezpieczenia, więc przed otwarciem na
    sieć trzeba je dodać. Otwarcie na sieć to 7.3a, konta graczy nie są planowane.
  - Gotowe, gdy: statystyki meczu zapisane z nickami.
  - [x] 6.4a `players.json` w folderze meczu: kto grał po której stronie. Nick jest też w `result.json`
    (`players.left.nick`), a `foosball stats` bierze go z `players.json`, bo `result.json` liczy od nowa.
  - [x] 6.4b `TablePlayers`: para przy stole i znane nicki (`nicks.json` w katalogu meczów). Para zostaje na następny mecz.
    Zmiana w trakcie poprawia trwający mecz, a między meczami usuwa z tablicy ostatni wynik. `Nick` sprawdza tekst gościa.
  - [x] 6.4c Strona `/players` i `connection.js`, wspólne dla obu stron połączenie i przycisk meczu.
  - [x] 6.4d Nicki na TV, przy najszybszych strzałach i w rankingu wygranych (3 osoby). Wygrywa ten, kto ma więcej goli
    na końcu, także gdy mecz skończył czas albo przycisk.
  - [x] 6.4e Cały mecz z nagrania z wybranymi graczami (`live.md`). Prawdziwy telefon i TV do sprawdzenia.
- [x] **6.5 Bufor wideo i klip po golu**
  - Cel: podstawa pod powtórki.
  - Zakres: bufor ostatnich ~5 s, zapis klipu na zdarzenie „gol”. Powtórka na TV to osobna decyzja, nie ten krok.
  - Gotowe, gdy: każdy gol ma swój klip.
  - [x] 6.5a `FrameBuffer`: ostatnie sekundy z kamery w pamięci, jako jej JPEG-i. `match.avi` da się czytać dopiero po
    meczu, a powtórka ma być możliwa od razu.
  - [x] 6.5b `ClipWriter`: fragment wokół podanej chwili jako MP4 (H.264, 120 fps, do zwalniania), kodowany przez ffmpeg
    w osobnym wątku z niskim priorytetem. Nieudany klip to tylko brak klipu.
  - [x] 6.5c Host: `clips/goal-01.mp4` i lista `clips/clips.json` w folderze meczu, od 4 s (od 6.6d 2 s) przed linią
    do 1 s po niej (klucze `clip…` w `live.json`). Klip gola, który kończy mecz, kończy się razem z meczem.
  - [x] 6.5d Cały mecz z nagrania: trzy gole, trzy klipy, bez zgubionych klatek (`live.md`). Z kamerą do sprawdzenia.
- [x] **6.6 Powtórka gola na TV**
  - Cel: po golu goście widzą krótką powtórkę w zwolnionym tempie.
  - Zakres: klip z 6.5 odtworzony raz na prawie całym ekranie, z wynikiem na pasku u góry, od 1 s przed linią do 0,5 s po
    niej w tempie 0,25×. Nowszy klip zastępuje starszy. Nowy mecz, spacja i Enter chowają powtórkę. Brak klipu lub błąd
    odtwarzania zostawia tablicę. „Wygrywa…” od razu po ostatnim golu, przed kodowaniem klipu.
  - Gotowe, gdy: po golu TV sam odtwarza jego klip i wraca do tablicy, a mecz i analiza tego nie odczuwają.
  - [x] 6.6a Sygnał „klip gotowy” w trakcie meczu (`ClipWriter.OnReady`, `onClip` w `LiveMatch.Play`), gdy plik da się już
    odtworzyć. Błąd odbiorcy nie psuje klipów ani meczu.
  - [x] 6.6b `GoalReplay` w stanie tablicy, klucze `replay…` w `live.json` i adres `/clips/{mecz}/{gol}`. Adres to tylko czas
    meczu i numer gola, a ścieżkę składa z nich Host (`ClipFiles`), więc nagrania i nicki są niedostępne.
  - [x] 6.6c Powtórka na stronie TV (`replay.js`). Obraz pojawia się dopiero, gdy wideo gra, a limit czasu go chowa. Strona
    odtwarza tylko klip, który pojawił się po jej połączeniu, więc po odświeżeniu widać tablicę.
  - [x] 6.6d Wynik od razu po ostatnim golu: `onEnd` w `LiveMatch.Play` i faza `Saving`, w której Host kończy pliki meczu,
    więc przycisku nowego meczu jeszcze nie ma. `clipSecondsBefore` 2 zamiast 4 s, żeby powtórka ruszała szybciej.
  - [x] 6.6e Całe nagranie: trzy gole, trzy powtórki, opóźnienie to samo z powtórką i bez niej, p50 / p99 9 / 11 ms
    (`live.md`). Prawdziwy TV i mecz z kamerą do sprawdzenia.

### Etap 7 — Host w barze

Wcześniej była tu integracja z PitchWise.Platform. Zrezygnowaliśmy z niej (2026-12-29): jeden stół w jednym barze jej nie
potrzebuje, a Host sam ma mecze, graczy, rankingi, klipy i TV. Transmisja na YouTube jest poza planem; gdyby była potrzebna,
wystarczy OBS ze stroną TV jako źródłem.

- [ ] **7.1 Próba przy stole**
  - Cel: sprawdzić na żywo to, co dotąd działało tylko na nagraniu.
  - Zakres: prawdziwe mecze z kamerą nad oświetlonym stołem, TV przez HDMI i strona `/players` obok. Lista „do sprawdzenia” z
    `live.md` (6.2–6.6), poprawki tylko tego, co przeszkadza w grze.
  - Gotowe, gdy: kilka meczów z rzędu ma na TV wynik zgodny z tym, co padło na stole, opóźnienie i zgubione klatki są zapisane
    w `live.md`, a powtórki nie przeszkadzają w grze.
- [ ] **7.2 Historia graczy**
  - Cel: goście mają do czego wracać.
  - Zakres: ranking wszech czasów i statystyki gracza, liczone z zapisanych meczów. Bez bazy danych, dopóki czytanie folderów
    wystarcza.
  - Gotowe, gdy: po restarcie Hosta widać statystyki gracza ze wszystkich jego meczów, a nie tylko z tego wieczoru.
- [ ] **7.3 Klip na telefon**
  - Cel: gość zabiera swojego gola ze sobą.
  - Zakres: kod QR na TV po meczu, który otwiera klipy tego meczu na telefonie w sieci baru.
  - [ ] 7.3a Bezpieczne otwarcie Hosta na sieć: z telefonu gościa da się obejrzeć klipy, ale nie da się zacząć ani skończyć
    meczu ani zmienić graczy.
  - [ ] 7.3b Kod QR i strona z klipami.
  - Gotowe, gdy: telefon w sieci baru otwiera klip z kodu, a próba użycia przycisków meczu z niego się nie udaje.
- [ ] **7.4 Turniej** (tylko jeśli bar będzie go chciał)
  - Cel: wieczór z drabinką.
  - Zakres: lista graczy, kolejność meczów i drabinka na TV. Szczegóły do ustalenia przed startem.
  - Gotowe, gdy: turniej 8 osób da się rozegrać do końca bez kartki.
