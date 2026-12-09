"""Drawings of the legs and the camera gantry (two separate V-slot assemblies) and of both with the MDF box.

Run: python tools/table/frame_drawings.py docs/foosball/drawings
Writes rama.pdf (all pages) and a PNG per page. All values in mm.

Axes: x along the table (0 = outer face of the left short band), y across (0 = outer face of the
front long band, player L side), z up from the floor.

Legs: four short 4040 in the box corners, under the playfield, bolted through both bands, with an H of 2040 low down.
Gantry: two portals of 4040 masts standing against the outer faces of the short bands, bolted through the band to a
backing plate under the playfield, joined at the top by a closed 2040 frame with the camera beam across the middle.
"""
import sys
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.backends.backend_pdf import PdfPages
from matplotlib.patches import Circle, Polygon, Rectangle
from mpl_toolkits.mplot3d.art3d import Poly3DCollection

from drawings import BAND_H, FIELD_TOP, GOAL_H, GOAL_W, HANDLE, LONG_L, ROD_D, ROD_OWNER_FRONT, ROD_X, ROD_Z, T, dim

# --- assumptions (see docs/foosball/table-build.md, "Nogi i stelaż kamery")
FIELD_Z = 750               # playfield surface above floor, to confirm
CAM_H = 1355                # lens above playfield, >= h_min 1354 (camera-geometry.md, p. 10)
CAM_STACK = 90              # beam underside to lens: ball head 30, plate 6, housing 42, lens 12
FOOT = 25                   # levelling foot, M8, adjustable roughly 15..40
MAST_INSET = 60             # mast set back from the long band face: room for the goalie hand, clear of the leg
RAIL_Z = 130                # bottom of the lower stretchers

W = 736                     # box outer width
BOX_Z = FIELD_Z - FIELD_TOP
BOX_TOP = BOX_Z + BAND_H
CAM_Z = FIELD_Z + CAM_H
BEAM_Z = CAM_Z + CAM_STACK  # underside of the 2040 top beams
TOP_Z = BEAM_Z + 40
CX, CY = LONG_L / 2, W / 2
BRACE = 300                 # 2020 knee brace, 45 deg cuts
BRACE_LEG = round(BRACE / 2 ** 0.5)
LED = 8                     # aluminium LED channel under the long beams
DISP_W, DISP_H, DISP_T = 640, 160, 15   # 2 x P5 64x32 module

# legs: inside the box corners, top just under the 2020 playfield rail
LEG_TOP = FIELD_Z - T - 20
LEG_L = LEG_TOP - FOOT
LEGS_X = [(T, T + 40), (LONG_L - T - 40, LONG_L - T)]
LEGS_Y = [(T, T + 40), (W - T - 40, W - T)]
LEG_RAIL_SHORT = LEGS_Y[1][0] - LEGS_Y[0][1]
LEG_RAIL_LONG = (LEGS_X[1][0] + 10) - (LEGS_X[0][1] - 10)          # between the short stretchers
LEG_BOLTS_Z = [BOX_Z + 40, BOX_Z + 110]

# gantry: masts outside the short bands, from the box bottom edge to the top frame
MAST_L = TOP_Z - BOX_Z
MASTS_X = [(-40, 0), (LONG_L, LONG_L + 40)]
MASTS_Y = [(MAST_INSET, MAST_INSET + 40), (W - MAST_INSET - 40, W - MAST_INSET)]
PY = MAST_INSET + 20        # y of the long beams = mast centre line
SHORT_IN = MASTS_Y[1][0] - MASTS_Y[0][1]
CAM_BEAM = (W - PY - 10) - (PY + 10)
MAST_BOLTS_Z = [BOX_Z + 30, BOX_Z + 125]          # under the playfield, through the backing plate
MAST_TOP_BOLT_Z = BOX_TOP - 30                     # above the playfield: countersunk, flush inside
PLATE = (BOX_Z + 10, FIELD_Z - T - 4)              # backing plate z range (5 mm alu, 40 wide)

HALF_X = 5.76 / 2 / 6       # tan(HFOV/2) for AR0234 + 6 mm
HALF_Y = 3.60 / 2 / 6

C4040, C2040, C2020 = "#7d858c", "#a7aeb4", "#cfd4d8"
CLEG = "#5d7a8c"
MDF, MDF2, FIELD_C = "#c9a77c", "#e0c49c", "#d8ead8"
LED_C, CAM_C, DISP_C = "#f2c200", "#333333", "#552222"

CUT_LIST = [
    ("NOGI", "4040", "noga", LEG_L, 4, f"gwint M8 na dole (nóżka); góra {LEG_TOP} pod ramą 2020 boiska"),
    ("NOGI", "2040", "poprzeczka dolna krótka", LEG_RAIL_SHORT, 2, f"między nogami pod krótką bandą, spód {RAIL_Z}"),
    ("NOGI", "2040", "poprzeczka dolna podłużna", LEG_RAIL_LONG, 1, "środkiem pod boiskiem, razem z krótkimi rama H"),
    ("STELAŻ", "4040", "słupek", MAST_L, 4, f"od dolnej krawędzi bandy ({BOX_Z}) do {TOP_Z}"),
    ("STELAŻ", "2040", "belka górna długa", LONG_L, 2, "na sztorc, LED pod spodem"),
    ("STELAŻ", "2040", "belka górna krótka", SHORT_IN, 2, "na sztorc"),
    ("STELAŻ", "2040", "belka kamery (poprzeczna)", CAM_BEAM, 1, "przesuwna w x po rowkach belek długich"),
    ("STELAŻ", "2020", "zastrzał górny 45°", BRACE, 8, "długość po dłuższym boku, oba końce 45°"),
]

HARDWARE = [
    ("kątownik 20×40 z wypustem", 36,
     "stelaż: 8 narożników + 2 belka kamery; nogi: 4 poprzeczki krótkie + 2 H + 4 góra nogi do ramy boiska (po 2, góra nogi po 1)"),
    ("płytka narożna L 5-otworowa", 4, "wierzch narożników ramy górnej stelaża"),
    ("łącznik zastrzału / zawiasowy 20 mm", 16, "oba końce 8 zastrzałów"),
    ("śruba M5×10 + nakrętka młoteczkowa M5 (rowek 6)", 170, "kątowniki, płytki, łączniki — z zapasem"),
    ("śruba M5×40 łeb płaski/meblowy + nakr. młoteczkowa M5 + podkł. poszerzana", 16,
     "nogi: 2 przez bandę długą + 2 przez krótką na nogę"),
    ("śruba M5×45 + nakr. młoteczkowa M5 + podkładka", 16, "słupki: 4 na słupek przez bandę i płytkę dociskową"),
    ("śruba M5×40 łeb stożkowy (wpuszczony w MDF) + nakr. młoteczkowa", 8, "słupki: 2 na słupek nad boiskiem"),
    ("płaskownik aluminiowy 40×5, L=140, 4 otwory Ø5,5", 4, "płytka dociskowa od środka skrzyni pod boiskiem"),
    ("nóżka poziomująca M8, stopka Ø40–60 z gumą", 4, "w nagwintowany otwór środkowy nogi 4040"),
    ("gwintownik M8", 1, "sprawdzić średnicę otworu środkowego 4040 przed zakupem"),
    ("zaślepka 4040", 4, "góra słupków"),
    ("głowica kulowa 1/4\" z blokadą, niska (≤30)", 1, "pod belką kamery, śruba 1/4\" w płytce w rowku"),
    ("profil aluminiowy LED 1 m z dyfuzorem mlecznym", 4, "wzdłuż belek długich (cięte na 1236)"),
    ("zaślepki rowka 6 mm, opaski, uchwyty kabli", 1, "komplet"),
]


# ---------------------------------------------------------------- 2D helpers

def box(ax, x, y, w, h, color, lw=0.8, alpha=1.0, z=2):
    ax.add_patch(Rectangle((x, y), w, h, fc=color, ec="k", lw=lw, alpha=alpha, zorder=z))


def hid(ax, x, y, w, h, z=1, color="grey"):
    ax.add_patch(Rectangle((x, y), w, h, fill=False, lw=0.5, ls="--", ec=color, zorder=z))


def brace2d(ax, x_post, z_top, direction, z=3):
    """45 deg knee brace in a vertical plane, from the mast face at x_post to the beam underside."""
    s = 20 / 2 ** 0.5
    a = (x_post, z_top - BRACE_LEG)
    b = (x_post + direction * BRACE_LEG, z_top)
    ax.add_patch(Polygon([(a[0], a[1] - 2 * s), (b[0] + direction * 2 * s, b[1]), b, a],
                         closed=True, fc=C2020, ec="k", lw=0.7, zorder=z))


def foot(ax, x_mid):
    ax.add_patch(Rectangle((x_mid - 4, 8), 8, FOOT - 8, fc="#888", ec="k", lw=0.5))
    ax.add_patch(Rectangle((x_mid - 25, 0), 50, 8, fc="#333", ec="k", lw=0.5))


def zlabel(ax, x, z, text, left=True):
    ax.plot([x - 40, x + 40], [z, z], lw=0.4, color="#06c")
    ax.text(x + (-50 if left else 50), z, text, ha="right" if left else "left", va="center", fontsize=7,
            color="#06c")


def floor(ax, x0, x1):
    ax.plot([x0, x1], [0, 0], lw=1.2, color="k")
    for x in range(int(x0), int(x1), 60):
        ax.plot([x, x - 30], [0, -30], lw=0.4, color="k")


def bolt(ax, x, z, color="#c00"):
    ax.add_patch(Circle((x, z), 5, fc="white", ec=color, lw=0.8, zorder=6))


def camera(ax, cx):
    box(ax, cx - 4, BEAM_Z - 18, 8, 18, "#444", lw=0.4, z=6)
    ax.add_patch(Circle((cx, BEAM_Z - 24), 10, fc="#444", ec="k", lw=0.5, zorder=6))
    box(ax, cx - 25, CAM_Z + 54, 50, 6, "#888", lw=0.4, z=6)
    box(ax, cx - 25, CAM_Z + 12, 50, 42, CAM_C, lw=0.5, z=6)
    box(ax, cx - 8, CAM_Z, 16, 12, "#111", lw=0.5, z=6)


# box: "solid", "ghost" (dashed outline for reference) or None
def front_view(ax, ox, legs=True, gantry=True, mdf="solid"):
    """Looking from the player L side (y < 0) toward +y: x to the right, z up."""
    floor(ax, ox - 150, ox + LONG_L + 150)
    if legs:
        for x0, x1 in LEGS_X:
            z_vis = BOX_Z if mdf == "solid" else LEG_TOP
            box(ax, ox + x0, FOOT, 40, z_vis - FOOT, CLEG, z=1)
            if mdf == "solid":
                hid(ax, ox + x0, BOX_Z, 40, LEG_TOP - BOX_Z, z=4)
            foot(ax, ox + (x0 + x1) / 2)
            for zb in LEG_BOLTS_Z:
                bolt(ax, ox + (x0 + x1) / 2, zb, "#06c")
        box(ax, ox + LEGS_X[0][1] - 10, RAIL_Z, LEG_RAIL_LONG, 40, C2040, z=1)
    if mdf == "solid":
        box(ax, ox, BOX_Z, LONG_L, BAND_H, MDF, lw=1.2, z=2)
        ax.plot([ox, ox + LONG_L], [FIELD_Z] * 2, lw=0.6, ls="--", color="#555", zorder=3)
        for x, front in zip(ROD_X, ROD_OWNER_FRONT):
            ax.add_patch(Circle((ox + x, FIELD_Z + ROD_Z), ROD_D / 2 + 4 if front else ROD_D / 2,
                                fc="#9aa" if front else "white", ec="k", lw=0.6, zorder=4))
        if legs:
            for x0, x1 in LEGS_X:
                for zb in LEG_BOLTS_Z:
                    bolt(ax, ox + (x0 + x1) / 2, zb, "#06c")
    elif mdf == "ghost":
        hid(ax, ox, BOX_Z, LONG_L, BAND_H, z=0, color="#b08850")
        ax.text(ox + LONG_L / 2, BOX_Z + BAND_H / 2, "skrzynia (odniesienie)", ha="center", va="center",
                fontsize=8, color="#b08850")
    if gantry:
        for x0, _ in MASTS_X:
            box(ax, ox + x0, BOX_Z, 40, MAST_L, C4040, z=3)
            for zb in MAST_BOLTS_Z + [MAST_TOP_BOLT_Z]:
                bolt(ax, ox + x0 + 20, zb)
        box(ax, ox, BEAM_Z, LONG_L, 40, C2040, z=3)
        hid(ax, ox + CX - 10, BEAM_Z, 20, 40, z=4)
        brace2d(ax, ox, BEAM_Z, +1)
        brace2d(ax, ox + LONG_L, BEAM_Z, -1)
        camera(ax, ox + CX)
        box(ax, ox, BEAM_Z - LED, LONG_L, LED, LED_C, lw=0.4, z=3)


def side_view(ax, ox, legs=True, gantry=True, mdf="solid", display=False):
    """Looking from the left short end (x < 0) toward +x: y to the right (as in the top view), z up."""
    floor(ax, ox - 100, ox + W + 100)
    if legs:
        for y0, y1 in LEGS_Y:
            box(ax, ox + y0, FOOT, 40, (BOX_Z if mdf == "solid" else LEG_TOP) - FOOT, CLEG, z=1)
            foot(ax, ox + (y0 + y1) / 2)
        box(ax, ox + LEGS_Y[0][1], RAIL_Z, LEG_RAIL_SHORT, 40, C2040, z=1)
        hid(ax, ox + CY - 10, RAIL_Z, 20, 40, z=2)
    if mdf == "solid":
        box(ax, ox, BOX_Z, W, BAND_H, MDF2, lw=1.2, z=2)
        for y in (0, W - T):
            box(ax, ox + y, BOX_Z, T, BAND_H, MDF, lw=0.6, z=2)
        box(ax, ox + (W - GOAL_W) / 2, FIELD_Z, GOAL_W, GOAL_H, "white", lw=0.6, z=3)
        ax.plot([ox, ox + W], [FIELD_Z] * 2, lw=0.6, ls="--", color="#555", zorder=3)
        ax.plot([ox - HANDLE, ox + W + HANDLE], [FIELD_Z + ROD_Z] * 2, lw=2, color="#9aa", zorder=4)
        if legs:
            for y0, y1 in LEGS_Y:
                for zb in LEG_BOLTS_Z:
                    bolt(ax, ox + (y0 + y1) / 2, zb, "#06c")
    elif mdf == "ghost":
        hid(ax, ox, BOX_Z, W, BAND_H, z=0, color="#b08850")
    if gantry:
        for y0, _ in MASTS_Y:
            box(ax, ox + y0, BOX_Z, 40, MAST_L, C4040, z=3)
            for zb in MAST_BOLTS_Z + [MAST_TOP_BOLT_Z]:
                bolt(ax, ox + y0 + 20, zb)
            box(ax, ox + y0 + 10, BEAM_Z - LED, 20, LED, LED_C, lw=0.4, z=4)
        box(ax, ox + MASTS_Y[0][1], BEAM_Z, SHORT_IN, 40, C2040, z=3)
        brace2d(ax, ox + MASTS_Y[0][1], BEAM_Z, +1)
        brace2d(ax, ox + MASTS_Y[1][0], BEAM_Z, -1)
        camera(ax, ox + CY)
    if display:
        z0 = BEAM_Z - 20 - DISP_H
        ax.add_patch(Rectangle((ox + (W - DISP_W) / 2, z0), DISP_W, DISP_H, fc=DISP_C, ec="k", lw=0.8,
                               alpha=0.35, zorder=7))
        ax.text(ox + W / 2, z0 + DISP_H / 2, "tablica P5 640×160\n(półprzezroczyście)", ha="center",
                va="center", fontsize=7, color="white", zorder=8)


def top_view(ax, oy, legs=True, gantry=True, mdf="solid", display=False):
    """From above: x to the right, y up (y = 0 is the player L side, at the bottom)."""
    if mdf == "solid":
        box(ax, 0, oy, LONG_L, W, "white", lw=1.2, z=1)
        box(ax, T, oy + T, LONG_L - 2 * T, W - 2 * T, FIELD_C, lw=0, z=1)
        for y in (0, W - T):
            box(ax, 0, oy + y, LONG_L, T, MDF, lw=0.6, z=1)
        for x in (0, LONG_L - T):
            box(ax, x, oy + T, T, W - 2 * T, MDF2, lw=0.6, z=1)
        for x, front in zip(ROD_X, ROD_OWNER_FRONT):
            y0, y1 = (-HANDLE, W + 30) if front else (-30, W + HANDLE)
            box(ax, x - ROD_D / 2, oy + y0, ROD_D, y1 - y0, "#9aa", lw=0.4, z=1)
        ax.add_patch(Rectangle((CX - CAM_H * HALF_X, oy + CY - CAM_H * HALF_Y), 2 * CAM_H * HALF_X,
                               2 * CAM_H * HALF_Y, fill=False, ec="#c00", lw=0.8, ls="-.", zorder=6))
    elif mdf == "ghost":
        hid(ax, 0, oy, LONG_L, W, z=0, color="#b08850")
        hid(ax, T, oy + T, LONG_L - 2 * T, W - 2 * T, z=0, color="#b08850")
    if legs:
        draw = hid if mdf == "solid" else (lambda a, x, y, w, h: box(a, x, y, w, h, CLEG, z=2))
        for x0, _ in LEGS_X:
            for y0, _ in LEGS_Y:
                draw(ax, x0, oy + y0, 40, 40)
        if mdf != "solid":
            for x0, _ in LEGS_X:
                box(ax, x0 + 10, oy + LEGS_Y[0][1], 20, LEG_RAIL_SHORT, C2040, z=1)
            box(ax, LEGS_X[0][1] - 10, oy + CY - 10, LEG_RAIL_LONG, 20, C2040, z=1)
    if gantry:
        for x0, _ in MASTS_X:
            for y0, _ in MASTS_Y:
                box(ax, x0, oy + y0, 40, 40, C4040, z=4)
        for y0, _ in MASTS_Y:
            box(ax, 0, oy + y0 + 10, LONG_L, 20, C2040, z=3)
        for x0, _ in MASTS_X:
            box(ax, x0 + 10, oy + MASTS_Y[0][1], 20, SHORT_IN, C2040, z=3)
        box(ax, CX - 10, oy + PY + 10, 20, CAM_BEAM, C2040, z=3)
        box(ax, CX - 25, oy + CY - 25, 50, 50, CAM_C, lw=0.5, z=5)
    if display:
        box(ax, -40 - DISP_T, oy + (W - DISP_W) / 2, DISP_T, DISP_W, DISP_C, z=6)


def sheet(title):
    fig, ax = plt.subplots(figsize=(16.54, 11.69))
    ax.set_aspect("equal")
    ax.axis("off")
    fig.suptitle(title, fontsize=14, y=0.97)
    return fig, ax


def notes(fig, lines):
    fig.text(0.04, 0.03, "\n".join(lines), fontsize=8.5, va="bottom")


# ---------------------------------------------------------------- pages

def gantry_page():
    fig, ax = sheet("Stelaż kamery — dwie bramki 4040 przy krótkich bandach + rama górna 2040 (mm)")
    front_view(ax, 0, legs=False, mdf="ghost")
    dim(ax, -40, TOP_Z, LONG_L + 40, TOP_Z, f"{LONG_L + 80}", 90)
    dim(ax, 0, BEAM_Z, LONG_L, BEAM_Z, f"{LONG_L} (w świetle słupków = belka długa)", -480)
    dim(ax, LONG_L + 40, BOX_Z, LONG_L + 40, TOP_Z, f"słupek {MAST_L}", 90, vertical=True)
    dim(ax, LONG_L + 40, 0, LONG_L + 40, TOP_Z, f"{TOP_Z}", 190, vertical=True)
    ax.annotate(f"zastrzał 2020 L={BRACE}, 45°\n(ramię {BRACE_LEG})", (BRACE_LEG / 2, BEAM_Z - BRACE_LEG / 2),
                (60, BEAM_Z - BRACE_LEG - 160), fontsize=7, arrowprops=dict(arrowstyle="-", lw=0.5))
    ax.annotate("głowica kulowa 1/4\" + kamera\npod belką kamery", (CX + 25, CAM_Z + 30), (CX + 120, CAM_Z - 300),
                fontsize=7, arrowprops=dict(arrowstyle="-", lw=0.5))
    ax.text(-60, MAST_TOP_BOLT_Z + 60, "śruby przez\nbandę krótką", ha="right", va="center", fontsize=7, color="#c00")
    zlabel(ax, -150, BOX_Z, f"dół bandy {BOX_Z}")
    zlabel(ax, -150, CAM_Z, f"obiektyw {CAM_Z}")
    ax.text(LONG_L / 2, -170, "WIDOK OD GRACZA L (strona długa)", ha="center", fontsize=10)

    sx = LONG_L + 650
    side_view(ax, sx, legs=False, mdf="ghost")
    dim(ax, sx + MASTS_Y[0][0], TOP_Z, sx + MASTS_Y[1][1], TOP_Z, f"{MASTS_Y[1][1] - MASTS_Y[0][0]}", 90)
    dim(ax, sx + MASTS_Y[0][1], BEAM_Z, sx + MASTS_Y[1][0], BEAM_Z, f"{SHORT_IN}", -480)
    ax.plot([sx, sx], [BOX_Z - 200, BOX_Z], lw=0.4, color="grey", ls=":")
    ax.annotate("", (sx, BOX_Z - 150), (sx + MAST_INSET, BOX_Z - 150), arrowprops=dict(arrowstyle="<->", lw=0.6))
    ax.text(sx - 20, BOX_Z - 150, f"{MAST_INSET} od lica\nbandy długiej", fontsize=7, ha="right", va="center")
    ax.text(sx + W / 2, -170, "WIDOK OD KRÓTKIEJ STRONY", ha="center", fontsize=10)

    ty = -1300
    top_view(ax, ty, legs=False, mdf="ghost")
    dim(ax, 0, ty + W, CX, ty + W, f"{CX:.0f}", 60)
    dim(ax, LONG_L + 40, ty + PY + 10, LONG_L + 40, ty + W - PY - 10, f"belka kamery {CAM_BEAM}", 80,
        vertical=True)
    dim(ax, LONG_L + 40, ty, LONG_L + 40, ty + PY, f"{PY}", 200, vertical=True)
    ax.text(LONG_L / 2, ty - 120, "RZUT Z GÓRY (dół = gracz L)", ha="center", fontsize=10)

    notes(fig, [
        f"Stelaż jest osobnym zespołem: zdejmujesz go z odkręconej skrzyni, najdłuższy element to słupek {MAST_L}. Skrzynia (przerywana) tylko dla odniesienia.",
        f"Słupek stoi na licu bandy krótkiej, od jej dolnej krawędzi ({BOX_Z}). Pod boiskiem 2 × 2 śruby M5 przez bandę i płytkę dociskową 40×5 od środka skrzyni,"
        f" nad boiskiem 2 śruby z łbem stożkowym wpuszczonym w MDF (z = {MAST_TOP_BOLT_Z}). Detal na stronie z detalami.",
        f"Obiektyw {CAM_Z} = {CAM_H} nad boiskiem przy boisku na {FIELD_Z} (do potwierdzenia). Belka kamery przesuwa się w x, kamera po niej w y, głowica — pochylenie.",
        "Wierzch ramy równo z wierzchem słupków, belki 2040 na sztorc. 8 zastrzałów 2020 w narożnikach górnych (obie płaszczyzny).",
    ])
    ax.set_xlim(-500, sx + W + 300)
    ax.set_ylim(ty - 250, TOP_Z + 250)
    return fig


def legs_page():
    fig, ax = sheet("Nogi — 4 × 4040 w narożnikach skrzyni + rama H z 2040 (mm)")
    front_view(ax, 0, gantry=False, mdf="ghost")
    dim(ax, LEGS_X[0][0], 0, LEGS_X[1][1], 0, f"{LEGS_X[1][1] - LEGS_X[0][0]} (zewn. nóg)", -120)
    dim(ax, LONG_L, FOOT, LONG_L, LEG_TOP, f"noga {LEG_L}", 90, vertical=True)
    dim(ax, LONG_L, 0, LONG_L, LEG_TOP, f"{LEG_TOP}", 170, vertical=True)
    dim(ax, LONG_L, 0, LONG_L, RAIL_Z, f"{RAIL_Z}", 30, vertical=True)
    dim(ax, LEGS_X[0][1] - 10, RAIL_Z + 40, LEGS_X[1][0] + 10, RAIL_Z + 40, f"podłużna {LEG_RAIL_LONG}", 60)
    zlabel(ax, -100, FIELD_Z, f"boisko {FIELD_Z}")
    zlabel(ax, -100, BOX_Z, f"dół bandy {BOX_Z}")
    ax.text(LONG_L / 2, -260, "WIDOK OD GRACZA L", ha="center", fontsize=10)

    sx = LONG_L + 650
    side_view(ax, sx, gantry=False, mdf="ghost")
    dim(ax, sx + LEGS_Y[0][1], RAIL_Z + 40, sx + LEGS_Y[1][0], RAIL_Z + 40, f"{LEG_RAIL_SHORT}", 60)
    dim(ax, sx, BOX_Z + BAND_H, sx + W, BOX_Z + BAND_H, f"{W}", 40)
    ax.text(sx + W / 2, -260, "WIDOK OD KRÓTKIEJ STRONY", ha="center", fontsize=10)

    ty = -1100
    top_view(ax, ty, gantry=False, mdf="ghost")
    dim(ax, 0, ty + W, T, ty + W, f"{T}", 60)
    ax.text(LONG_L / 2, ty - 120, "RZUT Z GÓRY (bez boiska)", ha="center", fontsize=10)

    notes(fig, [
        f"Noga wchodzi od dołu w narożnik skrzyni (wewnątrz band), góra na {LEG_TOP} — tuż pod ramą 2020 boiska, z którą łączy ją kątownik.",
        f"Do band: 2 śruby M5 przez bandę długą i 2 przez krótką (niebieskie, z = {', '.join(map(str, LEG_BOLTS_Z))}), nakrętki młoteczkowe w rowkach nogi.",
        "Narożniki pod boiskiem są wolne od bramek (środek krótkiej bandy) i elektroniki — sprawdzić przy projekcie skrzynek bramek.",
        "Brak poprzeczek po stronach graczy (miejsce na nogi). Nóżki poziomujące M8 w nagwintowanym otworze środkowym 4040.",
    ])
    ax.set_xlim(-500, sx + W + 300)
    ax.set_ylim(ty - 250, BOX_TOP + 250)
    return fig


def assembly_page():
    fig, ax = sheet("Złożenie: nogi + skrzynia + stelaż kamery + światło + tablica (mm)")
    front_view(ax, 0)
    box(ax, -40 - DISP_T, BEAM_Z - 20 - DISP_H, DISP_T, DISP_H, DISP_C, z=6)
    for sgn in (-1, 1):
        ax.plot([CX, CX + sgn * CAM_H * HALF_X], [CAM_Z, FIELD_Z], lw=0.7, ls="-.", color="#c00", zorder=5)
    ax.text(CX + 30, (CAM_Z + FIELD_Z) / 2, f"kadr {2 * CAM_H * HALF_X:.0f}\n(HFOV 51°)", fontsize=7, color="#c00")
    ax.text(CX, TOP_Z + 40, "żółte: LED z dyfuzorem pod belkami długimi (DC, bez PWM)", ha="center", va="bottom",
            fontsize=7, color="#a80")
    ax.text(-70, BEAM_Z - 20 - DISP_H - 60, "tablica P5", ha="right", va="top", fontsize=7, color=DISP_C)
    zlabel(ax, -150, FIELD_Z, f"boisko {FIELD_Z}")
    zlabel(ax, -150, BOX_Z, f"dół bandy {BOX_Z}")
    zlabel(ax, -150, BOX_TOP, f"góra band {BOX_TOP}")
    zlabel(ax, -150, CAM_Z, f"obiektyw {CAM_Z}")
    zlabel(ax, LONG_L + 230, TOP_Z, f"{TOP_Z}", left=False)
    dim(ax, LONG_L + 40, FIELD_Z, LONG_L + 40, CAM_Z, f"h = {CAM_H}", 120, vertical=True)
    ax.text(LONG_L / 2, -230, "WIDOK OD GRACZA L\n(śruby: niebieskie noga–skrzynia, czerwone słupek–skrzynia)",
            ha="center", fontsize=10)

    sx = LONG_L + 650
    side_view(ax, sx, display=True)
    for sgn in (-1, 1):
        ax.plot([sx + CY, sx + CY + sgn * CAM_H * HALF_Y], [CAM_Z, FIELD_Z], lw=0.7, ls="-.", color="#c00",
                zorder=5)
    ax.text(sx + CY, FIELD_Z + 300, f"kadr {2 * CAM_H * HALF_Y:.0f}\n(VFOV 33°)", fontsize=7, color="#c00",
            ha="center", zorder=6)
    ax.text(sx + W / 2, -170, "WIDOK OD KRÓTKIEJ STRONY", ha="center", fontsize=10)

    ty = -1350
    top_view(ax, ty, display=True)
    ax.text(LONG_L / 2, ty - HANDLE - 110, "RZUT Z GÓRY (czerwony prostokąt = kadr na boisku, przerywane = nogi)",
            ha="center", fontsize=10)
    dim(ax, -40 - DISP_T, ty + W + HANDLE, LONG_L + 40, ty + W + HANDLE, f"{LONG_L + 80 + DISP_T}", 50)

    notes(fig, [
        "Kadr (czerwony) z modelu otworkowego, bez zapasu na pochylenie. Na widoku z boku stożek przecina słupki tylko w rzucie:",
        "słupki stoją za krótkimi bandami (x < 0), a tam stożek nad bandami jest węższy niż skrzynia, więc słupki, zastrzały, tablica i LED nie wchodzą w obraz.",
        "Tablica P5 (2 moduły 64×32, 640×160) zawieszona na zewnątrz słupków nad lewą krótką stroną, nad poziomem obiektywu.",
        "Kolejność montażu: nogi do skrzyni → postawić i wypoziomować → bramki stelaża do krótkich band → rama górna → kamera.",
    ])
    ax.set_xlim(-500, sx + W + 300)
    ax.set_ylim(ty - 300, TOP_Z + 250)
    return fig


# ---------------------------------------------------------------- 3D

def cuboid(x0, x1, y0, y1, z0, z1):
    p = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
         (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    f = [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    return [[p[i] for i in face] for face in f]


def iso_page():
    fig = plt.figure(figsize=(11.69, 11.69))
    ax = fig.add_subplot(projection="3d")
    parts = []

    def add(c, color, alpha=1.0):
        parts.append(Poly3DCollection(c, fc=color, ec="k", lw=0.3, alpha=alpha))

    for x0, x1 in LEGS_X:                                   # legs
        for y0, y1 in LEGS_Y:
            add(cuboid(x0, x1, y0, y1, FOOT, LEG_TOP), CLEG)
        add(cuboid(x0 + 10, x0 + 30, LEGS_Y[0][1], LEGS_Y[1][0], RAIL_Z, RAIL_Z + 40), C2040)
    add(cuboid(LEGS_X[0][1] - 10, LEGS_X[1][0] + 10, CY - 10, CY + 10, RAIL_Z, RAIL_Z + 40), C2040)
    for x0, x1 in MASTS_X:                                  # gantry
        for y0, y1 in MASTS_Y:
            add(cuboid(x0, x1, y0, y1, BOX_Z, TOP_Z), C4040)
        add(cuboid(x0 + 10, x0 + 30, MASTS_Y[0][1], MASTS_Y[1][0], BEAM_Z, TOP_Z), C2040)
    for y0, _ in MASTS_Y:
        add(cuboid(0, LONG_L, y0 + 10, y0 + 30, BEAM_Z, TOP_Z), C2040)
        add(cuboid(0, LONG_L, y0 + 10, y0 + 30, BEAM_Z - LED, BEAM_Z), LED_C)
    add(cuboid(CX - 10, CX + 10, PY + 10, W - PY - 10, BEAM_Z, TOP_Z), C2040)
    add(cuboid(CX - 5, CX + 5, CY - 5, CY + 5, CAM_Z + 54, BEAM_Z), "#444")
    add(cuboid(CX - 25, CX + 25, CY - 25, CY + 25, CAM_Z, CAM_Z + 54), CAM_C)
    add(cuboid(0, LONG_L, 0, T, BOX_Z, BOX_TOP), MDF, 0.9)  # box
    add(cuboid(0, LONG_L, W - T, W, BOX_Z, BOX_TOP), MDF, 0.9)
    for x in (0, LONG_L - T):
        add(cuboid(x, x + T, T, W - T, BOX_Z, BOX_TOP), MDF2, 0.9)
    add(cuboid(T, LONG_L - T, T, W - T, FIELD_Z - T, FIELD_Z), FIELD_C)
    for x, front in zip(ROD_X, ROD_OWNER_FRONT):
        y0, y1 = (-HANDLE, W + 30) if front else (-30, W + HANDLE)
        add(cuboid(x - 8, x + 8, y0, y1, FIELD_Z + ROD_Z - 8, FIELD_Z + ROD_Z + 8), "#9aa")
    z0 = BEAM_Z - 20 - DISP_H
    add(cuboid(-40 - DISP_T, -40, (W - DISP_W) / 2, (W + DISP_W) / 2, z0, z0 + DISP_H), DISP_C)
    for p in parts:
        ax.add_collection3d(p)
    for x0, dx in ((0, 1), (LONG_L, -1)):
        for y in (PY, W - PY):
            ax.plot([x0, x0 + dx * BRACE_LEG], [y, y], [BEAM_Z - BRACE_LEG, BEAM_Z], lw=3, color=C2020)
    for x in (-20, LONG_L + 20):
        for y0, dy in ((MASTS_Y[0][1], 1), (MASTS_Y[1][0], -1)):
            ax.plot([x, x], [y0, y0 + dy * BRACE_LEG], [BEAM_Z - BRACE_LEG, BEAM_Z], lw=3, color=C2020)
    hx, hy = CAM_H * HALF_X, CAM_H * HALF_Y
    corners = [(CX - hx, CY - hy), (CX + hx, CY - hy), (CX + hx, CY + hy), (CX - hx, CY + hy)]
    for x, y in corners:
        ax.plot([CX, x], [CY, y], [CAM_Z, FIELD_Z], lw=0.7, ls="-.", color="#c00")
    xs, ys = zip(*(corners + corners[:1]))
    ax.plot(xs, ys, [FIELD_Z] * 5, lw=0.8, ls="-.", color="#c00")

    ax.set_xlim(-100, LONG_L + 100)
    ax.set_ylim(-HANDLE, W + HANDLE)
    ax.set_zlim(0, TOP_Z)
    ax.set_box_aspect((LONG_L + 200, W + 2 * HANDLE, TOP_Z))
    ax.view_init(elev=22, azim=-58)
    ax.set_axis_off()
    fig.suptitle("Złożenie — aksonometria (niebieskoszare: nogi, szare: stelaż, czerwone: stożek kamery)",
                 fontsize=13, y=0.95)
    fig.subplots_adjust(left=0, right=1, bottom=0, top=1)
    return fig


# ---------------------------------------------------------------- details

def details_page():
    fig, (a1, a2, a3) = plt.subplots(1, 3, figsize=(16.54, 11.69))
    fig.suptitle("Detale (mm, poglądowo)", fontsize=14, y=0.93)
    for a in (a1, a2, a3):
        a.set_aspect("equal")
        a.axis("off")

    # A: plan section of the left front corner at z ~ 650 (under the playfield)
    box(a1, 0, 0, 200, T, MDF, lw=1)                                     # long band
    box(a1, 0, T, T, 160, MDF2, lw=1)                                    # short band
    box(a1, LEGS_X[0][0], LEGS_Y[0][0], 40, 40, CLEG, lw=1.2)             # leg
    box(a1, -40, MASTS_Y[0][0], 40, 40, C4040, lw=1.2)                    # mast
    box(a1, T, MASTS_Y[0][0], 5, 40, "#bbb", lw=0.8)                      # backing plate
    for y in (MASTS_Y[0][0] + 10, MASTS_Y[0][0] + 30):                    # mast bolts (both slots)
        a1.plot([-14, T + 12], [y, y], lw=2.2, color="#c00", zorder=4)
        box(a1, -16, y - 5, 8, 10, "#c00", lw=0.3, z=5)
    xm = (LEGS_X[0][0] + LEGS_X[0][1]) / 2
    a1.plot([xm, xm], [-12, T + 14], lw=2.2, color="#06c", zorder=4)     # leg bolt through long band
    box(a1, xm - 5, T + 8, 10, 8, "#06c", lw=0.3, z=5)
    ym = (LEGS_Y[0][0] + LEGS_Y[0][1]) / 2
    a1.plot([-12, T + 14], [ym, ym], lw=2.2, color="#06c", zorder=4)     # leg bolt through short band
    box(a1, T + 8, ym - 5, 8, 10, "#06c", lw=0.3, z=5)
    a1.text(70, 50, "noga 4040\n(w narożniku)", fontsize=8, va="center")
    a1.text(-50, MASTS_Y[0][0] + 20, "słupek\n4040", fontsize=8, ha="right", va="center")
    a1.text(30, MASTS_Y[0][1] + 25, "płytka dociskowa\n40×5 alu", fontsize=8)
    a1.text(100, 9, "banda długa", fontsize=7, ha="center", va="center")
    a1.text(9, 150, "banda krótka", fontsize=7, rotation=90, ha="center", va="center")
    dim(a1, -40, 0, -40, MASTS_Y[0][0], f"{MAST_INSET}", -50, vertical=True)
    a1.text(80, -40, "niebieskie: noga ↔ bandy (M5, łeb płaski od zewnątrz)\n"
            "czerwone: słupek ↔ banda ↔ płytka (M5×45)\nnakrętki młoteczkowe w rowkach profili", fontsize=8,
            ha="center", va="top")
    a1.set_xlim(-140, 220)
    a1.set_ylim(-130, 200)
    a1.set_title(f"A. Narożnik — przekrój poziomy pod boiskiem (z≈{BOX_Z + 70})", fontsize=10)

    # B: vertical section through the mast centre line (y = PY)
    zb, zt = BOX_Z - 60, BOX_TOP + 220
    box(a2, -40, BOX_Z, 40, zt - BOX_Z, C4040, lw=1.2)                    # mast (broken at zt)
    box(a2, 0, BOX_Z, T, BAND_H, MDF2, lw=1)                              # short band
    box(a2, T, FIELD_Z - T, 200, T, FIELD_C, lw=0.8)                       # playfield
    box(a2, T, PLATE[0], 5, PLATE[1] - PLATE[0], "#bbb", lw=0.8)          # backing plate
    hid(a2, LEGS_X[0][0], zb, 40, LEG_TOP - zb)                           # leg behind the section
    a2.text(LEGS_X[0][1] + 6, BOX_Z + 20, "noga (za\nprzekrojem)", fontsize=7, color="grey")
    for z in MAST_BOLTS_Z:
        a2.plot([-14, T + 12], [z, z], lw=2.2, color="#c00", zorder=4)
        box(a2, -16, z - 5, 8, 10, "#c00", lw=0.3, z=5)
    a2.add_patch(Polygon([(T, MAST_TOP_BOLT_Z - 6), (T, MAST_TOP_BOLT_Z + 6), (T - 5, MAST_TOP_BOLT_Z + 2),
                          (T - 5, MAST_TOP_BOLT_Z - 2)], fc="#c00", zorder=5))
    a2.plot([-14, T - 5], [MAST_TOP_BOLT_Z] * 2, lw=2.2, color="#c00", zorder=4)
    box(a2, -16, MAST_TOP_BOLT_Z - 5, 8, 10, "#c00", lw=0.3, z=5)
    a2.plot([-60, 260], [zt, zt], lw=0.6, ls=(0, (8, 3, 2, 3)), color="k")
    for z, t in [(MAST_BOLTS_Z[0], ""), (MAST_BOLTS_Z[1], ""), (MAST_TOP_BOLT_Z, "łeb stożkowy\nwpuszczony")]:
        a2.text(-60, z, f"{z}" + (f"\n{t}" if t else ""), fontsize=7, ha="right", va="center", color="#c00")
    a2.text(T + 30, FIELD_Z + 15, f"boisko {FIELD_Z}", fontsize=7)
    a2.text(T + 12, (PLATE[0] + PLATE[1]) / 2, "płytka\ndociskowa", fontsize=7, va="center")
    a2.text(-20, zt + 10, "słupek ↑", fontsize=7, ha="center", va="bottom")
    a2.set_xlim(-160, 280)
    a2.set_ylim(zb - 40, zt + 60)
    a2.set_title(f"B. Słupek–banda — przekrój pionowy (y = {PY})", fontsize=10)

    # C: camera under the camera beam
    box(a3, -10, 0, 20, 40, C2040, lw=1.2)
    box(a3, -12, -4, 24, 4, "#c00", lw=0.4, z=3)
    box(a3, -4, -18, 8, 18, "#444", lw=0.4)
    a3.add_patch(Circle((0, -24), 10, fc="#444", ec="k", lw=0.5))
    box(a3, -25, -36, 50, 6, "#888", lw=0.4)
    box(a3, -25, -78, 50, 42, CAM_C, lw=0.6)
    box(a3, -8, -90, 16, 12, "#111", lw=0.4)
    a3.annotate("", (-60, -60), (-60, -20), arrowprops=dict(arrowstyle="<->", lw=0.8, color="#06c",
                                                           connectionstyle="arc3,rad=0.5"))
    a3.text(-66, -40, "pochylenie:\ngłowica 1/4\"", fontsize=8, color="#06c", ha="right", va="center")
    a3.text(-16, 12, "1/4\" w płytce\nw rowku", fontsize=8, color="#c00", va="center", ha="right")
    dim(a3, 40, -90, 40, 0, f"{CAM_STACK}", 40, vertical=True)
    a3.text(0, 55, "belka kamery 2040 (przekrój)\nprzesuw w x po belkach długich,\nkamera przesuw w y",
            fontsize=8, ha="center", va="bottom")
    a3.text(0, -115, f"obiektyw {CAM_Z} nad podłogą\n= {CAM_H} nad boiskiem", fontsize=8, ha="center", va="top")
    a3.set_xlim(-150, 150)
    a3.set_ylim(-170, 130)
    a3.set_title("C. Kamera pod belką kamery", fontsize=10)
    return fig


def bom_page():
    fig, ax = plt.subplots(figsize=(16.54, 11.69))
    ax.axis("off")
    fig.suptitle("Lista cięcia profili i łączników", fontsize=14, y=0.95)
    rows = [[g, p, n, f"{l:g}", str(q), f"{l * q / 1000:.2f}", note] for g, p, n, l, q, note in CUT_LIST]
    t = ax.table(cellText=rows, colLabels=["zespół", "profil", "element", "długość [mm]", "szt.", "razem [m]", "uwagi"],
                 loc="upper center", colWidths=[0.07, 0.06, 0.2, 0.09, 0.05, 0.07, 0.46], bbox=[0.0, 0.57, 1, 0.36])
    t.auto_set_font_size(False)
    t.set_fontsize(9)
    for (_, col), c in t.get_celld().items():
        c.set_text_props(ha="left" if col in (2, 6) else "center")
        c.PAD = 0.02
    totals = {}
    for _, p, _, l, q, _ in CUT_LIST:
        totals[p] = totals.get(p, 0) + l * q
    longest = max(l for _, _, _, l, _, _ in CUT_LIST)
    ax.text(0, 0.54, "Razem (bez naddatku na rzaz ~3 mm/cięcie): " +
            ", ".join(f"{p}: {v / 1000:.2f} m" for p, v in sorted(totals.items())) +
            f".  Najdłuższy element: {longest} mm.", fontsize=10, transform=ax.transAxes)
    rows = [[n, str(q), note] for n, q, note in HARDWARE]
    t2 = ax.table(cellText=rows, colLabels=["łącznik / część", "szt.", "gdzie"], loc="lower center",
                  colWidths=[0.40, 0.05, 0.55], bbox=[0.0, 0.0, 1, 0.5])
    t2.auto_set_font_size(False)
    t2.set_fontsize(8.5)
    for (_, col), c in t2.get_celld().items():
        c.set_text_props(ha="center" if col == 1 else "left")
        c.PAD = 0.01
    return fig


def main(out):
    out = Path(out)
    out.mkdir(parents=True, exist_ok=True)
    pages = {"rama-stelaz": gantry_page, "rama-nogi": legs_page, "rama-zlozenie": assembly_page,
             "rama-izometria": iso_page, "rama-detale": details_page, "rama-lista": bom_page}
    with PdfPages(out / "rama.pdf") as pdf:
        for name, make in pages.items():
            fig = make()
            pdf.savefig(fig)
            fig.savefig(out / f"{name}.png", dpi=150)
            plt.close(fig)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "docs/foosball/drawings")
