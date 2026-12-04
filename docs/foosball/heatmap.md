# Mapa cieplna i podsumowanie meczu (krok 4.6)

## Mapa cieplna

`BallHeatmap` (w `PitchWise.Foosball`) dzieli boisko na kwadratowe komórki o boku `cellSize` i sumuje, ile czasu
spędziła w każdej piłka. Liczą się tylko klatki, w których piłka:
- została **zmierzona**: przewidziana przez filtr to tylko zgadywanie;
- leży **na boisku**: piłka w kieszeni bramki po golu to nie gra.

Liczone są klatki, tak jak w posiadaniu (`possession.md`), więc przerwa w nagraniu nic nie dodaje.

W `result.json` jest to blok `heatmap`:

| Pole | Znaczenie |
|---|---|
| `cell_size`, `columns`, `rows` | Siatka. Ostatni rząd może wystawać poza boisko (0,342 / 0,015 = 22,8). |
| `seconds[row][column]` | Czas piłki w komórce. Rząd 0 przy y = 0, kolumna 0 przy bramce L (x = 0). |
| `measured_seconds` | Suma wszystkich komórek. |
| `left_half`, `right_half` | Udział czasu na połowie gracza L (x < połowy długości) i R. |

`heatmap.png` w folderze analizy rysuje `HeatmapImage` (w `Foosball.Vision`). Zapisują go `foosball analyze` i
`foosball stats`. Na obrazku:
- boisko z góry: x w prawo od bramki L, y w dół;
- skala Inferno względem najgorętszej komórki. Kolor zależy od pierwiastka z udziału, bo piłka spędza
  większość czasu przy kilku drążkach i przy skali liniowej reszta boiska byłaby czarna;
- puste komórki są szare;
- drążki i bramki w kolorach graczy: L żółty, R czerwony.

## Podsumowanie per gracz

Blok `players` (`left`, `right`) w `result.json` zbiera dane z pozostałych sekcji, dla programów, które pokazują mecz
(TV, App). Dubluje dane, ale nikt nie musi ich wtedy składać sam.

| Pole | Skąd |
|---|---|
| `goals` | `score` |
| `shots`, `on_target`, `fastest_kmh` | `shots_left` / `shots_right` |
| `possession_seconds`, `possession_share` | `possession` (udział w czasie widocznej piłki) |
| `half_share` | `heatmap`: piłka na własnej połowie, czyli jak bardzo gracz był przyciśnięty |

`foosball analyze` i `foosball stats` wypisują to jako tabelkę, a pod nią listę goli.

W PitchWise.App podsumowanie jest linią pod tytułem, a przełącznik „Heatmap” rysuje mapę jako tło minimapy. Minimapa
jest obrócona jak stół na wideo, więc może być obrócona względem `heatmap.png`.

## Progi (`configs/foosball/rules.json`, sekcja `heatmap`)

| Parametr | Wartość | Dlaczego |
|---|---|---|
| `cellSize` | 0.015 m | Ok. pół średnicy piłki: drążki i bandy są wyraźne, a komórek nie jest za dużo (39 × 23). |
| `pixelsPerMetre` | 1000 | 15 px na komórkę, obrazek ok. 585 × 342 px. |

## Filmy 4 i 5

Analizy po 4.3d, wynik z `foosball stats`:

| Film | Gole L:R | Strzały L / R (celne) | Posiadanie L / R | Piłka na połowie L / R |
|---|---|---|---|---|
| 4 | 2:2 | 4 (2) / 4 (2) | 36% / 47% | 45% / 55% |
| 5 | 0:2 | 2 (0) / 6 (2) | 37% / 51% | 54% / 46% |

Film 4:

![Mapa cieplna, film 4](drawings/heatmap_film4.png)

Film 5:

![Mapa cieplna, film 5](drawings/heatmap_film5.png)

**Piłka trzyma się jednej bandy.** Na obu filmach mediana y to 0,27–0,29 m przy szerokości 0,342 m, a górna
jedna trzecia boiska jest prawie pusta. To nie błąd mapy: `world_state.jsonl` ma te same pozycje. Prawdopodobnie stół
testowy jest przechylony i wolna piłka toczy się do bandy. Na stole w barze warto to sprawdzić poziomicą.

Pojedyncza jasna komórka w rogu przy bramce L (film 4) to piłka trzymana ręką albo wyjmowana z bramki.

## Ograniczenia

- **Piłka w powietrzu** liczy się w miejscu swojego rzutu na stół.
- **Ręka** z piłką nad boiskiem trafia do mapy, dopóki nie ma klasy `hand` (krok 2.4).
- **Połowa boiska** to prosta miara przewagi. Nie rozróżnia piłki stojącej przy własnym bramkarzu od ataku rywala.

## Jak powtórzyć

```bash
dotnet run --project src/PitchWise.Cli -c Release -- foosball stats <folder analizy> --rules configs/foosball/rules.json
```

zapisuje `result.json` i `heatmap.png` w folderze analizy.
