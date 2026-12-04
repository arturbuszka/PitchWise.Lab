"""Compare the shots found by ShotRule and the goals found by GoalRule (result.json) with a hand list
(docs/foosball/shots/filmN.csv).

A hand entry matches the closest unused shot of the same player starting within --window seconds. Entries with
liczyć = tak count as hits or misses; a shot on an entry with liczyć = nie counts as false, one on ? is neutral.
The outcome agrees when: gol -> OnTarget; nietrafiony -> Wide, or OnTarget if the description says the ball went
at the goal mouth ("światło"); zablokowany -> Blocked. See docs/foosball/shots.md.

Goals: every entry with wynik = gol (whatever liczyć) matches the closest unused goal of the same player within
--window seconds of the hand time; the author agrees when the goal's rod is the entry's. See docs/foosball/goals.md.

    python -I tools/foosball/compare_shots.py <analysis>/result.json docs/foosball/shots/film5.csv [--window 1] [-q]
"""
import argparse
import csv
import json

ROD = {'goalkeeper': 'bramkarz', 'attack': 'atak', 'midfield': 'pomoc'}
OUTCOME = {'on_target': 'OnTarget', 'wide': 'Wide', 'blocked': 'Blocked'}


def outcome_agrees(entry, outcome):
    if entry['wynik'] == 'gol':
        return outcome == 'OnTarget'
    if entry['wynik'] == 'zablokowany':
        return outcome == 'Blocked'
    if entry['wynik'] == 'nietrafiony':
        at_mouth = 'światło' in entry['opis'] and 'nie w światło' not in entry['opis']
        return outcome == 'Wide' or (outcome == 'OnTarget' and at_mouth)
    return False


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('result')
    ap.add_argument('listing')
    ap.add_argument('--window', type=float, default=1.0, help='seconds between hand time and shot start')
    ap.add_argument('-q', '--quiet', action='store_true', help='list only missed entries and false shots')
    a = ap.parse_args()

    result = json.load(open(a.result, encoding='utf-8'))
    shots = result['shots']
    for s in shots:
        s['player'] = 'L' if s['side'] == 'left' else 'R'
        s['rod_pl'] = ROD.get(s['rod'], s['rod'])
        s['outcome'] = OUTCOME.get(s['outcome'], s['outcome'])
    hand = list(csv.DictReader(open(a.listing, encoding='utf-8'), delimiter=';'))

    used, hits, missed, false_on_nie, agree = set(), 0, 0, 0, 0
    for h in hand:
        t = float(h['czas'])
        near = [(abs(s['seconds'] - t), i) for i, s in enumerate(shots)
                if i not in used and s['player'] == h['gracz'] and abs(s['seconds'] - t) <= a.window]
        s = shots[min(near)[1]] if near else None
        if s:
            used.add(min(near)[1])
        tag = h['liczyć']
        mark = ''
        if tag == 'tak':
            if s:
                hits += 1
                ok = outcome_agrees(h, s['outcome'])
                agree += ok
                mark = 'ok' if ok else 'ZŁY'
            else:
                missed += 1
        elif tag == 'nie' and s:
            false_on_nie += 1
        if a.quiet and (s or tag != 'tak'):
            continue
        got = f"{s['seconds']:7.2f} {s['rod_pl']:8s} {s['kmh']:5.1f} km/h {s['outcome']:8s} {mark}" if s else '   --'
        rod = ' (drążek!)' if s and s['rod_pl'] != h['drążek'] else ''
        print(f"{t:6.1f} {h['gracz']} {h['drążek']:6s} {h['wynik']:11s} [{tag}] -> {got}{rod}")

    extra = [s for i, s in enumerate(shots) if i not in used]
    print(f"\nfałszywe ({len(extra)} poza listą, {false_on_nie} na wpisach 'nie'):")
    for s in extra:
        print(f"  {s['seconds']:7.2f} (szczyt {s['peak_seconds']:.2f}) {s['player']} {s['rod_pl']:8s} "
              f"{s['kmh']:5.1f} km/h {s['outcome']}")
    counted = sum(h['liczyć'] == 'tak' for h in hand)
    print(f"\nSUMA: wykryte {len(shots)}, trafione {hits}/{counted}, przegapione {missed}, "
          f"fałszywe {len(extra) + false_on_nie}, wynik zgodny {agree}/{hits}")

    if 'goals' in result:  # a result.json from before step 4.4 has none
        compare_goals(result['goals'], hand, a.window)


def compare_goals(goals, hand, window):
    print('\ngole:')
    used, hits, authors = set(), 0, 0
    listed = [h for h in hand if h['wynik'] == 'gol']
    for h in listed:
        t = float(h['czas'])
        near = [(abs(g['seconds'] - t), i) for i, g in enumerate(goals)
                if i not in used and (g['side'] == 'left') == (h['gracz'] == 'L') and abs(g['seconds'] - t) <= window]
        if not near:
            print(f"{t:6.1f} {h['gracz']} {h['drążek']:6s} -> --")
            continue
        used.add(min(near)[1])
        g = goals[min(near)[1]]
        hits += 1
        rod = ROD.get(g['rod'], 'nieznany') if g['rod'] else 'nieznany'
        ok = rod == h['drążek']
        authors += ok
        kmh = f"{g['shot_kmh']:5.1f} km/h" if g['shot_kmh'] is not None else ''
        print(f"{t:6.1f} {h['gracz']} {h['drążek']:6s} -> {g['seconds']:7.2f} {rod:8s} {kmh} {'ok' if ok else 'ZŁY autor'}")
    extra = [g for i, g in enumerate(goals) if i not in used]
    for g in extra:
        print(f"  fałszywy {g['seconds']:7.2f} {'L' if g['side'] == 'left' else 'R'}")
    print(f"GOLE: wykryte {len(goals)}, trafione {hits}/{len(listed)}, przegapione {len(listed) - hits}, "
          f"fałszywe {len(extra)}, autor zgodny {authors}/{hits}, wynik {result_score(goals)}")


def result_score(goals):
    left = sum(g['side'] == 'left' for g in goals)
    return f"{left}-{len(goals) - left}"


if __name__ == '__main__':
    main()
