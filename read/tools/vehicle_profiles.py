"""Side profiles of the traffic vehicles (bodies, glasshouses, wheels) as in VehicleModels.cs, drawn into one
PNG to check their shapes without Unity (front to the right). The numbers are copied from VehicleModels.cs:
change both together.  usage: python vehicle_profiles.py [out.png]"""
import math
from PIL import Image, ImageDraw
def bottom(pts, z0, z1, y, R, axles, clearance=0.06):
    ra = R + clearance; yc = R - 0.03
    pts.append((z0, y))
    for a in axles:
        phi0 = 0 if yc >= y else math.asin(min(1, max(0, (y - yc) / ra)))
        if yc > y + 0.005: pts.append((a - ra, y))
        for i in range(11):
            phi = (math.pi - phi0) + (phi0 - (math.pi - phi0)) * i / 10
            pts.append((a + ra * math.cos(phi), yc + ra * math.sin(phi)))
        if yc > y + 0.005: pts.append((a + ra, y))
    pts.append((z1, y))
def area(p):
    return 0.5 * sum(p[i][0] * p[(i+1)%len(p)][1] - p[(i+1)%len(p)][0] * p[i][1] for i in range(len(p)))
def sedan(taxi=False):
    b = [(-2.30, 0.37)]; bottom(b, -2.08, 2.08, 0.30, 0.32, [-1.42, 1.42])
    b += [(2.30,0.37),(2.37,0.50),(2.37,0.64),(2.30,0.76),(2.02,0.83),(1.45,0.89),(0.98,0.94),(-1.28,0.97),(-1.55,0.99),(-2.12,1.00),(-2.31,0.94),(-2.37,0.80),(-2.37,0.50)]
    g = [(-1.42,0.93),(0.98,0.91),(0.38,1.47),(-0.88,1.49),(-1.06,1.45)] if taxi else [(-1.48,0.93),(1.02,0.90),(0.22,1.39),(-0.12,1.44),(-0.62,1.43),(-0.92,1.37)]
    return b, g, [(-1.42, 0.32), (1.42, 0.32)]
def suv():
    b = [(-2.36, 0.45)]; bottom(b, -2.12, 2.12, 0.40, 0.36, [-1.45, 1.45])
    b += [(2.36,0.45),(2.43,0.58),(2.43,0.80),(2.35,0.96),(1.92,1.03),(1.30,1.08),(1.04,1.11),(-2.22,1.15),(-2.37,1.10),(-2.43,0.95),(-2.43,0.58)]
    g = [(-2.30,1.10),(1.08,1.07),(0.36,1.66),(-0.60,1.72),(-1.90,1.71),(-2.22,1.66)]
    return b, g, [(-1.45, 0.36), (1.45, 0.36)]
def van():
    b = [(-2.48, 0.41)]; bottom(b, -2.25, 2.25, 0.36, 0.33, [-1.65, 1.65])
    b += [(2.48,0.41),(2.53,0.62),(2.49,0.86),(2.32,0.98),(2.07,1.03),(-2.42,1.07),(-2.53,1.02),(-2.53,0.50)]
    g = [(-2.50,1.04),(2.10,1.01),(1.50,1.92),(0.90,2.02),(-2.32,2.03),(-2.50,1.95)]
    return b, g, [(-1.65, 0.33), (1.65, 0.33)]
def bus(L, H, R, axles, sill, rake, roofR):
    h = L/2; b = [(-h+0.03, sill+0.05)]; bottom(b, -h+0.3, h-0.3, sill, R, axles, 0.07)
    b += [(h-0.03, sill+0.05),(h, sill+0.25),(h, 2.0),(h-rake, H-0.30),(h-rake-0.18, H-0.04),(h-rake-0.45, H),(-h+0.30, H),(-h+0.03, H-0.20),(-h, H-0.45),(-h, sill+0.25)]
    return b, None, [(a, R) for a in axles]
shapes = {"sedan": sedan(), "taxi": sedan(True), "suv": suv(), "van": van(),
          "minibus": bus(7.0, 2.64, 0.40, [-2.35, 2.35], 0.42, 0.22, 0.22),
          "decker": bus(12, 4.4, 0.5, [-2.55, 3.45], 0.36, 0.10, 0.24),
          "bus": bus(12, 3.2, 0.5, [-2.75, 3.25], 0.36, 0.06, 0.24)}
S = 60; W = 820; img = Image.new("RGB", (W, 180 * len(shapes)), "white"); d = ImageDraw.Draw(img)
for row, (name, (b, g, wh)) in enumerate(shapes.items()):
    oy = 180 * row + 160; ox = W / 2
    T = lambda p: (ox + p[0] * S * (0.55 if name in ("decker", "bus") else 1), oy - p[1] * S * (0.55 if name in ("decker", "bus") else 1))
    print(name, "area body", round(area(b), 2), "glass", round(area(g), 2) if g else "-", "pts", len(b))
    d.polygon([T(p) for p in b], outline="black", fill=(200, 60, 60))
    if g: d.polygon([T(p) for p in g], outline="black", fill=(60, 80, 120))
    for z, R in wh:
        c = T((z, R)); r = R * S * (0.55 if name in ("decker", "bus") else 1)
        d.ellipse([c[0]-r, c[1]-r, c[0]+r, c[1]+r], outline="black", fill=(30, 30, 30))
    d.text((10, oy - 150), name, fill="black")
import sys
img.save(sys.argv[1] if len(sys.argv) > 1 else "vehicle_profiles.png")
