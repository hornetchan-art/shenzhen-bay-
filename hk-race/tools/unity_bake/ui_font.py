"""The game's UI fonts (Assets/PeakRoad/Resources/PeakRoad):

UIFont.ttf  Noto Sans SC (SIL Open Font License) at weight 500, cut down to the characters the game
            shows - every non-ASCII character in the C# string literals, the road names along the
            routes, and everything the font had before (so nothing that showed before goes missing) -
            plus printable ASCII.
HudFont.ttf (with the second argument) Inter Display SemiBold (SIL Open Font License), the HUD's
            numbers and Latin text: printable ASCII and a few symbols, with the digits pointing at
            their tabular forms (Unity does not apply OpenType features, and numbers that keep their
            width do not jitter as they change).

Usage: python ui_font.py NotoSansSC[wght].ttf [InterDisplay-SemiBold.ttf]
       (https://github.com/google/fonts ofl/notosanssc; https://github.com/rsms/inter releases, v4.1:
        extras/ttf/InterDisplay-SemiBold.ttf)
"""
import glob, json, os, re, sys
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer
from fontTools import subset

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.normpath(os.path.join(here, '../../..'))
res = os.path.join(repo, 'Assets/PeakRoad/Resources/PeakRoad')
out = os.path.join(res, 'UIFont.ttf')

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

if len(sys.argv) > 2:
    hud_out = os.path.join(res, 'HudFont.ttf')
    f = TTFont(sys.argv[2])
    gsub = f['GSUB'].table
    tnum = {}
    for fr in gsub.FeatureList.FeatureRecord:
        if fr.FeatureTag != 'tnum':
            continue
        for li in fr.Feature.LookupListIndex:
            for st in gsub.LookupList.Lookup[li].SubTable:
                st = getattr(st, 'ExtSubTable', st)
                if getattr(st, 'mapping', None):
                    tnum.update(st.mapping)
    digits = ['zero', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine']
    for t in f['cmap'].tables:
        if t.isUnicode():
            for i, g in enumerate(digits):
                if 0x30 + i in t.cmap and g in tnum:
                    t.cmap[0x30 + i] = tnum[g]
    hud_chars = set(chr(c) for c in range(0x20, 0x7f)) | set('·•…−–—‹›▲▶◀▼↻⇥★×✓←→↑↓°')
    opts = subset.Options(); opts.layout_features = []; opts.name_IDs = ['*']; opts.notdef_outline = True
    sub = subset.Subsetter(opts); sub.populate(text=''.join(sorted(hud_chars))); sub.subset(f)
    f.save(hud_out)
    g = TTFont(hud_out); cm = g.getBestCmap(); hm = g['hmtx']
    adv = sorted({hm[cm[0x30 + i]][0] for i in range(10)})
    lost = ''.join(c for c in sorted(hud_chars) if ord(c) not in cm)
    print(f'{hud_out}: {len(cm)} characters, {os.path.getsize(hud_out)} bytes, digit advances {adv}, missing {lost!r}')
