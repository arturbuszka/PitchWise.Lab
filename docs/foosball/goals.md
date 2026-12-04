# Gole z obrazu (krok 4.4)

## Definicja

Gol wykrywa `GoalRule` (w `PitchWise.Foosball`). Czyta tylko `WorldState`, a autora bierze ze strzałów `ShotRule`
(`shots.md`). W replayu `ShotRule` idzie pierwsza.

Na stole testowym piłka po golu nie znika: detektor widzi ją w płytkiej kieszeni bramki, 6–27 mm za linią, przez
0,6–1,3 s, aż ktoś ją wyjmie. Inne przekroczenia linii trwają 0,06–0,16 s, po nich piłka wraca na stół:
- piłka nad bramką: z góry wygląda jak gol (film 5, 112.0);
- odbicia przy słupku;
- ręka;
- wyjmowanie piłki.

1. **Przekroczenie.** Środek zmierzonej piłki (nie przewidzianej) przekracza linię bramki (`goalLineMargin`) w jej
   świetle (± `goalMouthMargin`). To jest czas gola.
2. **Powrót.** Kandydat odpada, gdy piłka zostanie zmierzona na stole dalej niż `returnDistance` przed linią.
3. **Gol.** Gol, gdy kandydat przetrwa `holdSeconds`. Brak pomiaru nie kasuje kandydata, więc gol liczy się też wtedy,
   gdy piłka zniknie w bramce (stół w barze).
4. **Strona.** Za linią przy x = L strzelił gracz L (żółci, drużyna A), przy x = 0 gracz R.
5. **Autor.** Ostatni strzał strzelającego, zaczęty najwyżej `scorerSeconds` przed przekroczeniem, z dowolnym wynikiem.
   Dlatego łapie się gol 119.0 (film 5), który reguła strzału oceniła jako Blocked. Bez strzału autor jest nieznany.
6. **Ponowne uzbrojenie.** Kolejny gol do tej samej bramki liczy się dopiero, gdy piłka wróci na stół dalej niż
   `rearmDistance` od linii. Bez tego piłka wyjmowana z kieszeni i upuszczona z powrotem liczyłaby się drugi raz.

Kandydat, który na końcu nagrania nie przetrwał jeszcze `holdSeconds`, przepada.

`result.json` ma listę `goals` (`seconds`, `side`, `rod`, `figure`, `shot_kmh`, przy nieznanym autorze `null`) i
`score` (`left`, `right`). `foosball analyze` i `foosball stats` wypisują wynik i listę goli.

## Progi (`configs/foosball/rules.json`, sekcja `goal`)

| Parametr | Wartość | Dlaczego |
|---|---|---|
| `goalLineMargin` | 0 m | Jak w strzale: pudła stają na ścianie 12–15 mm przed linią (promień piłki ~17 mm). |
| `goalMouthMargin` | 0.01 m | Zapas przy słupkach. |
| `holdSeconds` | 0.3 s | Na filmach 4 i 5 działa każda wartość od 0,15 do 1,2 s. Przy 0,1 s liczy się piłka nad bramką (film 5, 112.0), przy 1,5 s ginie gol 2.2. 0,3 s ma zapas w obie strony, a wynik na ekranie pojawia się szybko. |
| `returnDistance` | 0.02 m | Piłka w kieszeni leży do 27 mm za linią. 20 mm przed linią to już stół. |
| `rearmDistance` | 0.1 m | Ok. trzy średnice piłki, niestrojone. Bez ponownego uzbrojenia jeden gol liczył się dwa razy (symulacja w Pythonie). |
| `scorerSeconds` | 1.5 s | Jak `outcomeSeconds` strzału: delikatny strzał 119.0 jedzie do bramki ~0,8 s. |

## Wyniki na filmach 4 i 5

Analizy po 4.3d, wynik z `foosball stats`, porównanie z listami (`shots/film{4,5}.csv`, wpisy z wynikiem „gol”):

| Film | Na liście | Wykryte | Przegapione | Fałszywe | Autor zgodny | Wynik |
|---|---|---|---|---|---|---|
| 4 | 4 | 4 | 0 | 0 | 4 z 4 | 2:2 |
| 5 | 2 | 2 | 0 | 0 | 2 z 2 | 0:2 |

Czas gola to przekroczenie linii: 0,2–0,9 s po czasie z listy, który oznacza kopnięcie. Film 5, 112.0 (piłka nad
bramką) jest odrzucony, bo piłka wraca na stół po ~0,1 s.

## Ograniczenia

- **Mało danych.** Sześć goli z dwóch filmów wolnej gry. Sprawdzianem będzie nowe nagranie normalnej gry (`shots.md`).
- **Stół w barze do sprawdzenia.** Tam piłka po golu znika w bramce. Reguła to obsługuje (brak pomiaru nie kasuje
  kandydata), ale nie było nagrania. Piłka znikająca za linią z innego powodu (ręka nad bramką) też dałaby gola.
- **Piłka nad bramką** odbija się i wraca, więc nie jest golem. Piłka, która przeleci nad bramką i spadnie poza
  stół, wyglądałaby jak gol.
- **Ręka w kieszeni.** Ręka, która przytrzyma piłkę za linią dłużej niż `holdSeconds`, da gola. Docelowo klasa
  `hand` (krok 2.4).
- **Źródłem prawdy będzie czujnik IR** (etap 5). Kamera ma go wtedy tylko potwierdzać i dawać autora.

## Jak powtórzyć

```bash
dotnet run --project src/PitchWise.Cli -c Release -- foosball stats <folder analizy> --rules configs/foosball/rules.json
python -I tools/foosball/compare_shots.py <folder analizy>/result.json docs/foosball/shots/film4.csv -q
```

`compare_shots.py` po strzałach porównuje gole: wpis z wynikiem „gol” pasuje do gola tego samego gracza w ±1 s.
Autor jest zgodny, gdy zgadza się drążek.
