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
matplotlib.rcParams["pdf.fonttype"] = 42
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

# Parts: symbol -> group, name, material, size (number = cut length in mm), qty, note.
# The same symbol is drawn in a balloon on the sheets and listed in the tables.
PARTS = {
    "N1": ("NOGI", "noga", "4040", LEG_L, 4, f"gwint M8 na dole; góra {LEG_TOP} pod ramą 2020 boiska"),
    "N2": ("NOGI", "poprzeczka dolna krótka", "2040", LEG_RAIL_SHORT, 2, f"między nogami pod krótką bandą, spód {RAIL_Z}"),
    "N3": ("NOGI", "poprzeczka dolna podłużna", "2040", LEG_RAIL_LONG, 1, "środkiem pod boiskiem; z N2 tworzy H"),
    "N4": ("NOGI", "nóżka poziomująca M8", "stopka Ø40–60 z gumą", "—", 4, "w nagwintowany otwór środkowy N1"),
    "S1": ("STELAŻ", "słupek", "4040", MAST_L, 4, f"od dolnej krawędzi bandy ({BOX_Z}) do {TOP_Z}"),
    "S2": ("STELAŻ", "belka górna długa", "2040", LONG_L, 2, "na sztorc, wierzch równo z S1"),
    "S3": ("STELAŻ", "belka górna krótka", "2040", SHORT_IN, 2, "na sztorc, między S1"),
    "S4": ("STELAŻ", "belka kamery", "2040", CAM_BEAM, 1, "w poprzek między S2, przesuw w x"),
    "S5": ("STELAŻ", "zastrzał (skos w narożniku)", "2020", BRACE, 8, f"oba końce cięte 45°, ramię {BRACE_LEG}; S1↔S2 i S1↔S3"),
    "S6": ("STELAŻ", "płytka dociskowa", "płaskownik alu 40×5", 140, 4, "od środka skrzyni pod boiskiem, 4 otwory Ø5,5"),
    "S7": ("STELAŻ", "głowica kulowa 1/4\" z blokadą", "niska ≤30", "—", 1, "pod S4, śruba 1/4\" w płytce w rowku"),
    "S8": ("STELAŻ", "kamera AR0234 w obudowie", "obudowa z druku 3D", "—", 1, f"obiektyw {CAM_Z} nad podłogą"),
    "L1": ("WYPOSAŻENIE", "profil LED z dyfuzorem + taśma", "alu, mleczny dyfuzor", LONG_L, 2, "pod S2, zasilanie DC bez PWM"),
    "T1": ("WYPOSAŻENIE", "tablica wyniku P5", "2 moduły 64×32", "640×160", 1, "na zewnątrz S1 nad krótką stroną"),
    "K1": ("ŁĄCZNIKI", "kątownik 20×40 z wypustem", "alu", "—", 36, "S1–S2, S1–S3, S2–S4, N1–N2, N2–N3, N1–rama boiska"),
    "K2": ("ŁĄCZNIKI", "płytka narożna L 5-otworowa", "stal/alu", "—", 4, "wierzch narożników ramy górnej"),
    "K3": ("ŁĄCZNIKI", "łącznik zastrzału / zawiasowy 20", "alu", "—", 16, "oba końce S5"),
    "K4": ("ŁĄCZNIKI", "śruba M5×10 + nakrętka młoteczkowa M5", "stal", "—", 170, "do K1–K3, z zapasem"),
    "K5": ("ŁĄCZNIKI", "śruba M5×40 łeb płaski + nakr. młoteczkowa", "stal", "—", 16, "N1 ↔ bandy: 2 przez długą + 2 przez krótką"),
    "K6": ("ŁĄCZNIKI", "śruba M5×45 + nakr. młoteczkowa + podkładka", "stal", "—", 16, "S1 ↔ banda krótka ↔ S6, pod boiskiem"),
    "K7": ("ŁĄCZNIKI", "śruba M5×40 łeb stożkowy + nakr. młoteczkowa", "stal", "—", 8, f"S1 ↔ banda nad boiskiem (z = {MAST_TOP_BOLT_Z}), wpuszczona"),
    "K8": ("ŁĄCZNIKI", "zaślepka 4040", "tworzywo", "—", 4, "góra S1"),
}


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
    fig = plt.figure(figsize=(16.54, 11.69))
    ax = fig.add_axes([0.02, 0.27, 0.96, 0.66])
    ax.set_aspect("equal")
    ax.axis("off")
    fig.suptitle(title, fontsize=14, y=0.97)
    return fig, ax


def notes(fig, lines, x=0.60, y=0.29):
    fig.text(x, y, "\n".join(lines), fontsize=8, va="bottom")


def balloon(ax, sym, target, at, size=9):
    """Position balloon: symbol in a circle at `at`, leader line with a dot to `target`."""
    ax.plot(*target, marker="o", ms=2.5, color="k", zorder=20)
    ax.annotate(sym, xy=target, xytext=at, ha="center", va="center", fontsize=size, fontweight="bold", zorder=21,
                bbox=dict(boxstyle="circle,pad=0.25", fc="white", ec="k", lw=0.9),
                arrowprops=dict(arrowstyle="-", lw=0.6, shrinkA=0, shrinkB=0))


def size_text(v):
    return f"L = {v:g}" if isinstance(v, (int, float)) else v


def parts_table(fig, syms, rect=(0.03, 0.015, 0.94, 0.215), fontsize=8, parts=PARTS):
    """Parts list for the symbols drawn on a sheet."""
    tax = fig.add_axes(rect)
    tax.axis("off")
    rows = [[sym, parts[sym][1], parts[sym][2], size_text(parts[sym][3]), str(parts[sym][4]), parts[sym][5]]
            for sym in syms]
    t = tax.table(cellText=rows, colLabels=["poz.", "nazwa", "profil / materiał", "wymiar [mm]", "szt.", "uwagi"],
                  colWidths=[0.04, 0.22, 0.14, 0.09, 0.04, 0.47], bbox=[0, 0, 1, 1])
    t.auto_set_font_size(False)
    t.set_fontsize(fontsize)
    for (row, col), c in t.get_celld().items():
        c.set_text_props(ha="center" if col in (0, 3, 4) else "left", fontweight="bold" if col == 0 or row == 0 else None)
        c.PAD = 0.02
        if row == 0:
            c.set_facecolor("#eee")
    return t


BRACE_MID = (BRACE_LEG / 2 + 6, BEAM_Z - BRACE_LEG / 2 - 6)


# ---------------------------------------------------------------- pages

def gantry_page():
    fig, ax = sheet("Stelaż kamery — dwie bramki z 4040 przy krótkich bandach + rama górna z 2040 (mm)")
    front_view(ax, 0, legs=False, mdf="ghost")
    dim(ax, -40, TOP_Z, LONG_L + 40, TOP_Z, f"{LONG_L + 80}", 90)
    dim(ax, 0, BEAM_Z, LONG_L, BEAM_Z, f"{LONG_L}", -840)
    dim(ax, LONG_L + 40, BOX_Z, LONG_L + 40, TOP_Z, f"{MAST_L}", 90, vertical=True)
    dim(ax, LONG_L + 40, 0, LONG_L + 40, TOP_Z, f"{TOP_Z}", 190, vertical=True)
    zlabel(ax, -150, BOX_Z, f"dół bandy {BOX_Z}")
    zlabel(ax, -150, CAM_Z, f"obiektyw {CAM_Z}")
    balloon(ax, "S1", (-20, 1500), (-300, 1500))
    balloon(ax, "S2", (420, BEAM_Z + 20), (420, TOP_Z + 260))
    balloon(ax, "S5", BRACE_MID, (250, BEAM_Z - 680))
    balloon(ax, "S5", (LONG_L - BRACE_MID[0], BRACE_MID[1]), (LONG_L - 250, BEAM_Z - 680))
    balloon(ax, "S7", (CX - 8, BEAM_Z - 24), (CX - 170, CAM_Z - 430))
    balloon(ax, "S8", (CX + 20, CAM_Z + 30), (CX + 170, CAM_Z - 430))
    balloon(ax, "L1", (850, BEAM_Z - 4), (850, BEAM_Z - 330))
    balloon(ax, "K6", (-20, MAST_BOLTS_Z[1]), (-300, MAST_BOLTS_Z[1] + 60))
    balloon(ax, "K7", (-20, MAST_TOP_BOLT_Z), (-300, MAST_TOP_BOLT_Z + 160))
    balloon(ax, "K8", (LONG_L + 20, TOP_Z), (LONG_L + 120, TOP_Z + 260))
    ax.text(LONG_L / 2, -170, "WIDOK OD GRACZA L (strona długa)", ha="center", fontsize=10)

    sx = LONG_L + 650
    side_view(ax, sx, legs=False, mdf="ghost")
    dim(ax, sx + MASTS_Y[0][0], TOP_Z, sx + MASTS_Y[1][1], TOP_Z, f"{MASTS_Y[1][1] - MASTS_Y[0][0]}", 90)
    dim(ax, sx + MASTS_Y[0][1], BEAM_Z, sx + MASTS_Y[1][0], BEAM_Z, f"{SHORT_IN}", -840)
    ax.plot([sx, sx], [BOX_Z - 200, BOX_Z], lw=0.4, color="grey", ls=":")
    ax.annotate("", (sx, BOX_Z - 150), (sx + MAST_INSET, BOX_Z - 150), arrowprops=dict(arrowstyle="<->", lw=0.6))
    ax.text(sx - 20, BOX_Z - 150, f"{MAST_INSET} od lica\nbandy długiej", fontsize=7, ha="right", va="center")
    balloon(ax, "S3", (sx + CY + 120, BEAM_Z + 20), (sx + CY + 120, TOP_Z + 260))
    balloon(ax, "S1", (sx + MASTS_Y[1][0] + 20, 1500), (sx + W + 200, 1500))
    balloon(ax, "S5", (sx + MASTS_Y[0][1] + BRACE_MID[0], BRACE_MID[1]), (sx + MASTS_Y[0][1] + 150, BEAM_Z - 680))
    ax.text(sx + W / 2, -170, "WIDOK OD KRÓTKIEJ STRONY", ha="center", fontsize=10)

    ty = -1300
    top_view(ax, ty, legs=False, mdf="ghost")
    dim(ax, 0, ty + W, CX, ty + W, f"{CX:.0f}", 60)
    dim(ax, LONG_L + 40, ty + PY + 10, LONG_L + 40, ty + W - PY - 10, f"{CAM_BEAM}", 80, vertical=True)
    dim(ax, LONG_L + 40, ty, LONG_L + 40, ty + PY, f"{PY}", 200, vertical=True)
    balloon(ax, "S4", (CX, ty + 200), (CX + 220, ty + 260))
    balloon(ax, "S2", (250, ty + PY), (250, ty + 260))
    balloon(ax, "S3", (-20, ty + CY), (-280, ty + CY))
    balloon(ax, "S1", (-20, ty + PY), (-280, ty + PY - 120))
    balloon(ax, "K2", (LONG_L + 20, ty + W - PY), (LONG_L + 330, ty + W + 80))
    ax.text(LONG_L / 2, ty - 120, "RZUT Z GÓRY (dół = gracz L)", ha="center", fontsize=10)

    notes(fig, [
        "Stelaż to osobny zespół, skrzynia (przerywana) tylko dla odniesienia.",
        f"S1 stoi na licu bandy krótkiej od jej dolnej krawędzi ({BOX_Z}).",
        "Pod boiskiem: K6 przez bandę i S6 od środka skrzyni (detal B).",
        f"Nad boiskiem: K7 z łbem wpuszczonym w MDF (z = {MAST_TOP_BOLT_Z}).",
        "S5 = skośne kawałki 2020 w 8 górnych narożnikach (S1↔S2, S1↔S3).",
        f"S4 przesuwa się w x po S2, kamera po S4 w y; S7 — pochylenie.",
        f"Obiektyw {CAM_Z} = {CAM_H} nad boiskiem (boisko {FIELD_Z}, do potwierdzenia).",
        "Łączniki K1, K3, K4 w narożnikach — pełna lista na ostatniej stronie.",
    ], x=0.64)
    parts_table(fig, ["S1", "S2", "S3", "S4", "S5", "S6", "S7", "S8", "L1", "K2", "K6", "K7", "K8"], fontsize=7.5)
    ax.set_xlim(-500, sx + W + 350)
    ax.set_ylim(ty - 200, TOP_Z + 350)
    return fig


def legs_page():
    fig, ax = sheet("Nogi — 4 × 4040 w narożnikach skrzyni + rama H z 2040 (mm)")
    front_view(ax, 0, gantry=False, mdf="ghost")
    dim(ax, LEGS_X[0][0], 0, LEGS_X[1][1], 0, f"{LEGS_X[1][1] - LEGS_X[0][0]} (zewn. nóg)", -120)
    dim(ax, LONG_L, FOOT, LONG_L, LEG_TOP, f"{LEG_L}", 90, vertical=True)
    dim(ax, LONG_L, 0, LONG_L, LEG_TOP, f"{LEG_TOP}", 170, vertical=True)
    dim(ax, LONG_L, 0, LONG_L, RAIL_Z, f"{RAIL_Z}", 30, vertical=True)
    dim(ax, LEGS_X[0][1] - 10, RAIL_Z + 40, LEGS_X[1][0] + 10, RAIL_Z + 40, f"{LEG_RAIL_LONG}", 60)
    zlabel(ax, -100, FIELD_Z, f"boisko {FIELD_Z}")
    zlabel(ax, -100, BOX_Z, f"dół bandy {BOX_Z}")
    balloon(ax, "N1", (38, 380), (-260, 380))
    balloon(ax, "N3", (700, RAIL_Z + 20), (700, RAIL_Z + 330))
    balloon(ax, "K5", (38, LEG_BOLTS_Z[1]), (-330, LEG_BOLTS_Z[1] + 200))
    balloon(ax, "K1", (LEGS_X[1][0] - 2, RAIL_Z + 20), (LEGS_X[1][0] - 200, RAIL_Z + 330))
    ax.text(LONG_L / 2, -260, "WIDOK OD GRACZA L", ha="center", fontsize=10)

    sx = LONG_L + 650
    side_view(ax, sx, gantry=False, mdf="ghost")
    dim(ax, sx + LEGS_Y[0][1], RAIL_Z + 40, sx + LEGS_Y[1][0], RAIL_Z + 40, f"{LEG_RAIL_SHORT}", 60)
    dim(ax, sx, BOX_Z + BAND_H, sx + W, BOX_Z + BAND_H, f"{W}", 40)
    balloon(ax, "N2", (sx + 200, RAIL_Z + 20), (sx + 200, RAIL_Z + 330))
    balloon(ax, "N1", (sx + LEGS_Y[1][0] + 20, 380), (sx + W + 200, 380))
    balloon(ax, "N4", (sx + LEGS_Y[0][0] + 20, 12), (sx - 200, 160))
    ax.text(sx + W / 2, -260, "WIDOK OD KRÓTKIEJ STRONY", ha="center", fontsize=10)

    ty = -1100
    top_view(ax, ty, gantry=False, mdf="ghost")
    dim(ax, 0, ty + W, T, ty + W, f"{T}", 60)
    balloon(ax, "N1", (38, ty + 38), (-250, ty - 80))
    balloon(ax, "N2", (LONG_L - 38, ty + 200), (LONG_L + 250, ty + 200))
    balloon(ax, "N3", (CX, ty + CY), (CX + 150, ty + CY + 200))
    ax.text(LONG_L / 2, ty - 120, "RZUT Z GÓRY (bez boiska)", ha="center", fontsize=10)

    notes(fig, [
        f"N1 wchodzi od dołu w narożnik skrzyni (wewnątrz band), góra na {LEG_TOP}",
        "— tuż pod ramą 2020 boiska, z którą łączy ją K1.",
        f"K5: 2 śruby przez bandę długą + 2 przez krótką na nogę (z = {', '.join(map(str, LEG_BOLTS_Z))}).",
        "Narożniki pod boiskiem muszą być wolne od skrzynek bramek i elektroniki.",
        "Brak poprzeczek po stronach graczy (miejsce na nogi).",
    ], x=0.62)
    parts_table(fig, ["N1", "N2", "N3", "N4", "K1", "K5"], rect=(0.03, 0.04, 0.94, 0.15), fontsize=8.5)
    ax.set_xlim(-500, sx + W + 350)
    ax.set_ylim(ty - 250, BOX_TOP + 250)
    return fig


def assembly_page():
    fig, ax = sheet("Złożenie: nogi + skrzynia + stelaż kamery + światło + tablica (mm)")
    front_view(ax, 0)
    box(ax, -40 - DISP_T, BEAM_Z - 20 - DISP_H, DISP_T, DISP_H, DISP_C, z=6)
    for sgn in (-1, 1):
        ax.plot([CX, CX + sgn * CAM_H * HALF_X], [CAM_Z, FIELD_Z], lw=0.7, ls="-.", color="#c00", zorder=5)
    ax.text(CX + 30, (CAM_Z + FIELD_Z) / 2, f"kadr {2 * CAM_H * HALF_X:.0f}\n(HFOV 51°)", fontsize=7, color="#c00")
    zlabel(ax, -150, FIELD_Z, f"boisko {FIELD_Z}")
    zlabel(ax, -150, BOX_Z, f"dół bandy {BOX_Z}")
    zlabel(ax, -150, BOX_TOP, f"góra band {BOX_TOP}")
    zlabel(ax, -150, CAM_Z, f"obiektyw {CAM_Z}")
    zlabel(ax, LONG_L + 230, TOP_Z, f"{TOP_Z}", left=False)
    dim(ax, LONG_L + 40, FIELD_Z, LONG_L + 40, CAM_Z, f"h = {CAM_H}", 120, vertical=True)
    balloon(ax, "S1", (-20, 1500), (-300, 1500))
    balloon(ax, "S2", (420, BEAM_Z + 20), (420, TOP_Z + 230))
    balloon(ax, "S5", BRACE_MID, (250, BEAM_Z - 680))
    balloon(ax, "S8", (CX + 20, CAM_Z + 30), (CX + 170, CAM_Z - 430))
    balloon(ax, "L1", (850, BEAM_Z - 4), (850, BEAM_Z - 330))
    balloon(ax, "T1", (-48, BEAM_Z - 100), (-300, BEAM_Z + 100))
    balloon(ax, "N1", (38, 380), (-300, 380))
    balloon(ax, "N3", (700, RAIL_Z + 20), (700, RAIL_Z + 300))
    ax.text(LONG_L / 2, -230, "WIDOK OD GRACZA L",
            ha="center", fontsize=10)

    sx = LONG_L + 650
    side_view(ax, sx, display=True)
    for sgn in (-1, 1):
        ax.plot([sx + CY, sx + CY + sgn * CAM_H * HALF_Y], [CAM_Z, FIELD_Z], lw=0.7, ls="-.", color="#c00",
                zorder=5)
    ax.text(sx + CY, FIELD_Z + 300, f"kadr {2 * CAM_H * HALF_Y:.0f}\n(VFOV 33°)", fontsize=7, color="#c00",
            ha="center", zorder=6)
    balloon(ax, "S3", (sx + CY + 150, BEAM_Z + 20), (sx + CY + 150, TOP_Z + 230))
    balloon(ax, "N2", (sx + 200, RAIL_Z + 20), (sx + 200, RAIL_Z + 300))
    balloon(ax, "T1", (sx + W - 100, BEAM_Z - 100), (sx + W + 200, BEAM_Z - 100))
    ax.text(sx + W / 2, -170, "WIDOK OD KRÓTKIEJ STRONY", ha="center", fontsize=10)

    ty = -1350
    top_view(ax, ty, display=True)
    balloon(ax, "S4", (CX, ty + 200), (CX + 230, ty - 60))
    ax.text(LONG_L / 2, ty - HANDLE - 110, "RZUT Z GÓRY (czerwony prostokąt = kadr, przerywane = nogi N1)",
            ha="center", fontsize=10)
    dim(ax, -40 - DISP_T, ty + W + HANDLE, LONG_L + 40, ty + W + HANDLE, f"{LONG_L + 80 + DISP_T}", 50)

    notes(fig, [
        "Kadr (czerwony) z modelu otworkowego, bez zapasu na pochylenie.",
        "Na widoku z boku stożek przecina S1 tylko w rzucie: S1 stoi za krótką",
        "bandą (x < 0), gdzie stożek jest węższy niż skrzynia — S1, S5, T1 i L1",
        "nie wchodzą w obraz.",
        "Śruby: niebieskie K5 noga–skrzynia, czerwone K6/K7 słupek–skrzynia.",
        "Montaż: N do skrzyni → postawić, wypoziomować N4 → bramki S1+S3",
        "do krótkich band → S2, S5, S4 → kamera S7+S8.",
    ], x=0.62)
    parts_table(fig, ["N1", "N2", "N3", "S1", "S2", "S3", "S4", "S5", "S8", "L1", "T1"], fontsize=7.5)
    ax.set_xlim(-500, sx + W + 350)
    ax.set_ylim(ty - 300, TOP_Z + 300)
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
    balloon(a1, "N1", (38, 45), (110, 70))
    balloon(a1, "S1", (-30, MASTS_Y[0][0] + 20), (-100, MASTS_Y[0][0] + 60))
    balloon(a1, "S6", (T + 3, MASTS_Y[0][1] - 5), (70, MASTS_Y[0][1] + 40))
    balloon(a1, "K6", (8, MASTS_Y[0][0] + 30), (-60, MASTS_Y[0][1] + 70))
    balloon(a1, "K5", (xm, -6), (100, -40))
    a1.text(100, 9, "banda długa", fontsize=7, ha="center", va="center")
    a1.text(9, 150, "banda krótka", fontsize=7, rotation=90, ha="center", va="center")
    dim(a1, -40, 0, -40, MASTS_Y[0][0], f"{MAST_INSET}", -50, vertical=True)
    a1.text(60, -75, "nakrętki młoteczkowe w rowkach profili", fontsize=8, ha="center", va="top")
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
    a2.text(LEGS_X[0][1] + 6, BOX_Z + 20, "N1 (za\nprzekrojem)", fontsize=7, color="grey")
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
    balloon(a2, "S6", (T + 3, (PLATE[0] + PLATE[1]) / 2), (120, (PLATE[0] + PLATE[1]) / 2))
    balloon(a2, "S1", (-20, BOX_TOP + 120), (-110, BOX_TOP + 160))
    balloon(a2, "K6", (T + 8, MAST_BOLTS_Z[0]), (110, BOX_Z - 30))
    balloon(a2, "K7", (T - 2, MAST_TOP_BOLT_Z), (110, MAST_TOP_BOLT_Z + 40))
    a2.text(-20, zt + 10, "S1 ↑", fontsize=7, ha="center", va="bottom")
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
    a3.text(0, 55, "S4 w przekroju: przesuw w x po S2,\nkamera przesuw w y po S4",
            fontsize=8, ha="center", va="bottom")
    balloon(a3, "S4", (8, 20), (85, 20))
    balloon(a3, "S7", (6, -24), (90, -10))
    balloon(a3, "S8", (20, -60), (100, -70))
    a3.text(0, -115, f"obiektyw {CAM_Z} nad podłogą\n= {CAM_H} nad boiskiem", fontsize=8, ha="center", va="top")
    a3.set_xlim(-150, 150)
    a3.set_ylim(-170, 130)
    a3.set_title("C. Kamera pod belką kamery S4", fontsize=10)
    for a in (a1, a2, a3):
        a.set_position([a.get_position().x0, 0.3, a.get_position().width, 0.6])
    parts_table(fig, ["N1", "S1", "S4", "S6", "S7", "S8", "K5", "K6", "K7"], rect=(0.03, 0.04, 0.94, 0.2))
    return fig


def bom_page():
    fig = plt.figure(figsize=(16.54, 11.69))
    fig.suptitle("Spis elementów — symbole jak na rysunkach", fontsize=14, y=0.96)
    syms = list(PARTS)
    t = parts_table(fig, syms, rect=(0.03, 0.12, 0.94, 0.80), fontsize=8.5)
    totals = {}
    for g, _, mat, size, qty, _ in PARTS.values():
        if mat in ("4040", "2040", "2020"):
            totals[mat] = totals.get(mat, 0) + size * qty
    longest = max(v[3] for v in PARTS.values() if v[2] in ("4040", "2040", "2020"))
    fig.text(0.03, 0.08, "Grupy: N — nogi, S — stelaż kamery, L/T — wyposażenie, K — łączniki.", fontsize=10)
    fig.text(0.03, 0.055, "Profile razem (bez naddatku na rzaz ~3 mm/cięcie): " +
             ", ".join(f"{p}: {v / 1000:.2f} m" for p, v in sorted(totals.items())) +
             f".  Najdłuższy element: {longest} mm.", fontsize=10)
    fig.text(0.03, 0.03, "Śruby M5, bo rowek 6 mm (V-slot) bierze nakrętki młoteczkowe najwyżej M5. "
             "Przy profilach typu B z rowkiem 8 → M8 (do decyzji).", fontsize=10)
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
