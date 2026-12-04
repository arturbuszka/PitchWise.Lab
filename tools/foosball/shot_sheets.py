"""Frame sheets of the shots in an analysis folder: one JPG per shot with frames at the start, the peak, and
0.25 s and 0.5 s after it. The shooter's rod is drawn in yellow and the ball's trail since 0.3 s before the start
in magenta. Needs result.json, world_state.jsonl, table.json and calibration.json in the folder.

    python -I tools/foosball/shot_sheets.py <video> <analysis folder> <out dir> [times...]

With times, only the shots starting within 1 s of one of them.
"""
import argparse
import bisect
import json
import os
import re

import cv2
import numpy as np

# Rod index in table.json for each role and side (order from the Left goal).
ROD_INDEX = {('goalkeeper', 'left'): 0, ('attack', 'right'): 1, ('midfield', 'left'): 2,
             ('midfield', 'right'): 3, ('attack', 'left'): 4, ('goalkeeper', 'right'): 5}


def load_jsonc(path):
    """table.json has // comments."""
    return json.loads(re.sub(r'^\s*//.*$', '', open(path, encoding='utf-8').read(), flags=re.M))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('video')
    ap.add_argument('folder')
    ap.add_argument('out')
    ap.add_argument('times', nargs='*', type=float)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)

    table = load_jsonc(os.path.join(a.folder, 'table.json'))
    length, width = table['length'], table['width']
    # Corners in the order (0,0), (L,0), (L,W), (0,W).
    corners = np.float32(json.load(open(os.path.join(a.folder, 'calibration.json')))['corners'])
    homography = cv2.getPerspectiveTransform(
        np.float32([[0, 0], [length, 0], [length, width], [0, width]]), corners)

    def px(x, y):
        p = cv2.perspectiveTransform(np.float32([[[x, y]]]), homography)[0, 0]
        return int(round(p[0])), int(round(p[1]))

    balls, fps = {}, None
    with open(os.path.join(a.folder, 'world_state.jsonl')) as f:
        for line in f:
            r = json.loads(line)
            if r.get('type') == 'header':
                fps = r['fps']
            elif r.get('ball'):
                balls[r['t']] = (r['ball']['x'], r['ball']['y'])
    times = sorted(balls)

    shots = json.load(open(os.path.join(a.folder, 'result.json')))['shots']
    if a.times:
        shots = [s for s in shots if any(abs(s['seconds'] - t) <= 1 for t in a.times)]

    cap = cv2.VideoCapture(a.video)
    x0, x1 = max(int(corners[:, 0].min()) - 40, 0), int(corners[:, 0].max()) + 40
    y0, y1 = max(int(corners[:, 1].min()) - 40, 0), int(corners[:, 1].max()) + 40

    def frame_at(t, shot, label):
        cap.set(cv2.CAP_PROP_POS_FRAMES, int(round(t * fps)))
        ok, img = cap.read()
        if not ok:
            img = np.zeros((1080, 1920, 3), np.uint8)
        rod = table['rods'][ROD_INDEX[(shot['rod'], shot['side'])]]
        cv2.line(img, px(rod['x'], 0), px(rod['x'], width), (0, 255, 255), 3)
        trail = times[bisect.bisect_left(times, shot['seconds'] - 0.3):bisect.bisect_right(times, t)]
        pts = [px(*balls[k]) for k in trail]
        for p, q in zip(pts, pts[1:]):
            cv2.line(img, p, q, (255, 0, 255), 2)
        if pts:
            cv2.circle(img, pts[-1], 14, (0, 0, 255), 2)
        img = img[y0:y1, x0:x1]
        img = cv2.resize(img, (640, int(640 * img.shape[0] / img.shape[1])))
        cv2.putText(img, f'{label} {t:.2f}s', (10, 30), cv2.FONT_HERSHEY_SIMPLEX, 0.9, (255, 255, 255), 2)
        return img

    for s in shots:
        peak = s['peak_seconds']
        row = np.hstack([frame_at(s['seconds'], s, 'start'), frame_at(peak, s, 'szczyt'),
                         frame_at(peak + 0.25, s, '+0.25'), frame_at(peak + 0.5, s, '+0.5')])
        cv2.putText(row, f"{s['side']} {s['rod']} fig {s['figure']} {s['kmh']:.1f} km/h {s['outcome']}",
                    (10, row.shape[0] - 15), cv2.FONT_HERSHEY_SIMPLEX, 0.9, (0, 255, 0), 2)
        cv2.imwrite(os.path.join(a.out, f"shot_{s['seconds']:07.2f}.jpg"), row, [cv2.IMWRITE_JPEG_QUALITY, 80])
    print(len(shots), 'sheets ->', a.out)


if __name__ == '__main__':
    main()
