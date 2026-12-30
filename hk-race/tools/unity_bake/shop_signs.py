#!/usr/bin/env python3
# Shop-sign face atlas (fix176, lan: 店招没有随机字): 32 random shop names,
# 4 cols x 8 rows of 512x128 cells in a 2048x1024 PNG. Rows 0-3 Shenzhen
# (simplified), rows 4-7 Hong Kong (traditional); StreetProps picks a random
# cell from the region's half. Own artwork + Noto Sans CJK Bold (OFL), no
# third-party/CC0 asset needed. Lives in Resources/PeakRoad/signs so
# SignTextureImport gives it ASTC 6x6 + mipmaps (~0.9 MB resident).
from PIL import Image, ImageDraw, ImageFont

SZ = ["便利店","茶餐厅","药房","面馆","超市","理发店","五金店","水果店",
      "奶茶店","烧烤店","眼镜店","文具店","花店","面包房","手机维修","洗衣店"]
HK = ["便利店","茶餐廳","藥房","麵館","超級市場","理髮店","五金店","生果店",
      "奶茶店","燒味店","眼鏡店","文具店","花店","麵包店","手機維修","洗衣店"]
BG = [(205,35,40),(0,140,150),(25,85,190),(240,130,25),(20,150,80),(150,45,160),
      (180,30,90),(30,110,60)]
FG = [(255,255,255),(255,240,180),(255,255,255),(255,255,255)]
FONT = "/usr/share/fonts/opentype/noto/NotoSansCJK-Bold.ttc"

img = Image.new("RGB", (2048, 1024))
d = ImageDraw.Draw(img)
for i, name in enumerate(SZ + HK):
    col, row = i % 4, i // 4
    x, y = col * 512, row * 128
    d.rectangle([x, y, x + 511, y + 127], fill=BG[i % len(BG)])
    d.rectangle([x + 6, y + 6, x + 505, y + 121], outline=(255,255,255), width=3)
    size = 72
    while size > 30:
        f = ImageFont.truetype(FONT, size)
        if d.textlength(name, font=f) <= 460:
            break
        size -= 6
    d.text((x + 256, y + 64), name, font=f, fill=FG[i % len(FG)], anchor="mm")
img.save("Assets/PeakRoad/Resources/PeakRoad/signs/shop_sign_atlas.png")
print("wrote shop_sign_atlas.png 2048x1024, 32 names")
