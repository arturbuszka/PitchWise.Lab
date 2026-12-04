# Prędkość piłki (krok 4.2)

## Skąd się bierze

Prędkość liczy filtr Kalmana piłki z Engine (`BallState.Speed`, m/s). `BallSpeedMeter` (w `PitchWise.Foosball`) wygładza
ją filtrem wykładniczym w czasie i podaje w km/h. Tę samą wartość pokazuje nakładka w `render.mp4`
(`TrackOverlay`) i w odtwarzaczu w App (`FoosballOverlay`). Napis stoi przy piłce, w kolorze śladu: zielony, gdy piłka
jest zmierzona, pomarańczowy, gdy przewidziana.

Prędkość jest nieznana (brak napisu):
- gdy piłka jest zgubiona;
- w przerwie w pomiarach dłuższej niż `speedGapSeconds`;
- po takiej przerwie, dopóki piłka nie będzie mierzona bez przerwy przez `speedSettleSeconds`.

Powód: po przerwie pierwszy przyjęty pomiar ściąga filtr do prawdziwej piłki, a filtr odczytuje ten skok jako
prędkość. Przykłady:
- **Film 5, klatka 7263:** Engine przez 0.5 s trzymał piłkę przyklejoną do złej figurki, 15 cm od prawdziwej. Dało to
  36 km/h przy leżącej piłce.
- **Film 4, klatka 4245:** fałszywa detekcja w rogu, potem kilka przewidzianych klatek i dopiero prawdziwa piłka. Dało
  to 7 km/h przy rzeczywistych 3 km/h.

## Progi (`configs/foosball/tracker.json`)

| Parametr | Wartość | Dlaczego |
|---|---|---|
| `speedSmoothingSeconds` | 0.01 s | Strzał przechodzi przez stół w kilkadziesiąt ms. Przy 0.03 s szczyty były 5–20% poniżej pomiaru ręcznego, przy 0.01 s mieszczą się w 7%. |
| `speedMinKmh` | 1 km/h | Poniżej tej wartości piłka stoi. Drgania detektora ±2 mm przy leżącej piłce dają poniżej 1 km/h (test). |
| `speedGapSeconds` | 0.05 s | Krótkie zasłonięcie przez figurkę (~25 ms) nie przerywa prędkości. |
| `speedSettleSeconds` | 0.02 s | Na filmie 5 po skoku filtr wraca do rzeczywistej prędkości w 4 klatkach (17 ms). |

## Porównanie z pomiarem ręcznym

Dla 6 najszybszych momentów każdego filmu (odstęp co najmniej 0.5 s) porównałem dwie wartości:
- **miernik:** szczyt wskazania;
- **pomiar ręczny:** droga surowej detekcji przez 25 ms (6 klatek), na prostym odcinku bez odbicia, w oknie wokół
  szczytu.

Kadry ze śladem piłki i kropkami co 25 ms obejrzałem na oko.

| Film | Miernik (km/h) | Ręcznie (km/h) | Różnica |
|---|---|---|---|
| 5 | 7.3 / 6.1 / 5.9 / 7.7 / 6.4 / 6.4 | 7.4 / 6.1 / 6.0 / 7.7 / 7.3 / 6.1 | −2%, +1%, −1%, +1%, −12%, +4% |
| 4 | 4.9 / 4.5 / 5.0 / 7.2 / 4.7 / 4.6 | 4.9 / 4.4 / 4.7 / 7.3 / 4.7 / 4.5 | 0%, +1%, +7%, −1%, 0%, +2% |

Na filmie 5 przy −12% (klatka 19435) piłka odbija się od figurki, więc pomiar ręczny łapie szybszy odcinek sprzed odbicia.

## Znane ograniczenia

- Najszybsza piłka na nagraniach to około 8 km/h. Część z nich to piłka toczona dłonią, bo w tych filmach gra jest
  wolna. Mocnych strzałów (20–40 km/h) nie sprawdziliśmy. Przy nich w 25 ms piłka przelatuje 15–30 cm, a detektor
  może ją gubić (rozmycie ruchu). Trzeba to sprawdzić na nagraniu z mocnymi strzałami.
- Strzał tuż po zasłonięciu piłki figurką traci pierwsze 20 ms prędkości.
- Brak wysokości: piłka podskakująca liczy się jak tocząca się po stole.
