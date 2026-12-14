"""Assembly drawings of the MDF box: bands, playfield with the vinyl, support battens and screws.

Run: python tools/table/box_drawings.py docs/foosball/drawings
Writes skrzynia.pdf and a PNG per page. All values in mm.

Axes: x along the table (0 = outer face of the left short band), y across (0 = outer face of the front long band,
player L side), z up from the bottom edge of the bands. The box is glued and screwed for good; legs and the camera
gantry bolt on with M8 into threaded inserts so they come off.
"""
import sys
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
matplotlib.rcParams["pdf.fonttype"] = 42
import matplotlib.pyplot as plt
from matplotlib.backends.backend_pdf import PdfPages
from matplotlib.patches import Circle, Polygon, Rectangle

from drawings import BAND_H, FIELD_L, FIELD_TOP, FIELD_W, GOAL_H, GOAL_W, HOLE_D, LONG_L, ROD_X, ROD_Y, T, dim
from frame_drawings import balloon, parts_table

W = FIELD_W + 2 * T          # 736
BAT = 20                     # pine batten 20x20
BAT_TOP = FIELD_TOP - T      # 150: battens carry the playfield underside
LEG = 50                     # wooden leg 50x50 in each corner, under the playfield
VINYL = 3                    # bleed of the print on each side
CONF_Z = [40, 150, 260]      # confirmat screws per corner, from the band bottom
LEG_BOLT_Z = [60, 120]       # M8 into the leg, under the playfield
LEG_C = T + LEG / 2          # leg centre, from the outer faces
LONG_BAT = FIELD_L - 2 * LEG
SHORT_BAT = FIELD_W - 2 * LEG
STIFF_L = FIELD_W - 2 * BAT - 4
STIFF_X = [T + 400, T + 800]
BAT_SCREW_LONG = [T + LEG + 50 + i * 200 for i in range(6)]
BAT_SCREW_SHORT = [T + LEG + 50 + i * 167 for i in range(4)]

MDF, MDF2, FIELD_C, PINE, VINYL_C = "#c9a77c", "#e0c49c", "#d8ead8", "#e8d29a", "#1f6b3a"
LEG_C_COL = "#b48a5a"

PARTS = {
    "B1": ("SKRZYNIA", "boisko", "MDF 18 surowy", f"{FIELD_L}×{FIELD_W}", 1, "zagruntować i przeszlifować przed naklejką"),
    "B2": ("SKRZYNIA", "banda długa", "MDF 18", f"{LONG_L}×{BAND_H}", 2, f"8 otworów Ø{HOLE_D} na {ROD_Y}; zachodzi na B3"),
    "B3": ("SKRZYNIA", "banda krótka", "MDF 18", f"{FIELD_W}×{BAND_H}", 2, f"otwór bramki {GOAL_W}×{GOAL_H} nad boiskiem"),
    "B4": ("SKRZYNIA", "naklejka boiska z ArUco", "folia samoprzylepna", f"{FIELD_L + 2 * VINYL}×{FIELD_W + 2 * VINYL}",
           1, f"spad {VINYL} docięty równo z krawędzią B1"),
    "B5": ("SKRZYNIA", "listwa podporowa długa", "sosna 20×20", LONG_BAT, 2, f"wierzch {BAT_TOP} od dołu bandy, na klej + W2"),
    "B6": ("SKRZYNIA", "listwa podporowa krótka", "sosna 20×20", SHORT_BAT, 2, f"wierzch {BAT_TOP}, pod otworem bramki"),
    "B7": ("SKRZYNIA", "usztywnienie pod boiskiem", "sosna 20×20", STIFF_L, 2,
           f"na klej + W4 do spodu B1, w x = {STIFF_X[0]} i {STIFF_X[1]}"),
    "W1": ("WKRĘTY", "konfirmat 7×50 + klej D3", "stal", "—", 12, "3 na narożnik przez B2 w czoło B3; wiertło stopniowe"),
    "W2": ("WKRĘTY", "wkręt do drewna 4×30", "stal", "—", 20, "B5/B6 do band od środka (W2), na klej"),
    "W3": ("WKRĘTY", "wkręt do drewna 4×30", "stal", "—", 16, "od spodu przez B5/B6 w B1 (10 mm w boisko)"),
    "W4": ("WKRĘTY", "wkręt do drewna 4×30", "stal", "—", 8, "B7 do spodu B1, 4 na listwę"),
    "Z1": ("ROZBIERALNE", "śruba M8×40 łeb płaski + podkładka", "stal", "—", 16, "noga ↔ bandy: 2 przez B2 + 2 przez B3 na nogę"),
    "Z2": ("ROZBIERALNE", "mufa wkręcana M8 (insert do drewna)", "stal/mosiądz", "—", 16, "w boki nogi 50×50, naprzeciw otworów Z1"),
}


def box(ax, x, y, w, h, color, lw=0.8, z=2, alpha=1.0):
    ax.add_patch(Rectangle((x, y), w, h, fc=color, ec="k", lw=lw, zorder=z, alpha=alpha))


def hid(ax, x, y, w, h, color="grey", z=1):
    ax.add_patch(Rectangle((x, y), w, h, fill=False, lw=0.5, ls="--", ec=color, zorder=z))


def hole(ax, x, y, r=5, color="#c00", z=6):
    ax.add_patch(Circle((x, y), r, fc="white", ec=color, lw=0.8, zorder=z))


def sheet(title):
    fig = plt.figure(figsize=(16.54, 11.69))
    ax = fig.add_axes([0.02, 0.25, 0.96, 0.68])
    ax.set_aspect("equal")
    ax.axis("off")
    fig.suptitle(title, fontsize=14, y=0.97)
    return fig, ax


def assembly_page():
    fig, ax = sheet("Skrzynia — złożenie: bandy, listwy, boisko z naklejką (mm)")

    # --- top view without the playfield: battens, stiffeners (dashed, they hang under B1), legs (dashed)
    box(ax, 0, 0, LONG_L, W, "white", lw=0.3, z=0)
    for y in (0, W - T):
        box(ax, 0, y, LONG_L, T, MDF, lw=0.8)
    for x in (0, LONG_L - T):
        box(ax, x, T, T, FIELD_W, MDF2, lw=0.8)
    for y in (T, W - T - BAT):
        box(ax, T + LEG, y, LONG_BAT, BAT, PINE, lw=0.6)
    for x in (T, LONG_L - T - BAT):
        box(ax, x, T + LEG, BAT, SHORT_BAT, PINE, lw=0.6)
    for x in STIFF_X:
        hid(ax, x - BAT / 2, T + BAT + 2, BAT, STIFF_L, color="#8a6d2b")
    for x in (T, LONG_L - T - LEG):
        for y in (T, W - T - LEG):
            hid(ax, x, y, LEG, LEG, color=LEG_C_COL)
    for x in (T / 2, LONG_L - T / 2):                      # confirmats seen from above (through B2 into B3)
        for y in (0, W):
            ax.plot([x, x], [y, y + (50 if y == 0 else -50)], lw=2, color="#c00", zorder=5)
    balloon(ax, "B2", (500, T / 2), (500, -150))
    balloon(ax, "B3", (T / 2, CY := W / 2), (-200, CY))
    balloon(ax, "B5", (700, T + BAT / 2), (700, 190))
    balloon(ax, "B6", (LONG_L - T - BAT / 2, CY + 120), (LONG_L - 200, CY + 120))
    balloon(ax, "B7", (STIFF_X[0], CY), (STIFF_X[0] + 160, CY + 60))
    balloon(ax, "W1", (T / 2, 30), (-200, -120))
    ax.text(T + 6, T + LEG + 8, "noga\n50×50", fontsize=6, color=LEG_C_COL, va="bottom")
    dim(ax, 0, W, LONG_L, W, f"{LONG_L}", 60)
    dim(ax, LONG_L, 0, LONG_L, W, f"{W}", 60, vertical=True)
    dim(ax, T, W - T, T + LEG, W - T, f"{LEG}", -60)
    dim(ax, T + LEG, T + BAT, T + LEG + LONG_BAT, T + BAT, f"{LONG_BAT}", 60)
    ax.text(LONG_L / 2, -250, "RZUT Z GÓRY BEZ BOISKA (dół = gracz L; przerywane: B7 pod boiskiem, miejsca na nogi)",
            ha="center", fontsize=10)

    # --- front view of the long band (outer face), below
    fz = -800
    box(ax, 0, fz, LONG_L, BAND_H, MDF, lw=1.2)
    hid(ax, T, fz + BAT_TOP, FIELD_L, T, color="#555")                              # playfield behind
    hid(ax, T + LEG, fz + BAT_TOP - BAT, LONG_BAT, BAT, color="#8a6d2b")            # batten behind
    for x in ROD_X:
        ax.add_patch(Circle((x, fz + ROD_Y), HOLE_D / 2, fc="white", ec="k", lw=0.8, zorder=4))
    for x in (T / 2, LONG_L - T / 2):
        for z in CONF_Z:
            hole(ax, x, fz + z, 6)
    for x in (LEG_C, LONG_L - LEG_C):
        hid(ax, x - LEG / 2, fz - 60, LEG, BAT_TOP + 60, color=LEG_C_COL)
        for z in LEG_BOLT_Z:
            hole(ax, x, fz + z, 6, color="#06c")
    balloon(ax, "W1", (T / 2, fz + CONF_Z[2]), (-200, fz + BAND_H + 40))
    balloon(ax, "Z1", (LONG_L - LEG_C, fz + LEG_BOLT_Z[0]), (LONG_L + 200, fz - 40))
    dim(ax, 0, fz, 0, fz + BAND_H, f"{BAND_H}", -60, vertical=True)
    dim(ax, LONG_L, fz, LONG_L, fz + BAT_TOP, f"{BAT_TOP}", 50, vertical=True)
    dim(ax, LONG_L, fz, LONG_L, fz + FIELD_TOP, f"{FIELD_TOP}", 110, vertical=True)
    ax.text(LONG_L / 2, fz - 170, f"WIDOK BANDY DŁUGIEJ OD ZEWNĄTRZ  (W1 na z = {', '.join(map(str, CONF_Z))}; "
            f"Z1 na z = {', '.join(map(str, LEG_BOLT_Z))}, {LEG_C:g} od końca)", ha="center", fontsize=10)

    # --- section A-A across the box at a stiffener (x = STIFF_X[0]), to the right of the top view
    sx = LONG_L + 450
    for y in (0, W - T):
        box(ax, sx + y, 0, T, BAND_H, MDF, lw=1)
    for y in (T, W - T - BAT):
        box(ax, sx + y, BAT_TOP - BAT, BAT, BAT, PINE, lw=0.6)
    box(ax, sx + T, BAT_TOP, FIELD_W, T, FIELD_C, lw=0.8)                            # playfield
    box(ax, sx + T, FIELD_TOP, FIELD_W, 3, VINYL_C, lw=0.3, z=3)                     # vinyl (drawn 3 mm thick)
    box(ax, sx + T + BAT + 2, BAT_TOP - BAT, STIFF_L, BAT, PINE, lw=0.6)             # stiffener
    ax.plot([sx - 120, sx + W + 120], [ROD_Y, ROD_Y], lw=2, color="#9aa", zorder=1)
    balloon(ax, "B1", (sx + 250, BAT_TOP + 9), (sx + 250, BAT_TOP - 150))
    balloon(ax, "B4", (sx + 400, FIELD_TOP + 2), (sx + 450, FIELD_TOP + 170))
    balloon(ax, "B7", (sx + 550, BAT_TOP - 10), (sx + 550, BAT_TOP - 150))
    balloon(ax, "B5", (sx + T + 10, BAT_TOP - 10), (sx + 120, -110))
    dim(ax, sx, 0, sx + W, 0, f"{W}", -60)
    ax.text(sx + W / 2, -200, f"PRZEKRÓJ A–A (w poprzek, przy B7, x = {STIFF_X[0]})", ha="center", fontsize=10)

    # --- short band (outer face) under the section
    box(ax, sx, fz, W, BAND_H, MDF2, lw=1.2)
    for y in (0, W - T):
        box(ax, sx + y, fz, T, BAND_H, MDF, lw=0.6)
    box(ax, sx + (W - GOAL_W) / 2, fz + FIELD_TOP, GOAL_W, GOAL_H, "white", lw=0.8, z=3)
    hid(ax, sx + T + LEG, fz + BAT_TOP - BAT, SHORT_BAT, BAT, color="#8a6d2b")
    for y in (LEG_C, W - LEG_C):
        for z in LEG_BOLT_Z:
            hole(ax, sx + y, fz + z, 6, color="#06c")
    hid(ax, sx + (W - 60) / 2, fz, 60, BAND_H, color="#7d858c")
    ax.text(sx + W / 2, fz + 30, "słupek\nstelaża?", fontsize=6, ha="center", color="#7d858c")
    balloon(ax, "Z1", (sx + LEG_C, fz + LEG_BOLT_Z[1]), (sx - 150, fz + 200))
    dim(ax, sx + (W - GOAL_W) / 2, fz + FIELD_TOP + GOAL_H, sx + (W + GOAL_W) / 2, fz + FIELD_TOP + GOAL_H,
        f"bramka {GOAL_W}×{GOAL_H}", 40)
    ax.text(sx + W / 2, fz - 170, "WIDOK BANDY KRÓTKIEJ OD ZEWNĄTRZ", ha="center", fontsize=10)

    parts_table(fig, list(PARTS), rect=(0.03, 0.015, 0.94, 0.22), fontsize=7.5, parts=PARTS)
    ax.set_xlim(-350, sx + W + 250)
    ax.set_ylim(fz - 250, W + 200)
    return fig


def details_page():
    fig = plt.figure(figsize=(16.54, 11.69))
    fig.suptitle("Skrzynia — detale i kolejność montażu (mm, poglądowo)", fontsize=14, y=0.96)
    a1 = fig.add_axes([0.02, 0.42, 0.31, 0.48])
    a2 = fig.add_axes([0.35, 0.42, 0.31, 0.48])
    a3 = fig.add_axes([0.68, 0.42, 0.30, 0.48])
    for a in (a1, a2, a3):
        a.set_aspect("equal")
        a.axis("off")

    # D1: confirmat, plan section of a corner
    box(a1, 0, 0, 160, T, MDF, lw=1.2)                       # long band B2
    box(a1, 0, T, T, 140, MDF2, lw=1.2)                      # short band B3
    a1.add_patch(Polygon([(T / 2 - 6, 0), (T / 2 + 6, 0), (T / 2 + 3.5, 5), (T / 2 - 3.5, 5)], fc="#c00", zorder=5))
    box(a1, T / 2 - 3.5, 5, 7, T - 5, "#c00", lw=0.3, z=5)    # shank in the face (D7)
    box(a1, T / 2 - 2.5, T, 5, 32, "#c00", lw=0.3, z=5)        # thread in the edge (D5)
    for y in range(T + 3, T + 32, 4):
        a1.plot([T / 2 - 3.5, T / 2 + 3.5], [y, y + 2], lw=0.5, color="white", zorder=6)
    a1.annotate("Ø7 w licu B2\n+ faza pod łeb", (T / 2 + 4, 8), (60, -40), fontsize=8,
                arrowprops=dict(arrowstyle="-", lw=0.5))
    a1.annotate("Ø5 w czole B3,\ngłęb. ~55", (T / 2 + 3, T + 25), (60, 70), fontsize=8,
                arrowprops=dict(arrowstyle="-", lw=0.5))
    balloon(a1, "B2", (120, 9), (120, -30))
    balloon(a1, "B3", (9, 120), (-40, 120))
    balloon(a1, "W1", (T / 2, 30), (-40, 40))
    a1.text(80, 130, "klej D3 na czole B3\nprzed skręceniem", fontsize=8)
    a1.set_xlim(-80, 180)
    a1.set_ylim(-80, 180)
    a1.set_title("D1. Narożnik: konfirmat 7×50 (przekrój poziomy)", fontsize=10)

    # D2: section at the long band: batten, playfield, vinyl, screws
    box(a2, 0, 0, T, 260, MDF, lw=1.2)                       # band from its bottom edge (z 0..260 shown)
    z0 = 0
    def zz(z):
        return z - z0
    box(a2, T, zz(BAT_TOP - BAT), BAT, BAT, PINE, lw=0.8)
    box(a2, T, zz(BAT_TOP), 140, T, FIELD_C, lw=0.8)
    box(a2, T, zz(FIELD_TOP), 140, 2, VINYL_C, lw=0.3, z=3)
    box(a2, T + BAT + 2, zz(BAT_TOP - BAT), BAT, BAT, PINE, lw=0.5, alpha=0.4)
    a2.plot([T + BAT, T - 10], [zz(BAT_TOP - 10)] * 2, lw=1.8, color="#06c", zorder=5)       # W2 horizontal
    a2.plot([T + 10, T + 10], [zz(BAT_TOP - BAT), zz(BAT_TOP + 10)], lw=1.8, color="#a0a", zorder=5)  # W3 vertical
    balloon(a2, "W2", (T + 4, zz(BAT_TOP - 10)), (-60, zz(BAT_TOP + 40)))
    balloon(a2, "W3", (T + 10, zz(BAT_TOP - BAT) + 2), (40, zz(BAT_TOP - 90)))
    balloon(a2, "B5", (T + 15, zz(BAT_TOP - 15)), (75, zz(BAT_TOP - 130)))
    balloon(a2, "B7", (T + BAT + 12, zz(BAT_TOP - 10)), (150, zz(BAT_TOP - 40)))
    balloon(a2, "B1", (100, zz(BAT_TOP + 9)), (130, zz(BAT_TOP + 60)))
    balloon(a2, "B4", (70, zz(FIELD_TOP + 1)), (70, zz(FIELD_TOP + 60)))
    dim(a2, 0, 0, 0, zz(BAT_TOP), f"{BAT_TOP} od dołu bandy", -70, vertical=True)
    a2.plot([-60, 0], [0, 0], lw=0.4, color="grey")
    a2.text(T / 2, 2, "", fontsize=6)
    a2.text(160, zz(FIELD_TOP + 4), f"wierzch boiska {FIELD_TOP}", fontsize=7, va="bottom", ha="right")
    a2.text(T + 70, zz(BAT_TOP - BAT) - 50, "W3: 20 w listwie + 10 w boisku,\nzostaje 8 do naklejki", fontsize=7, va="top")
    a2.set_xlim(-120, 180)
    a2.set_ylim(-40, 290)
    a2.set_title("D2. Przy bandzie: listwa, boisko, naklejka (przekrój)", fontsize=10)

    # D3: leg corner, plan section under the playfield, removable bolts
    box(a3, 0, 0, 160, T, MDF, lw=1.2)
    box(a3, 0, T, T, 140, MDF2, lw=1.2)
    box(a3, T, T, LEG, LEG, LEG_C_COL, lw=1.2)
    box(a3, T + LEG, T, 90, BAT, PINE, lw=0.6, alpha=0.5)            # batten B5 stops at the leg
    for (x0, y0, x1, y1) in [(LEG_C, -8, LEG_C, T + 22), (-8, LEG_C, T + 22, LEG_C)]:
        a3.plot([x0, x1], [y0, y1], lw=2.4, color="#06c", zorder=5)
    box(a3, LEG_C - 5, T, 10, 16, "#888", lw=0.4, z=6)               # inserts Z2
    box(a3, T, LEG_C - 5, 16, 10, "#888", lw=0.4, z=6)
    balloon(a3, "Z1", (LEG_C, -6), (LEG_C + 60, -45))
    balloon(a3, "Z2", (T + 8, LEG_C), (110, 110))
    balloon(a3, "B5", (T + LEG + 50, T + 10), (T + LEG + 60, 75))
    a3.text(T + LEG / 2, T + LEG / 2 + 8, "noga\n50×50", fontsize=7, ha="center", va="center")
    a3.set_xlim(-80, 180)
    a3.set_ylim(-80, 180)
    a3.set_title("D3. Noga w narożniku — rozbieralna (przekrój poziomy)", fontsize=10)

    steps = [
        "KOLEJNOŚĆ MONTAŻU",
        "1. Boisko B1: zagruntować (np. podkład akrylowy lub lakier), przeszlifować gradacją 240, odpylić.",
        "2. Naklejka B4 na leżące B1: od środka na zewnątrz rakla, bez wody; spad 3 mm dociąć nożem równo z krawędzią.",
        "3. B7 przykleić i przykręcić W4 do spodu B1 (x = 418 i 818 od zewnątrz skrzyni).",
        f"4. Listwy B5, B6 przykleić i przykręcić W2 do band: wierzch {BAT_TOP} od dolnej krawędzi, {LEG} od narożników wolne na nogi.",
        "5. Na płaskiej podłodze: B2 + B3 wokół B1 (boisko ustawia kąty), nawiercić wiertłem do konfirmatów, klej na czoła, W1.",
        "6. Sprawdzić przekątne skrzyni (równe ±2) i czy drążki przechodzą przez oba rzędy otworów; potem W3 od spodu.",
        "7. Nogi: otwory Ø9 w bandach, mufy Z2 w nogach naprzeciw, Z1. Nogi i stelaż zdejmuje się bez ruszania skrzyni.",
    ]
    fig.text(0.04, 0.39, "\n".join(steps), fontsize=10, va="top", linespacing=1.6)
    fig.text(0.70, 0.39, "\n".join([
        "UWAGI",
        "Skrzynia na stałe: konfirmaty W1 + klej D3.",
        "Nogi rozbieralne: Z1 przez bandy w mufy Z2.",
        "Słupek stelaża — miejsce do ustalenia: nie może",
        "zasłaniać bramki ani skrzynki bramki.",
        "Naklejka B4 ma znaczniki ArUco 38 od krawędzi —",
        "bez klinów w narożnikach (albo kliny ≤ 15).",
    ]), fontsize=9.5, va="top", linespacing=1.6)
    parts_table(fig, ["B1", "B4", "B5", "B7", "W1", "W2", "W3", "Z1", "Z2"], rect=(0.03, 0.02, 0.94, 0.17),
                fontsize=7.5, parts=PARTS)
    return fig


def main(out):
    out = Path(out)
    out.mkdir(parents=True, exist_ok=True)
    pages = {"skrzynia-zlozenie": assembly_page, "skrzynia-detale": details_page}
    with PdfPages(out / "skrzynia.pdf") as pdf:
        for name, make in pages.items():
            fig = make()
            pdf.savefig(fig)
            fig.savefig(out / f"{name}.png", dpi=150)
            plt.close(fig)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "docs/foosball/drawings")
