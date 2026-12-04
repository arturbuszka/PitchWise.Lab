# Posiadanie piłki (krok 4.1)

## Definicja: strefowa

Piłka należy do figurki, która jest najbliżej, z histerezą `PossessionTracker` z Engine. Gdy figurki obu
graczy są prawie tak samo blisko, piłka jest sporna, a gdy żadna nie jest w zasięgu, piłka jest luźna. Posiadanie
drążka i gracza wynika z id figurki (`FigureIdentity`). Wariant kontaktowy (piłka przy stopie figurki, ~25 mm) odrzuciliśmy:
w wolnej grze z filmu 5 piłka jest bliżej niż 20 mm od figurki tylko w 4% klatek, więc prawie cały czas byłaby luźna.
Kontakt opisze reguła strzału (4.3).

Udziały w `result.json` liczą się od czasu z widoczną piłką (zmierzoną albo przewidzianą przez filtr Engine), nie od
długości nagrania. Każda klatka to stride / fps sekund, więc przerwa w nagraniu niczego nie dopisuje.

## Progi (`configs/foosball/engine.json`)

| Parametr | Wartość | Dlaczego |
|---|---|---|
| `controlRadius` | 0.10 m | Drążki i figurki są co 91 mm, ale przy długich bandach najbliższa figurka bywa dalej. Przy 0.07 m ponad połowa czasu luźnej piłki to piłka przy bandzie. |
| `contestedRadius` | 0.10 m | Jak `controlRadius`. |
| `contestMargin` | 0.01 m | Przy 0 nie ma sporów, ale między drążkami posiadanie skacze częściej (74 zamiast 64 zmian/min). Przy 0.02 m spór rośnie do 17%. |
| `captureDwell` | 0.05 s | Dłuższe zmniejsza liczbę zmian tylko kosztem luźnej piłki (0.2 s: 46 zmian/min, ale 14% luźnej). |
| `releaseGrace` | 0.15 s | Prawie bez wpływu (0.05–0.5 s: luźna 7–4%). |
| `ballStickRadius` | 0.02 m | Domyślne 2 m przyklejało każdą przewidywaną piłkę do najbliższej figurki gdziekolwiek na stole. |

Przegląd zmieniał jeden próg naraz na filmie 5 (`foosball stats <folder> --engine <json>`, bez wideo).

## Wynik

Pełne nagrania, model 1280×736, końcowe progi:

| | Film 5 | Film 4 |
|---|---|---|
| Piłka widoczna | 129.4 z 130.3 s | 119.3 z 129.3 s |
| Left / Right | 36.5% / 50.8% | 36.2% / 46.9% |
| Luźna / sporna | 2.9% / 9.8% | 5.2% / 11.7% |
| Zmiany między drążkami | 138 (64/min) | 112 (52/min) |
| Mediana jednego posiadania | 480 ms | 539 ms |
| Posiadania krótsze niż 100 ms | 14 | 7 |

Około 1 zmiany na sekundę to w wolnej grze z tych nagrań prawdziwe przejścia piłki między strefami drążków. Tylko
~5–10% posiadań trwa krócej niż 100 ms. Prawie każda zmiana drążka to też zmiana gracza, bo drążki obu graczy się przeplatają.

Kontrola na obrazie: po 12 klatek tuż po zmianie posiadania z każdego filmu, z piłką i drążkiem właściciela
narysowanymi na kadrze. Na filmie 5 10 z 12, na filmie 4 8 z 12 przypisań jest poprawnych. Wszystkie błędne to piłka
w dłoni.

## Znane ograniczenia

- **Piłka w dłoni** (wrzucanie, odkładanie po golu) dostaje posiadanie drążka, nad którym jest dłoń. Na
  filmie 4 to 4 z 12 sprawdzonych zmian. Do rozwiązania razem z golem (4.4) albo wykrywaniem dłoni.
- Brak oznaczonej prawdy. Ocena to rozkłady i przegląd na oko, na dwóch nagraniach wolnej gry na małym stole. Na dużym
  stole i przy szybkiej grze progi czasowe trzeba sprawdzić ponownie.
