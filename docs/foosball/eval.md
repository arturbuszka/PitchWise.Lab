# Ocena detektora piłki (krok 2.3)

Model `foosball-yolo11n-v4`, test: 389 klatek z filmu 5, którego nie ma w treningu. Mały stół testowy,
iPhone 13 mini z góry, 1920×1080. Odtworzenie:

```bash
~/.venvs/pitchwise-export/bin/python tools/training/ball_eval.py --model best-v4.pt \
    --images <v4>/test/images --glob 'training_iphone13mini_5_*.jpg' --out /tmp/ball_eval
```

## Recall piłki według przypadku

Próg pewności 0.25, trafienie przy IoU ≥ 0.5. Etykiety nie mają tagów, więc przypadek wynika z kształtu ramki:
szybki strzał to ramka wydłużona przez rozmazanie (dłuższy bok / krótszy ≥ 1.3), częściowe zasłonięcie to ramka
mniejsza niż 0.6 mediany.

| Przypadek | Piłki | Wykryte | Recall |
|---|---|---|---|
| swobodna | 331 | 331 | 1.000 |
| szybki strzał | 22 | 22 | 1.000 |
| częściowo zasłonięta | 6 | 6 | 1.000 |
| razem | 359 | 359 | 1.000 |

Dla porównania `yolo val` (próg 0.001, krzywa PR): piłka P 0.981, R 0.986, mAP50 0.994, mAP50-95 0.906.

## Fałszywe piłki: 15, z czego żadna nie jest pomyłką z figurką

Przejrzane na oko, wszystkie leżą na prawdziwej piłce:

- 9: druga ramka na tej samej piłce, częściowo zasłoniętej dłonią lub figurką. Obie ramki pokrywają się za słabo, żeby
  NMS usunął jedną z nich.
- 6: piłka pod figurką albo w dłoni, której nie oznaczono. Etykieta jest niespójna z regułą „widać co najmniej ~1/3”.

## Decyzja

Model wystarcza do kroku 3. Nie dooznaczamy danych teraz.

- Detektor (3.2) zwraca z klatki najwyżej jedną piłkę, tę o najwyższej pewności, bo na stole jest jedna. To usuwa
  podwójne ramki.
- Przy następnej wersji danych poprawić etykiety piłki pod figurką.
- Ograniczenia oceny: tylko 22 szybkie strzały i 6 zasłonięć, jeden stół, jedno światło, jedna kamera. Na dużym stole
  z docelową kamerą ocenę trzeba powtórzyć na nowym nagraniu.

## Wejście 1280×736 zamiast 1280×1280 (krok 3.11c)

Ten sam `best-v4.pt`, wyeksportowany z `imgsz=736,1280`. Klatka 16:9 jest skalowana ×2/3 tak samo jak
przy kwadratowym wejściu, zmienia się tylko szare dopełnienie (8 px zamiast 280 px u góry i na dole).

Recall piłki na tych samych 389 klatkach, ONNX na CPU (`ball_eval.py --imgsz 736 1280`):

| Eksport | Wykryte | Recall | Fałszywe piłki |
|---|---|---|---|
| 1280×1280 | 357 / 359 | 0.994 | 16 |
| 1280×736 | 359 / 359 | 1.000 | 15 |

Cały film 5 (31 201 klatek), `foosball analyze --no-render`, GTX 1660 Ti, porównanie `world_state.jsonl`
klatka po klatce:

- piłka zmierzona / przewidziana / zgubiona: 29 037 / 1 945 / 219 przed, 29 039 / 1 951 / 211 po;
- piłka w obu plikach w 29 049 klatkach, tylko w jednym w 32 i 34 klatkach;
- różnica pozycji piłki: mediana 0.02 mm, p99 0.48 mm, maksimum 9.5 mm (5 klatek powyżej 5 mm);
- figurki: mediana 0.02 mm, maksimum 7.3 mm; drążki zmierzone w tylu samych klatkach;
- czas: 27.9 → 16.8 ms na klatkę (35.9 → 59.7 fps), sieć 27.1 → 15.8 ms, letterbox 14.0 → 9.8 ms.

## FP16 na CUDA (krok 3.11d): odrzucone

Model 1280×736 przekonwertowany do float16 z wejściem i wyjściem w float32
(`onnxruntime.transformers.float16.convert_float_to_float16(model, keep_io_types=True)`). `onnxconverter-common`
1.16 daje model, którego ONNX Runtime nie wczytuje (błąd typu przy `Resize`, także z `Resize` na liście wyjątków).

Film 5, 600 klatek, GTX 1660 Ti, ONNX Runtime 1.24 CUDA EP:

| Model | Sieć | Całość |
|---|---|---|
| FP32 | 19–22 ms | 20–24 ms |
| FP16 | 38–39 ms | 39–41 ms |

Detekcje są takie same (piłka zmierzona / przewidziana / zgubiona 545 / 4 / 51), ale sieć jest dwa razy wolniejsza.
Rzutowań w grafie jest tylko 6, więc spowolnienie bierze się najpewniej z braku szybkich ścieżek FP16 w cuDNN dla
tej karty (TU116, bez rdzeni tensorowych). Zostajemy przy FP32. Warto sprawdzić ponownie na docelowym sprzęcie.
