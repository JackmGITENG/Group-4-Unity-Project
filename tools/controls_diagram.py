"""
EOSAT1 controller diagram (Info > Controls in the VR menu), English and French.

Run from the project folder:   python tools/controls_diagram.py      (needs Pillow: pip install pillow)
It writes Assets/Resources/EOSAT1 Controls EN.bytes and FR.bytes (PNG files kept as raw bytes so Unity does
not compress the text), plus controls_en.png / controls_fr.png next to this script for a quick look.
To change a label, edit TEXT below and run it again. Fonts: Inter if installed, otherwise Segoe UI (Windows).
"""
import math, os, shutil
from PIL import Image, ImageDraw, ImageFont

S = 2
W, H = 2200, 1200
K = 0.78                    # controller drawing scale
FONTS = {
    "Regular":  ["/usr/share/fonts/opentype/inter/Inter-Regular.otf", "Inter-Regular.otf", "segoeui.ttf"],
    "SemiBold": ["/usr/share/fonts/opentype/inter/Inter-SemiBold.otf", "Inter-SemiBold.otf", "seguisb.ttf"],
    "Bold":     ["/usr/share/fonts/opentype/inter/Inter-Bold.otf", "Inter-Bold.otf", "segoeuib.ttf"],
}
def font(w, size):
    for f in FONTS[w]:
        try: return ImageFont.truetype(f, int(size * S))
        except OSError: pass
    raise SystemExit("No font found for " + w + ": install Inter or edit FONTS")

BG=(9,13,19,255); BODY=(214,220,227,255); FACE=(232,236,240,255); EDGE=(120,132,146,255)
DARK=(70,80,92,255); STICK=(150,160,172,255); CAP=(196,204,212,255); ACCENT=(64,217,242,255)
WHITE=(236,240,244,255); DIM=(160,172,186,255); FAINT=(110,122,136,255)

TF, DF, LH, TH = 42, 33, 41, 52      # title / description font sizes, description line height, title height

TEXT = {
 "en": {
  "left_title": "LEFT HAND", "left_sub": "move around",
  "right_title": "RIGHT HAND", "right_sub": "menu & pointer",
  "footer": "Sticks and grips work the same with the menu open or closed.   Press B to go back.",
  "L": [
   ("trigger", "Trigger (hold)", ["+ stick up / down: over / under"]),
   ("Y",       "Y", ["open / close menu"]),
   ("stick",   "Thumbstick", ["left / right: round the spacecraft", "up / down: closer / further", "press: open / close menu"]),
   ("menu",    "Menu button", ["open / close menu"]),
   ("X",       "X", ["hide / show arrows and axes"]),
   ("grip",    "Grip", ["previous view"]),
  ],
  "R": [
   ("trigger", "Trigger", ["press what the laser points at", "hold on the timeline to scrub"]),
   ("B",       "B", ["menu: back / close", "otherwise: back to live"]),
   ("stick",   "Thumbstick", ["move the menu highlight", "press: reset view"]),
   ("meta",    "Meta button", ["Quest system menu", "hold: Quest recentre"]),
   ("A",       "A", ["menu: press the highlight", "otherwise: pause / play"]),
   ("grip",    "Grip", ["next view"]),
  ],
 },
 "fr": {
  "left_title": "MAIN GAUCHE", "left_sub": "se déplacer",
  "right_title": "MAIN DROITE", "right_sub": "menu et pointeur",
  "footer": "Manches et gâchettes latérales : pareil menu ouvert ou fermé.   B pour revenir.",
  "L": [
   ("trigger", "Gâchette (maintenue)", ["+ manche haut/bas : dessus/dessous"]),
   ("Y",       "Y", ["ouvrir / fermer le menu"]),
   ("stick",   "Manche", ["gauche / droite : tourner autour", "haut / bas : plus près / plus loin", "appui : ouvrir / fermer le menu"]),
   ("menu",    "Bouton Menu", ["ouvrir / fermer le menu"]),
   ("X",       "X", ["masquer / afficher flèches et axes"]),
   ("grip",    "Gâchette latérale", ["vue précédente"]),
  ],
  "R": [
   ("trigger", "Gâchette", ["appuie sur ce que vise le laser", "maintenue sur la barre : défiler"]),
   ("B",       "B", ["menu : retour / fermer", "sinon : retour au direct"]),
   ("stick",   "Manche", ["déplace la sélection du menu", "appui : réinitialiser la vue"]),
   ("meta",    "Bouton Meta", ["menu système Quest", "maintenir : recentrer (Quest)"]),
   ("A",       "A", ["menu : appuyer sur la sélection", "sinon : pause / lecture"]),
   ("grip",    "Gâchette latérale", ["vue suivante"]),
  ],
 },
}

def P(x, y): return (x * S, y * S)
def circle(d, c, r, fill=None, outline=None, width=0):
    d.ellipse([(c[0]-r)*S, (c[1]-r)*S, (c[0]+r)*S, (c[1]+r)*S], fill=fill, outline=outline, width=int(width*S))
def capsule(d, a, b, r, fill, outline=None, width=0):
    ax, ay = a; bx, by = b
    dx, dy = bx-ax, by-ay; L = math.hypot(dx, dy)
    def poly(rr):
        nx, ny = -dy/L*rr, dx/L*rr
        return [P(ax+nx, ay+ny), P(bx+nx, by+ny), P(bx-nx, by-ny), P(ax-nx, ay-ny)]
    if outline:
        circle(d, a, r+width, fill=outline); circle(d, b, r+width, fill=outline); d.polygon(poly(r+width), fill=outline)
    circle(d, a, r, fill=fill); circle(d, b, r, fill=fill); d.polygon(poly(r), fill=fill)

def controller(d, cx, cy, side):
    s, k = side, K
    def at(dx, dy): return (cx + s*dx*k, cy + dy*k)
    rx, ry = at(55, -55)
    d.ellipse([(rx-205*k)*S, (ry-165*k)*S, (rx+205*k)*S, (ry+165*k)*S], outline=EDGE, width=int(44*k*S))
    d.ellipse([(rx-203*k)*S, (ry-163*k)*S, (rx+203*k)*S, (ry+163*k)*S], outline=BODY, width=int(38*k*S))
    capsule(d, at(-25, -150), at(-55, -175), 26*k, DARK)
    capsule(d, at(-20, 40), at(-75, 330), 78*k, BODY, EDGE, 3)
    capsule(d, at(-95, 150), at(-120, 235), 24*k, DARK)
    circle(d, (cx, cy), 158*k, fill=BODY, outline=EDGE, width=3)
    circle(d, (cx, cy), 134*k, fill=FACE)
    st = at(48, -32)
    circle(d, st, 56*k, fill=STICK, outline=EDGE, width=2)
    circle(d, st, 36*k, fill=CAP, outline=EDGE, width=2)
    upper, lower, small = at(-62, -10), at(-30, 70), at(58, 72)
    for c in (upper, lower): circle(d, c, 31*k, fill=WHITE, outline=EDGE, width=2)
    circle(d, small, 21*k, fill=WHITE, outline=EDGE, width=2)
    lf = font("SemiBold", 28*k)
    pts = {"stick": st, "trigger": at(-48, -170), "grip": at(-112, 200)}
    if side < 0:
        pts.update({"Y": upper, "X": lower, "menu": small})
        d.text(P(*upper), "Y", font=lf, fill=DARK, anchor="mm"); d.text(P(*lower), "X", font=lf, fill=DARK, anchor="mm")
        for j in (-6, 0, 6): d.line([P(small[0]-8, small[1]+j), P(small[0]+8, small[1]+j)], fill=DARK, width=3*S)
    else:
        pts.update({"B": upper, "A": lower, "meta": small})
        d.text(P(*upper), "B", font=lf, fill=DARK, anchor="mm"); d.text(P(*lower), "A", font=lf, fill=DARK, anchor="mm")
        d.ellipse([P(small[0]-9, small[1]-5), P(small[0]+9, small[1]+5)], outline=DARK, width=3*S)
    for key, c in list(pts.items()):
        if key in ("Y", "B"): pts[key] = (c[0], c[1] - 31*k); continue
        r = (36 if key == "stick" else 21 if key in ("menu", "meta") else 31 if key in ("X", "A") else 0) * k
        pts[key] = (c[0] + side*r, c[1])
    return pts

def labels(d, items, pts, side, elbow):
    tf, df = font("SemiBold", TF), font("Regular", DF)
    heights = [TH + LH*len(lines) for _, _, lines in items]
    top, bottom = 175, 1085
    gap = (bottom - top - sum(heights)) / (len(items) - 1)
    y = top
    for (key, title, lines), h in zip(items, heights):
        tx = 50 if side < 0 else W - 50
        anchor = "la" if side < 0 else "ra"
        d.text(P(tx, y), title, font=tf, fill=WHITE, anchor=anchor)
        for j, ln in enumerate(lines):
            d.text(P(tx, y + TH + j*LH), ln, font=df, fill=DIM, anchor=anchor)
        tw = d.textlength(title, font=tf) / S
        sx = tx + (tw + 18 if side < 0 else -(tw + 18))
        ly = y + 26
        t = pts[key]
        route = [P(sx, ly), P(elbow, ly)]
        if key in ("Y", "B"): route.append(P(t[0], t[1] - 60))
        route.append(P(*t))
        d.line(route, fill=ACCENT, width=3*S, joint="curve")
        circle(d, t, 9, fill=ACCENT); circle(d, t, 4, fill=BG)
        y += h + gap

def widest(items):
    tf, df = font("SemiBold", TF), font("Regular", DF)
    img = Image.new("RGBA", (10, 10)); d = ImageDraw.Draw(img)
    return max(max([d.textlength(t, font=tf)] + [d.textlength(l, font=df) for l in ls]) for _, t, ls in items) / S

def make(lang, out):
    t = TEXT[lang]
    img = Image.new("RGBA", (W*S, H*S), BG); d = ImageDraw.Draw(img)
    wl, wr = widest(t["L"]), widest(t["R"])
    el, er = 50 + wl + 40, W - 50 - wr - 40          # elbow columns just past the longest text
    cy = 600
    lc = (el + 230, cy); rc = (er - 230, cy)
    lp = controller(d, *lc, -1); rp = controller(d, *rc, +1)
    hf, sf = font("Bold", 46), font("Regular", 34)
    for (cx, _), ti, su in ((lc, t["left_title"], t["left_sub"]), (rc, t["right_title"], t["right_sub"])):
        d.text(P(cx, 40), ti, font=hf, fill=ACCENT, anchor="ma"); d.text(P(cx, 98), su, font=sf, fill=DIM, anchor="ma")
    labels(d, t["L"], lp, -1, el); labels(d, t["R"], rp, +1, er)
    d.text(P(W/2, H - 58), t["footer"], font=font("Regular", 30), fill=FAINT, anchor="ma")
    img.resize((W, H), Image.LANCZOS).save(out)
    print(lang, "label columns", round(wl), round(wr), "controller centres", lc[0], rc[0])

if __name__ == "__main__":
    here = os.path.dirname(os.path.abspath(__file__))
    res = os.path.join(here, "..", "Assets", "Resources")
    for lang in ("en", "fr"):
        png = os.path.join(here, "controls_" + lang + ".png")
        make(lang, png)
        if os.path.isdir(res):
            shutil.copyfile(png, os.path.join(res, "EOSAT1 Controls " + lang.upper() + ".bytes"))
