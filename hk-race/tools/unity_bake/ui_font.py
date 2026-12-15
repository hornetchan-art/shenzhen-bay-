"""The game's UI font (Assets/PeakRoad/Resources/PeakRoad/UIFont.ttf): Noto Sans SC (SIL Open Font
License) at weight 500, cut down to the characters the game shows - every non-ASCII character in
the C# string literals, the road names along the routes, and everything the font had before (so
nothing that showed before goes missing) - plus printable ASCII.

Usage: python ui_font.py NotoSansSC[wght].ttf   (from https://github.com/google/fonts, ofl/notosanssc)
"""
import glob, json, os, re, sys
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.normpath(os.path.join(here, '../../..'))
out = os.path.join(repo, 'Assets/PeakRoad/Resources/PeakRoad/UIFont.ttf')

chars = set(chr(c) for c in range(0x20, 0x7f))
for p in glob.glob(os.path.join(repo, 'Assets/**/*.cs'), recursive=True):
    for lit in re.findall(r'"((?:[^"\\]|\\.)*)"', open(p, encoding='utf-8').read()):
        chars.update(ch for ch in lit if ord(ch) > 0x7f)
# road names shown on the HUD (route tracks: "names": [[s, name], ...] or similar)
for p in glob.glob(os.path.join(repo, 'Assets/PeakRoad/Resources/**/*track*.json'), recursive=True):
    txt = open(p, encoding='utf-8').read()
    chars.update(ch for ch in txt if ord(ch) > 0x7f)
if os.path.exists(out):
    chars.update(chr(c) for c in TTFont(out).getBestCmap())
chars = sorted(c for c in chars if c.isprintable())

font = TTFont(sys.argv[1])
if 'fvar' in font:
    font = instancer.instantiateVariableFont(font, {'wght': 500})
opts = subset.Options(); opts.layout_features = ['*']; opts.name_IDs = ['*']; opts.notdef_outline = True
sub = subset.Subsetter(opts); sub.populate(text=''.join(chars)); sub.subset(font)
font.save(out)
missing = [c for c in chars if ord(c) not in TTFont(out).getBestCmap()]
print(f'{out}: {len(chars)} characters, {os.path.getsize(out)} bytes, not in Noto Sans SC: {"".join(missing)!r}')
