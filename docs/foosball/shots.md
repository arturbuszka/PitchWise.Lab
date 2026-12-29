# Strzały (krok 4.3)

## Definicja

Strzał wykrywa `ShotRule` (w `PitchWise.Foosball`). Czyta tylko `WorldState`, a prędkość bierze z własnego
`BallSpeedMeter`, tej samej co na nakładce (`speed.md`).

1. **Kopnięcie.** Wygładzona prędkość rośnie o co najmniej `minGainKmh` w `riseSeconds` i przekracza `minKmh`.
   Początkiem strzału jest ostatnie minimum w tym oknie.
2. **Autor.** Właściciel piłki (posiadanie strefowe, `possession.md`) do `ownerLookbackSeconds` przed początkiem. Bez
   właściciela nie ma strzału.
3. **Szczyt.** Najwyższa prędkość w `peakSeconds` po wykryciu. To jest km/h strzału.
4. **Kierunek.** W klatce szczytu składowa prędkości wzdłuż stołu w stronę bramki rywala to co najmniej `minTowardGoal`
   prędkości. Gracz L (żółci, drużyna A) strzela w stronę x = L, gracz R w stronę x = 0.
5. **Wynik.** Po szczycie piłka jest śledzona do `outcomeSeconds`:
   - środek piłki przekracza linię bramki rywala (`goalLineMargin`): w świetle bramki (± `goalMouthMargin`) **OnTarget**,
     obok **Wide**;
   - wcześniej prędkość w stronę bramki spada poniżej `stopTowardKmh` i zostaje tak przez `stopSeconds`. Ocena
     dotyczy miejsca, gdzie piłka się zatrzymała:
     - w `blockRodDistance` od drążka rywala: **Blocked**;
     - przy własnym drążku: podanie, **nie strzał**;
     - gdzie indziej (np. na ścianie obok bramki): **Wide**;
   - piłka, która nie minęła pierwszego drążka rywala na swojej drodze, to **nie strzał** (zablokowany od razu albo
     podanie wzdłuż bandy). Wyjątek: gdy pierwszym drążkiem jest bramkarz, obrona to strzał Blocked. Przełącza to
     `countFirstRodBlocks`.
6. **Ponowne uzbrojenie.** Po spadku poniżej `minKmh` albo po `cooldownSeconds` od początku poprzedniego strzału.

Zdarzenie `Shot` wychodzi po ocenie wyniku, z etykietą „x km/h, Outcome”. `result.json` ma listę `shots` oraz
`shots_left` i `shots_right` (liczba, celne, najszybszy).

## Progi (`configs/foosball/rules.json`, sekcja `shot`)

| Parametr | Wartość | Dlaczego |
|---|---|---|
| `minKmh` | 3 km/h | Piłka tocząca się po dotknięciu ma 1–2 km/h. Słabe strzały z filmu 4 (2–3 km/h) są poniżej, patrz ograniczenia. |
| `minGainKmh` | 2 km/h | Kopnięcie, a nie piłka, która już się toczy. |
| `riseSeconds` | 0.03 s | Kopnięcie dochodzi do szczytu w ≤ 0.046 s. Ręka i pchnięcia rosną 0.12–0.30 s. Przy 0.05 s przechodziły ręka (film 4, 97.1) i wybicie (film 5, 4.4), przy 0.025 s znikał gol (film 4, 20.0). |
| `ownerLookbackSeconds` | 0.1 s | Posiadanie przechodzi na następną figurkę, gdy piłka wyjeżdża ze strefy. |
| `minTowardGoal` | 0.5 | W granicach 60° od osi stołu. |
| `peakSeconds` | 0.05 s | Wygładzona prędkość kopnięcia dochodzi do szczytu w kilka klatek. |
| `cooldownSeconds` | 0.3 s | Falująca prędkość jednego strzału liczy się raz. |
| `outcomeSeconds` | 1.5 s | Delikatny strzał (film 5, 119.0) potrzebuje ~0.8 s do bramki. |
| `goalLineMargin` | 0 m | Gole przekraczają linię (środek piłki 5–27 mm za nią). Pudła stają na ścianie 12–15 mm przed linią, bo piłka ma promień ~17 mm. |
| `goalMouthMargin` | 0.01 m | Zapas przy słupkach. |
| `stopTowardKmh` | 1 km/h | Poniżej piłka nie jedzie już w stronę bramki. |
| `stopSeconds` | 0.1 s | Mijanie figurki obniża prędkość na kilka klatek. Bez tego strzał 48.0 (film 5) kończył się jako podanie do własnego ataku, a gol 2.2 po odbiciu od bramkarza jako Blocked. |
| `blockRodDistance` | 0.03 m | Piłka zatrzymana tak blisko drążka została przez niego zatrzymana. |
| `countFirstRodBlocks` | false | Strzału zablokowanego od razu na pierwszym drążku rywala nie liczymy (decyzja). |

`engine.json` ma `eventCooldownSeconds` 0, bo `RuleEngine` gubiłby strzały. `result.json` i tak jest budowany z
`ShotRule.Shots`.

## Wyniki na filmach 4 i 5

Ręczne listy strzałów są w [`shots/film4.csv`](shots/film4.csv) i [`shots/film5.csv`](shots/film5.csv): czas (±0.5 s),
gracz, drążek, wynik i kolumna `liczyć` (tak / nie / ?). Na listach są tylko strzały na bramkę rywala. Strzały do
własnej bramki pominąłem (reguła ich nie szuka).

Porównanie: wykryty strzał pasuje do wpisu, gdy zaczyna się w ±1 s i jest tego samego gracza. Drążek jest pomocniczy
(zgadzał się we wszystkich parach). Wynik jest zgodny, gdy:
- gol to OnTarget;
- nietrafiony to Wide (OnTarget też, jeśli piłka leciała w światło bramki);
- zablokowany to Blocked.

Analiza: `foosball analyze --no-render` (stan po 4.3d), potem `foosball stats`.

| Film | Na liście (`tak`) | Trafione | Przegapione | Fałszywe | Wynik zgodny |
|---|---|---|---|---|---|
| 5 | 7 | 6 | 1 | 2 | 3 z 6 |
| 4 | 10 | 6 | 4 | 1 | 6 z 6 |

Przed strojeniem (4.3c): film 5 5 z 7, 5 fałszywych, wynik zgodny 1 z 5; film 4 6 z 10, 4 fałszywe (w tym 69.0,
zablokowany od razu).

**Przegapione:** same słabe strzały, szczyt 2–3 km/h, poniżej `minKmh`:
- film 4: 9.0, 12.0, 15.0 (R atak) i 95.0 (koślawy strzał L ataku);
- film 5: 36.0 (L atak).

Przy 9/12/15 piłka chwilami znika z detekcji, co pasuje do opisu „dużo wyżej”: mogła lecieć w powietrzu.

**Fałszywe:**
- **Film 5, 50.9:** R atak pcha piłkę, która powoli dotacza się do bramkarza L.
- **Film 5, 126.3:** wybicie bramkarza R wzdłuż bandy.
- **Film 4, 123.7:** R atak uderza wzdłuż bandy w ścianę obok bramki. Na kadrach wygląda na prawdziwy strzał, którego
  nie ma na liście.

**Niezgodny wynik (film 5):**
- **112.0:** piłka leci w świetle bramki, ale za wysoko, i odbija się nad bramką. Z góry wygląda to jak przekroczenie
  linii, więc reguła daje OnTarget.
- **119.0:** delikatny gol. Piłka staje przy bramkarzu na ponad 0.1 s i dopiero potem wtacza się do bramki. Reguła
  daje Blocked.
- **48.0:** na liście „nietrafiony, przy drążku bramkarza”, a reguła daje Blocked (obrona bramkarza). Do wyjaśnienia
  na wideo.

**Pozostałe:**
- **Film 4, 73.0** (`?`, strzał czy wyprowadzenie akcji): reguła daje Wide.
- **Zablokowane od razu** (film 4: 58.2, 69.0, 78.0; film 5: 19.5, 55.6): nie są strzałami.
- **Ręka** (film 4: 97.1, 105.2; film 5: 121.1): żadna nie daje strzału.

## Ograniczenia

- **Mało danych.** 17 strzałów z dwóch filmów wolnej gry (do ~8 km/h). Progi są dobrane tak, żeby nie stroić pod
  pojedyncze przypadki. `riseSeconds` ma mały zapas: 0.025 s gubi już gola. **Sprawdzianem będzie nowe nagranie**
  (3–5 min normalnej gry: mocne strzały, gole, obrony, zablokowane, podania, wybicia, ręka) z listą w tym samym
  formacie. Na nim liczymy wyniki od nowa, bez strojenia.
- **Słabe strzały poniżej 3 km/h** nie są wykrywane. Niższy próg łapałby zwykłe dotknięcia i toczenie.
- **Piłka w powietrzu.** Kamera z góry widzi rzut piłki na stół. Piłka lecąca nad bramką wygląda jak gol (OnTarget),
  a lot w powietrzu zaniża lub gubi prędkość.
- **OnTarget to na razie prawie zawsze gol.** Obrona bramkarza wychodzi jako Blocked. Gole liczy osobno `GoalRule` (`goals.md`).
- **Ręka:** heurystyka ostrego narastania (`riseSeconds`) odcina ręce z filmów 4 i 5. Szybki ruch ręką ją przejdzie.
  Docelowo klasa `hand` w YOLO (krok 2.4).
- **Delikatny strzał, który zatrzyma się przed bramką** i dopiero potem do niej wtoczy, wychodzi jako Blocked albo
  Wide.
- **Nagranie z kamery (2026-12-19), prawdopodobnie pominięte strzały:** 93,4 s i 97,5 s (pomoc L), może też 95,0 s
  (bramkarz R). Przyczyna nieznana, odłożone.
- **Pchnięcia i wybicia** z ostrym startem w stronę bramki rywala liczą się jako strzały (film 5: 50.9, 126.3).

## Jak powtórzyć

```bash
dotnet run --project src/PitchWise.Cli -c Release -- foosball stats <folder analizy> --rules configs/foosball/rules.json
```

liczy `result.json` z `world_state.jsonl` w kilka sekund. Ustawienia prędkości bierze z `tracker.json` w folderze.
Porównanie z listą i arkusze kadrów (Python z numpy i cv2, uruchamiany z `-I`):

```bash
python -I tools/foosball/compare_shots.py <folder analizy>/result.json docs/foosball/shots/film5.csv
python -I tools/foosball/shot_sheets.py <wideo> <folder analizy> <katalog wyjściowy> [czasy...]
```

`compare_shots.py` liczy trafione, przegapione, fałszywe i zgodność wyniku według reguł z sekcji „Wyniki”.
`shot_sheets.py` robi dla każdego strzału kadry na starcie, w szczycie oraz 0.25 s i 0.5 s po nim, z drążkiem
autora i śladem piłki.
