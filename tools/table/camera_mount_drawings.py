"""Drawings of the printed camera mount under the wooden beam: assembly, details, parts and shopping list.

Run: python tools/table/camera_mount_drawings.py docs/foosball/drawings
Writes kamera-mocowanie.pdf and a PNG per page. All values in mm. The parts themselves are modelled in OpenSCAD
(PROJEKTP/mocowanie_kamery/mocowanie.scad); the constants below repeat its values. The 3D previews on the last page
are renders of that model, kept next to the drawings as kamera-mocowanie-3d-*.png.

Axes as in the model: x along the beam (table length), y across, z up, 0 = underside of the saddle floor.
"""
import sys
from math import atan, degrees, radians
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
matplotlib.rcParams["pdf.fonttype"] = 42
import matplotlib.pyplot as plt
import numpy as np
from matplotlib.backends.backend_pdf import PdfPages
from matplotlib.patches import Circle, FancyBboxPatch, Polygon, Rectangle, RegularPolygon

from frame_drawings import balloon, parts_table

BEAM = 50
GAP = 35                                    # saddle underside to plate, nominal
SADDLE_L, FLOOR, CHEEK, CHEEK_H = 100, 8, 5, 35
SADDLE_W = BEAM + 1 + 2 * CHEEK             # 61
PLATE_L, PLATE_W, PLATE_T, OPENING = 100, 72, 6, 36
CASE, CASE_H, CASE_W = 44, 26, 72           # body, height, width over the screw columns
PCB, PCB_T, PCB_Z, HOLES = 38, 1.6, 16.5, 34
STUDS = [(38, 0), (-38, 18), (-38, -18)]
EAR_Y, PIN_X, YAW = 28, 9, 8
KNOB_D, KNOB_H = 16, 8
FILAMENT_G = 200                            # solid volume of the STLs × 1.27 g/cm3
PITCH = 0.7                                 # M4
P_TOP = -GAP
P_BOT = P_TOP - PLATE_T
C_BOT = P_BOT - CASE_H
PCB_FRONT = C_BOT + PCB_Z
LENS = PCB_FRONT - 23.7
SLOT_Z = (FLOOR + 10, FLOOR + 26)

WOOD, BLUE, ORANGE, GREY = "#e8d29a", "#8fb4d6", "#f5b95f", "#9a9a9a"
RED, GREEN, STEEL = "#d9415a", "#5fa86a", "#d5d9dc"

PARTS = {
    "P1": ("DRUK", "siodło na belkę", "PETG, siodlo.stl", f"{SADDLE_L}×{SADDLE_W}×{FLOOR + CHEEK_H}", 1,
           "zostaje na belce; dnem do stołu drukarki"),
    "P2": ("DRUK", "płytka regulacyjna", "PETG, plytka.stl", f"{PLATE_L}×{PLATE_W}×{PLATE_T}", 1,
           "gniazda na nakrętki do góry"),
    "P3": ("DRUK", "obudowa kamery", "PETG, obudowa.stl", f"{CASE}×{CASE_W}×{CASE_H + 3}", 1,
           "przodem (otwór Ø17) do stołu; drukować jako pierwszą i przymierzyć kamerę"),
    "P4": ("DRUK", "pokrętło", "PETG, pokretlo.stl", f"Ø{KNOB_D}×{KNOB_H}", 5, "3 na nakrętki (regulacja), 2 na łby K2"),
    "K1": ("ZAKUP", "śruba M4×60, łeb sześciokątny", "stal, pełny gwint (DIN 933)", "M4×60", 3, "regulacja: wisi w P1, łeb od góry"),
    "K2": ("ZAKUP", "śruba M4×40, łeb sześciokątny", "stal, pełny gwint (DIN 933)", "M4×40", 2, "zdejmowanie kamery: P4 + P3 + P2"),
    "K3": ("ZAKUP", "nakrętka M4", "stal (DIN 934)", "klucz 7", 11, "3 pod P1, 3 kontrujące nad P2, 3 w P4, 2 w P2"),
    "K4": ("ZAKUP", "podkładka M4", "stal (DIN 125)", "Ø9", 13, "9 na K1 (pod P1, nad i pod P2) + 4 pod wkręty K6"),
    "K5": ("ZAKUP", "wkręt M2×8", "stal", "M2×8", 4, "płytka kamery do słupków P3, w pilot Ø1,6"),
    "K6": ("ZAKUP", "wkręt do drewna 4×25, łeb płaski od spodu", "stal", "4×25", 4, "P1 do belki, po 2 z boku, w fasolkach"),
    "K7": ("ZAKUP", "opaska zaciskowa", "nylon, szer. do 2,5", "—", 1, "kabel USB do P2"),
    "C1": ("MAMY", "kamera DECXIN-3081V1", "AR0234, USB-C z tyłu", f"{PCB}×{PCB}", 1, "płytkę można obrócić co 90°"),
}


def rect(ax, x, z, w, h, color, lw=0.8, zo=2, **kw):
    ax.add_patch(Rectangle((x, z), w, h, fc=color, ec="k", lw=lw, zorder=zo, **kw))


def rounded(ax, w, h, color, r=4, zo=2, lw=1):
    ax.add_patch(FancyBboxPatch((-w / 2 + r, -h / 2 + r), w - 2 * r, h - 2 * r, boxstyle=f"round,pad={r}",
                                fc=color, ec="k", lw=lw, zorder=zo))


def measure(ax, a, b, off, text, vertical=False, gap=1.5):
    """Dimension between coordinates a and b, drawn at `off` on the other axis."""
    if vertical:
        ax.annotate("", (off, a), (off, b), arrowprops=dict(arrowstyle="<->", lw=0.7, shrinkA=0, shrinkB=0))
        ax.text(off - gap, (a + b) / 2, text, rotation=90, ha="right", va="center", fontsize=8)
    else:
        ax.annotate("", (a, off), (b, off), arrowprops=dict(arrowstyle="<->", lw=0.7, shrinkA=0, shrinkB=0))
        ax.text((a + b) / 2, off + gap, text, ha="center", va="bottom", fontsize=8)


def stud(ax, x, zo=4):
    """K1 hanging from the saddle floor with its nuts, washers and knob."""
    top = FLOOR - 3.2
    rect(ax, x - 2, top - 60, 4, 60, STEEL, 0.5, zo)
    rect(ax, x - 3.5, top, 7, 2.8, STEEL, 0.6, zo + 1)
    for z in (-0.8, P_TOP, P_BOT - 0.8):
        rect(ax, x - 4.5, z, 9, 0.8, "#fff", 0.5, zo + 1)
    for z in (-4, P_TOP + 0.8):
        rect(ax, x - 3.5, z, 7, 3.2, STEEL, 0.6, zo + 1)
    knob(ax, x, P_BOT - 0.8, zo + 1)
    rect(ax, x - 3.5, P_BOT - 0.8 - KNOB_H, 7, 3.2, STEEL, 0.6, zo + 2)


def knob(ax, x, top, zo=5):
    rect(ax, x - KNOB_D / 2, top - KNOB_H, KNOB_D, KNOB_H, RED, 0.7, zo)


def camera(ax, plug=True):
    f = PCB_FRONT
    rect(ax, -PCB / 2, f, PCB, PCB_T, GREEN, 0.7, 5)
    rect(ax, -8.5, f - 10.4, 17, 10.4, "#777", 0.6, 5)
    rect(ax, -6.5, f - 17, 13, 6.6, "#666", 0.6, 5)
    rect(ax, -8, f - 23.7, 16, 6.7, "#444", 0.6, 5)
    rect(ax, 10.8, f + PCB_T, 3.2, 6.6, STEEL, 0.6, 5)
    if plug:
        rect(ax, 8.9, f + PCB_T + 6.6, 7, 25, "#333", 0.6, 5)


def section_yz(ax):
    """Section across the beam through the lens axis."""
    rect(ax, -25, FLOOR, BEAM, BEAM, WOOD, 1)
    ax.text(0, FLOOR + 30, "belka\n50×50", ha="center", va="center", fontsize=9)
    w = (BEAM + 1) / 2
    ax.add_patch(Polygon([(-w - CHEEK, 0), (w + CHEEK, 0), (w + CHEEK, FLOOR + CHEEK_H), (w, FLOOR + CHEEK_H), (w, FLOOR),
                          (-w, FLOOR), (-w, FLOOR + CHEEK_H), (-w - CHEEK, FLOOR + CHEEK_H)], fc=BLUE, ec="k", lw=1, zorder=3))
    for s in (-1, 1):
        a, b = sorted((s * (w + CHEEK), s * (w + CHEEK - 25)))
        rect(ax, a, FLOOR + 17, b - a, 2.4, STEEL, 0.5, 6)
        rect(ax, min(s * (w + CHEEK), s * (w + CHEEK + 3)), FLOOR + 14.2, 3, 8, STEEL, 0.6, 6)
    for y in (-18, 18):                                             # studs behind the section
        ax.add_patch(Rectangle((y - 2, P_TOP), 4, GAP, fill=False, ec="grey", ls="--", lw=0.6, zorder=1))
    for a, b in ((-PLATE_W / 2, -OPENING / 2), (OPENING / 2, PLATE_W / 2)):
        rect(ax, a, P_BOT, b - a, PLATE_T, ORANGE, 1, 3)
    for s in (-1, 1):
        a, b = sorted((s * 19.5, s * CASE_W / 2))
        rect(ax, a, C_BOT, b - a, CASE_H, GREY, 1, 3)
        a, b = sorted((s * 8.5, s * 19.5))
        rect(ax, a, C_BOT, b - a, 2.5, GREY, 1, 3)
        rect(ax, s * EAR_Y - 2, C_BOT - 4.8, 4, 40, STEEL, 0.5, 6)
        knob(ax, s * EAR_Y, C_BOT, 5)
        rect(ax, s * EAR_Y - 3.5, C_BOT - 4.8 - 2.8, 7, 2.8, STEEL, 0.6, 7)
        rect(ax, s * EAR_Y - 3.5, P_BOT + 3, 7, 3.2, STEEL, 0.6, 7)
    camera(ax)


def assembly_page():
    fig = plt.figure(figsize=(16.54, 11.69))
    ax = fig.add_axes([0.02, 0.28, 0.96, 0.66])
    ax.set_aspect("equal")
    ax.axis("off")
    fig.suptitle("Mocowanie kamery — złożenie pod belką 50×50 (mm)", fontsize=14, y=0.97)

    section_yz(ax)
    balloon(ax, "P1", (-28, 2), (-52, 8))
    balloon(ax, "K6", (30, FLOOR + 18), (52, FLOOR + 30))
    balloon(ax, "P2", (-25, P_BOT + 4), (-52, P_TOP + 8))
    balloon(ax, "P3", (-24, C_BOT + 8), (-52, C_BOT + 12))
    balloon(ax, "K2", (EAR_Y, P_TOP + 1), (52, P_TOP + 12))
    balloon(ax, "P4", (EAR_Y + 6, C_BOT - 4), (52, C_BOT - 10))
    balloon(ax, "C1", (4, PCB_FRONT + 1), (0, P_TOP + 12))
    ax.text(22, P_TOP + 24, "wtyk\nUSB-C", fontsize=7, ha="left", va="center")
    measure(ax, FLOOR, LENS, -66, f"{FLOOR - LENS:.0f} od spodu belki do obiektywu", vertical=True)
    ax.text(0, -100, "PRZEKRÓJ W POPRZEK BELKI (przez oś obiektywu)", ha="center", fontsize=10)

    dx = 165                                                        # side view, shifted to the right
    t = matplotlib.transforms.Affine2D().translate(dx, 0) + ax.transData
    n_p = len(ax.patches)
    ax.add_patch(Rectangle((-75, FLOOR), 150, BEAM, fc=WOOD, ec="k", lw=1))
    rect(ax, -SADDLE_L / 2, 0, SADDLE_L, FLOOR + CHEEK_H, BLUE, 1, 3)
    for x in (-35, 35):
        ax.add_patch(FancyBboxPatch((x, SLOT_Z[0]), 0.01, SLOT_Z[1] - SLOT_Z[0], boxstyle="round,pad=2.25", fc=WOOD,
                                    ec="k", lw=0.7, zorder=4))
        ax.add_patch(Circle((x, FLOOR + 18), 4.5, fc=STEEL, ec="k", lw=0.7, zorder=5))
    for x in (38, -38):
        stud(ax, x, 2)
    rect(ax, -PLATE_L / 2, P_BOT, PLATE_L, PLATE_T, ORANGE, 1, 5)
    rect(ax, -CASE / 2, C_BOT, CASE, CASE_H, GREY, 1, 5)
    rect(ax, -14, C_BOT, 28, CASE_H, "#adadad", 0.8, 6)
    knob(ax, 0, C_BOT, 6)
    for p in ax.patches[n_p:]:
        p.set_transform(t)
    balloon(ax, "P1", (dx, 22), (dx - 12, 30))
    balloon(ax, "K6", (dx - 35, FLOOR + 18), (dx - 66, FLOOR + 18))
    balloon(ax, "K1", (dx + 38, -18), (dx + 66, -12))
    balloon(ax, "K3", (dx + 40, P_TOP + 2.4), (dx + 66, P_TOP + 3))
    balloon(ax, "P4", (dx + 44, P_BOT - 5), (dx + 66, P_BOT - 12))
    balloon(ax, "P3", (dx - 18, C_BOT + 8), (dx - 60, C_BOT + 4))
    balloon(ax, "P2", (dx - 46, P_BOT + 3), (dx - 66, P_BOT + 12))
    measure(ax, P_TOP, 0, dx - 8, f"{GAP}", vertical=True)
    measure(ax, dx - SADDLE_L / 2, dx + SADDLE_L / 2, FLOOR + BEAM + 4, f"{SADDLE_L}")
    ax.text(dx, -100, "WIDOK Z BOKU (wzdłuż belki = długość stołu)", ha="center", fontsize=10)

    cx, cy = 330, -10
    n_p = len(ax.patches)
    plate_top(ax)
    t = matplotlib.transforms.Affine2D().translate(cx, cy) + ax.transData
    for p in ax.patches[n_p:]:
        p.set_transform(t)
    balloon(ax, "P2", (cx + 25, cy + 30), (cx + 30, cy + 52))
    balloon(ax, "K1", (cx + 38, cy), (cx + 64, cy + 10))
    balloon(ax, "K2", (cx, cy - EAR_Y), (cx - 16, cy - 52))
    balloon(ax, "K7", (cx - 30, cy - 5), (cx - 64, cy - 8))
    ax.annotate("kołek P3", (cx + PIN_X, cy - EAR_Y), (cx + 26, cy - 46), fontsize=8, arrowprops=dict(arrowstyle="-", lw=0.5))
    measure(ax, cx - 38, cx + 38, cy + 40, "76")
    measure(ax, cy - 18, cy + 18, cx - 54, "36", vertical=True)
    ax.text(cx, -100, f"PŁYTKA P2 Z GÓRY (fasolki: obrót kadru ±{YAW}°)", ha="center", fontsize=10)

    parts_table(fig, list(PARTS), rect=(0.03, 0.015, 0.94, 0.255), fontsize=7.5, parts=PARTS)
    ax.set_xlim(-85, 405)
    ax.set_ylim(-108, 72)
    return fig


def plate_top(ax):
    rounded(ax, PLATE_L, PLATE_W, ORANGE, zo=2)
    rounded(ax, OPENING, OPENING, "white", 3, 3)
    for x, y in STUDS:
        r, a0 = np.hypot(x, y), np.arctan2(y, x)
        a = np.linspace(a0 - radians(YAW), a0 + radians(YAW), 20)
        out = [((r + 2.5) * np.cos(v), (r + 2.5) * np.sin(v)) for v in a]
        inn = [((r - 2.5) * np.cos(v), (r - 2.5) * np.sin(v)) for v in a[::-1]]
        ax.add_patch(Polygon(out + inn, fc="white", ec="k", lw=0.8, zorder=3, joinstyle="round"))
        ax.add_patch(Circle((x, y), 2, fc=STEEL, ec="k", lw=0.6, zorder=4))
    for s in (-1, 1):
        ax.add_patch(RegularPolygon((0, s * EAR_Y), 6, radius=4.2, fc=STEEL, ec="k", lw=0.8, zorder=3))
        ax.add_patch(Circle((0, s * EAR_Y), 2, fc="white", ec="k", lw=0.6, zorder=4))
        ax.add_patch(Circle((PIN_X, s * EAR_Y), 2, fc=GREY, ec="k", lw=0.6, zorder=4))
        ax.add_patch(Rectangle((-32.5, s * 5 - 1.25), 5, 2.5, fc="white", ec="k", lw=0.6, zorder=3))


def details_page():
    fig = plt.figure(figsize=(16.54, 11.69))
    fig.suptitle("Mocowanie kamery — detale, montaż i regulacja (mm)", fontsize=14, y=0.96)
    axes = [fig.add_axes(r) for r in ([0.02, 0.45, 0.30, 0.45], [0.34, 0.45, 0.32, 0.45], [0.68, 0.45, 0.30, 0.45])]
    for a in axes:
        a.set_aspect("equal")
        a.axis("off")
    a1, a2, a3 = axes

    rect(a1, -20, 0, 40, FLOOR, BLUE, 1, 2)
    rect(a1, -20, FLOOR, 40, 10, WOOD, 1, 2)
    rect(a1, -20, P_BOT, 40, PLATE_T, ORANGE, 1, 2)
    stud(a1, 0, 4)
    for txt, z, zt in (("łeb K1 w gnieździe P1", FLOOR - 1.5, 13), ("K4 + K3: mocno, na stałe", -2.5, -3),
                       ("K3 + K4: kontra,\nna końcu regulacji", P_TOP + 2.4, P_TOP + 9),
                       ("K4 + P4 z nakrętką K3:\npokrętło regulacji", P_BOT - 5, P_BOT - 8)):
        a1.annotate(txt, (4, z), (26, zt), fontsize=8.5, va="center", arrowprops=dict(arrowstyle="-", lw=0.5))
    a1.text(-18, 3, "P1", fontsize=9, fontweight="bold", va="center", zorder=9)
    a1.text(-18, P_BOT + 3, "P2", fontsize=9, fontweight="bold", va="center", zorder=9)
    measure(a1, P_TOP, 0, -12, f"{GAP} (nominalnie)", vertical=True)
    a1.set_xlim(-24, 68)
    a1.set_ylim(-60, 22)
    a1.set_title("D1. Śruba regulacyjna K1 (3 szt.)", fontsize=10)

    d = 14                                                          # case drawn lowered by d
    for a, b in ((-PLATE_W / 2, -OPENING / 2), (OPENING / 2, PLATE_W / 2)):
        rect(a2, a, d, b - a, PLATE_T, ORANGE, 1, 3)
    n = len(a2.patches)
    for s in (-1, 1):
        a, b = sorted((s * 19.5, s * CASE_W / 2))
        rect(a2, a, C_BOT, b - a, CASE_H, GREY, 1, 3)
        a, b = sorted((s * 8.5, s * 19.5))
        rect(a2, a, C_BOT, b - a, 2.5, GREY, 1, 3)
        a, b = sorted((s * 14, s * 19.5))
        rect(a2, a, C_BOT + 2.5, b - a, PCB_Z - 2.5, "#b5b5b5", 0.6, 3)
        rect(a2, s * HOLES / 2 - 1, PCB_FRONT - 6.4, 2, 8, STEEL, 0.5, 6)
        rect(a2, s * HOLES / 2 - 2, PCB_FRONT + PCB_T, 4, 1.4, STEEL, 0.5, 6)
        rect(a2, s * EAR_Y - 2, C_BOT - 4.8, 4, 40, STEEL, 0.5, 6)
        knob(a2, s * EAR_Y, C_BOT, 5)
        a2.add_patch(Polygon([(s * EAR_Y + 5, P_BOT), (s * EAR_Y + 5.5, P_BOT + 3), (s * EAR_Y + 8.5 - 0.5, P_BOT + 3),
                              (s * EAR_Y + 8, P_BOT)], fc=GREY, ec="k", lw=0.6, ls="--", zorder=2))
    camera(a2, plug=False)
    t = matplotlib.transforms.Affine2D().translate(0, -P_BOT) + a2.transData
    for p in a2.patches[n:]:
        p.set_transform(t)
    for s in (-1, 1):
        rect(a2, s * EAR_Y - 3.5, d + 3, 7, 3.2, STEEL, 0.6, 7)
    balloon(a2, "P2", (-22, d + 2), (-46, d + 10))
    balloon(a2, "K3", (EAR_Y + 2, d + 5), (46, d + 12))
    balloon(a2, "P3", (-24, -20), (-46, -12))
    balloon(a2, "K5", (HOLES / 2, 1 - CASE_H + PCB_Z + PCB_T), (4, 8))
    balloon(a2, "C1", (-9, -CASE_H + PCB_Z + 0.8), (-12, 8))
    balloon(a2, "P4", (EAR_Y + 6, -CASE_H - 4), (46, -CASE_H - 8))
    a2.text(0, -CASE_H - 14, "głowica obiektywu wystaje 7,2:\nostrość bez otwierania obudowy", ha="center", va="top", fontsize=8)
    a2.set_xlim(-54, 54)
    a2.set_ylim(-52, 32)
    a2.set_title("D2. Zdejmowanie kamery: 2 pokrętła K2, kołki ustalają położenie", fontsize=10)

    plate_top(a3)
    for k, (x, y) in zip("ABC", STUDS):
        a3.text(x + (7.8 if x > 0 else -8.5), y, k, fontsize=12, fontweight="bold", color="#b00", ha="center", va="center", zorder=9)
    a3.annotate("", (62, -46), (-62, -46), arrowprops=dict(arrowstyle="<->", lw=0.8))
    a3.text(0, -49, "wzdłuż stołu (belka)", ha="center", va="top", fontsize=8.5)
    a3.set_xlim(-66, 66)
    a3.set_ylim(-58, 42)
    a3.set_title("D3. Śruby regulacyjne A, B, C (płytka P2 z góry)", fontsize=10)

    along, across = (f"{degrees(atan(PITCH / base)):.1f}".replace(".", ",") for base in (76, 36))
    fig.text(0.03, 0.43, "\n".join([
        "KOLEJNOŚĆ MONTAŻU",
        "1. Przymiarka: K3 w gnieździe P2 i w P4, łeb K2 w P4, płytka kamery w P3.",
        "2. K1 w P1 od góry, od spodu K4 + K3 mocno. ZANIM P1 trafi na belkę: potem łby są zasłonięte.",
        "3. Na każdą K1 nakręcić nakrętkę K3 i założyć K4 (przyszła kontra nad P2).",
        "4. P1 na belkę nad środkiem boiska, nawiercić Ø2,5, skręcić K6 z podkładkami K4.",
        "5. P2 na K1, od spodu K4 i pokrętła P4 z nakrętką K3. Odstęp P1–P2 równy na trzech śrubach.",
        "6. Kamera C1 do P3 na K5, delikatnie. K3 w gniazda na górze P2 (kropla kleju, żeby nie wypadły).",
        "7. Wtyk USB przez otwór P2, kabel opaską K7 do P2 z zapasem na opuszczenie P3. P3 na kołki i dokręcić K2.",
    ]), fontsize=9.5, va="top", linespacing=1.6)
    fig.text(0.03, 0.215, "\n".join([
        "ZDEJMOWANIE KAMERY",
        "Odkręcić dwa pokrętła K2, opuścić P3, wypiąć USB. Śrub A, B, C nie ruszać.",
        "Po założeniu sprawdzić 4 rogi kalibracji: luz na kołkach może przesunąć obraz o kilka mm.",
    ]), fontsize=9.5, va="top", linespacing=1.6)
    fig.text(0.56, 0.43, "\n".join([
        "REGULACJA (podgląd z kamery na żywo)",
        "1. Poluzować kontry K3 nad P2.",
        f"2. Obrót kadru: przekręcić całą P2 w fasolkach (±{YAW}°).",
        f"3. Wzdłuż stołu: pokrętło A. 1 obrót = {along}°, ok. {1000 * PITCH / 76:.0f} mm na boisku z 1 m.",
        f"4. W poprzek: B i C w przeciwne strony. 1 obrót jednego = {across}°, ok. {1000 * PITCH / 36:.0f} mm z 1 m.",
        "5. Kadr jedzie w stronę tej krawędzi P2, która idzie do góry.",
        "6. Dokręcić kontry, sprawdzić kadr jeszcze raz, potem kalibracja 4 rogów.",
    ]), fontsize=9.5, va="top", linespacing=1.6)
    fig.text(0.56, 0.235, "\n".join([
        "UWAGI",
        "Dłuższy bok obrazu ma iść wzdłuż stołu. Jeśli nie idzie, obrócić płytkę kamery w P3 o 90°.",
        "Siodło ma luz 0,5 na stronę; kantówkę grubszą niż 51 trzeba zebrać albo zmienić „belka” w SCAD.",
        "Długi, sztywny wtyk: przejściówka kątowa USB-C albo większy „odstep” i dłuższe K1.",
        "Model sprawdzony na kolizje w OpenSCAD, pasowania do potwierdzenia na wydruku.",
    ]), fontsize=9.5, va="top", linespacing=1.6)
    return fig


def list_page(out):
    fig = plt.figure(figsize=(16.54, 11.69))
    fig.suptitle("Mocowanie kamery — wydruki i lista zakupów", fontsize=14, y=0.96)
    groups = [("DO DRUKU", "DRUK", 0.745, 0.15), ("DO KUPIENIA", "ZAKUP", 0.455, 0.24)]
    for title, g, y, h in groups:
        fig.text(0.03, y + h + 0.008, title, fontsize=11, fontweight="bold")
        parts_table(fig, [s for s, p in PARTS.items() if p[0] == g], rect=(0.03, y, 0.94, h), fontsize=8.5, parts=PARTS)
    fig.text(0.03, 0.415, "\n".join([
        "DRUK",
        "PETG (nie PLA: płynie pod stałym dociskiem śrub), 4 obrysy, wypełnienie ok. 40%, bez podpór.",
        f"Filament: najwyżej ok. {FILAMENT_G} g na komplet (liczone jak dla pełnych brył).",
        "Najpierw P3 i jedno P4, przymiarka, potem reszta.",
        "",
        "ZAKUPY",
        "K3 i K4 najlepiej z zapasem kilku sztuk.",
        "K1 i K2 muszą mieć gwint na całej długości.",
        "Przed zakupem K5 sprawdzić, czy M2 przechodzi",
        "przez otwory Ø2 w płytce kamery.",
        "",
        "NARZĘDZIA",
        "Klucz płaski 7 (najlepiej dwa), mały krzyżak do M2,",
        "wkrętak lub wkrętarka, wiertło Ø2,5 do drewna.",
        "",
        "PLIKI",
        "STL i SCAD: PROJEKTP/mocowanie_kamery",
    ]), fontsize=9.5, va="top", linespacing=1.5)
    for i, (name, cap) in enumerate((("gora", "widok z góry"), ("dol", "widok od dołu"))):
        ax = fig.add_axes([0.46 + i * 0.265, 0.05, 0.25, 0.32])
        ax.imshow(plt.imread(out / f"kamera-mocowanie-3d-{name}.png"))
        ax.axis("off")
        ax.set_title(cap, fontsize=9)
    return fig


def main(out):
    out = Path(out)
    out.mkdir(parents=True, exist_ok=True)
    pages = {"zlozenie": assembly_page, "detale": details_page, "lista": lambda: list_page(out)}
    with PdfPages(out / "kamera-mocowanie.pdf") as pdf:
        for name, make in pages.items():
            fig = make()
            pdf.savefig(fig)
            fig.savefig(out / f"kamera-mocowanie-{name}.png", dpi=150)
            plt.close(fig)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "docs/foosball/drawings")
