// The game's HUD in iOS's own UI (NativeHud.cs): Liquid Glass (UIGlassEffect, iOS 26 SDK and
// device) or the system blur materials, SF Pro / PingFang SC text, SF Symbols for the icons and a
// real UISwitch. The layout comes from C#: each frame the game sends the elements it draws, in
// drawing order, as slots; slot i is one view, stacked in slot order over Unity's view. Only
// changed elements are sent. The views take no touches (the container's hitTest returns nil), so
// every touch still reaches Unity, which hit-tests its own layout. Coordinates and sizes arrive
// in Unity's pixels and are divided by pixels-per-point (PR_HudBegin).
#import <UIKit/UIKit.h>
#include <math.h>

@interface PRHudContainer : UIView
@end
@implementation PRHudContainer
- (UIView *)hitTest:(CGPoint)point withEvent:(UIEvent *)event { return nil; }
@end

@interface PRGlass : UIVisualEffectView
@property (nonatomic) int style;
@property (nonatomic, strong) UIView *tintView;   // blur fallback: the colour of tinted buttons
@end
@implementation PRGlass
@end

@interface PRLabel : UILabel
@property (nonatomic, copy) NSString *raw;
@property (nonatomic) int fontKind;
@property (nonatomic) CGFloat pointSize;
@property (nonatomic) uint32_t rgba;
@end
@implementation PRLabel
@end

enum { kPRGlass = 1, kPRShape = 2, kPRBorder = 3, kPRSwitch = 4, kPRLabel = 10 };
// Hud.Kind, in its order
enum { kPRPanel, kPRChip, kPRButton, kPRSheet, kPRGreen, kPRGreenOn, kPRRed, kPRRedOn, kPRButtonOn, kPRRim };

static PRHudContainer *gRoot;
static NSMutableArray<UIView *> *gSlots;
static CGFloat gScale = 3.0;                       // Unity pixels per UIKit point
static NSMutableDictionary<NSString *, UIFont *> *gFonts;

// Liquid Glass needs the iOS 26 SDK (Xcode 26) at build time and iOS 26 on the phone
#if __IPHONE_OS_VERSION_MAX_ALLOWED >= 260000
#define PR_GLASS_SDK 1
#endif

static BOOL PRHasGlass(void) {
#ifdef PR_GLASS_SDK
    if (@available(iOS 26.0, *)) return YES;
#endif
    return NO;
}

static UIView *PRHost(void) {
    UIWindow *win = nil;
    id<UIApplicationDelegate> d = UIApplication.sharedApplication.delegate;
    if ([d respondsToSelector:@selector(window)]) win = [d window];
    if (win == nil) {
        for (UIScene *s in UIApplication.sharedApplication.connectedScenes) {
            if (![s isKindOfClass:UIWindowScene.class]) continue;
            for (UIWindow *w in ((UIWindowScene *)s).windows) if (w.isKeyWindow) { win = w; break; }
            if (win == nil && ((UIWindowScene *)s).windows.count > 0) win = ((UIWindowScene *)s).windows.firstObject;
            if (win != nil) break;
        }
    }
    UIView *v = win.rootViewController.view;
    return v != nil ? v : win;
}

static UIColor *PRColor(float r, float g, float b, float a) { return [UIColor colorWithRed:r green:g blue:b alpha:a]; }

static UIVisualEffect *PREffectFor(int style) {
#ifdef PR_GLASS_SDK
    if (@available(iOS 26.0, *)) {
        UIGlassEffect *g = [UIGlassEffect effectWithStyle:UIGlassEffectStyleRegular];
        switch (style) {
            case kPRGreen:    g.tintColor = [UIColor.systemGreenColor colorWithAlphaComponent:0.55]; break;
            case kPRGreenOn:  g.tintColor = [UIColor.systemGreenColor colorWithAlphaComponent:0.9]; break;
            case kPRRed:      g.tintColor = [UIColor.systemRedColor colorWithAlphaComponent:0.5]; break;
            case kPRRedOn:    g.tintColor = [UIColor.systemRedColor colorWithAlphaComponent:0.9]; break;
            case kPRButtonOn: g.tintColor = [UIColor colorWithWhite:1.0 alpha:0.32]; break;
            case kPRSheet:    g.tintColor = [UIColor colorWithWhite:0.0 alpha:0.4]; break;
            case kPRChip:     g.tintColor = [UIColor colorWithWhite:0.0 alpha:0.18]; break;
            default:        g.tintColor = [UIColor colorWithWhite:0.0 alpha:0.26]; break;   // white text over a bright sky
        }
        return g;
    }
#endif
    UIBlurEffectStyle bs = style == kPRChip ? UIBlurEffectStyleSystemUltraThinMaterialDark
                         : style == kPRSheet ? UIBlurEffectStyleSystemThickMaterialDark
                         : UIBlurEffectStyleSystemThinMaterialDark;
    return [UIBlurEffect effectWithStyle:bs];
}

// the blur materials have no tint: tinted buttons get a coloured layer inside
static void PRUpdateTint(PRGlass *g) {
    if (PRHasGlass()) return;
    UIColor *c = nil;
    switch (g.style) {
        case kPRGreen:    c = [UIColor.systemGreenColor colorWithAlphaComponent:0.38]; break;
        case kPRGreenOn:  c = [UIColor.systemGreenColor colorWithAlphaComponent:0.7]; break;
        case kPRRed:      c = [UIColor.systemRedColor colorWithAlphaComponent:0.32]; break;
        case kPRRedOn:    c = [UIColor.systemRedColor colorWithAlphaComponent:0.65]; break;
        case kPRButtonOn: c = [UIColor colorWithWhite:1.0 alpha:0.22]; break;
        default: break;
    }
    if (c == nil) { g.tintView.hidden = YES; return; }
    if (g.tintView == nil) {
        g.tintView = [[UIView alloc] initWithFrame:g.contentView.bounds];
        g.tintView.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
        g.tintView.userInteractionEnabled = NO;
        [g.contentView addSubview:g.tintView];
    }
    g.tintView.backgroundColor = c;
    g.tintView.hidden = NO;
}

static UIView *PRMakeView(int kind, int style) {
    UIView *v = nil;
    switch (kind) {
        case kPRGlass: {
            PRGlass *g = [[PRGlass alloc] initWithEffect:PREffectFor(style)];
            g.style = style; PRUpdateTint(g);
            g.clipsToBounds = YES;
            v = g; break;
        }
        case kPRSwitch: v = [[UISwitch alloc] init]; break;
        case kPRLabel: {
            PRLabel *l = [[PRLabel alloc] init];
            l.numberOfLines = 1; l.backgroundColor = UIColor.clearColor; l.lineBreakMode = NSLineBreakByClipping;
            v = l; break;
        }
        default: v = [[UIView alloc] init]; v.backgroundColor = UIColor.clearColor; break;
    }
    v.userInteractionEnabled = NO;
    v.layer.cornerCurve = kCACornerCurveContinuous;
    return v;
}

static UIView *PRSlotView(int slot, int kind, int style) {
    while ((int)gSlots.count <= slot) {
        UIView *p = [[UIView alloc] init];
        p.hidden = YES; p.userInteractionEnabled = NO; p.tag = 0;
        [gSlots addObject:p]; [gRoot addSubview:p];
    }
    UIView *v = gSlots[slot];
    if (v.tag != kind) {                               // another kind of element now: a new view, same place
        UIView *n = PRMakeView(kind, style);
        n.tag = kind;
        [gRoot insertSubview:n aboveSubview:v];
        [v removeFromSuperview];
        gSlots[slot] = n;
        v = n;
    }
    v.hidden = NO;
    return v;
}

// rotate (degrees, clockwise) and scale about a pivot (points), after the frame is set
static void PRApplyTransform(UIView *v, float rotDeg, CGFloat px, CGFloat py, float scale) {
    if (rotDeg == 0.0f && scale == 1.0f) { v.transform = CGAffineTransformIdentity; return; }
    CGPoint c = v.center;
    CGFloat dx = px - c.x, dy = py - c.y;
    CGAffineTransform t = CGAffineTransformMakeTranslation(dx, dy);
    if (rotDeg != 0.0f) t = CGAffineTransformRotate(t, rotDeg * M_PI / 180.0);
    if (scale != 1.0f) t = CGAffineTransformScale(t, scale, scale);
    t = CGAffineTransformTranslate(t, -dx, -dy);
    v.transform = t;
}

static UIFont *PRFontFor(int kind, CGFloat pt) {
    pt = MAX(4.0, round(pt * 2.0) / 2.0);
    NSString *key = [NSString stringWithFormat:@"%d/%.1f", kind, pt];
    UIFont *f = gFonts[key];
    if (f == nil) {
        // numbers and Latin: SF Pro with monospaced digits; Chinese: the system font (PingFang SC)
        f = kind == 0 ? [UIFont monospacedDigitSystemFontOfSize:pt weight:UIFontWeightSemibold]
                      : [UIFont systemFontOfSize:pt weight:UIFontWeightMedium];
        gFonts[key] = f;
    }
    return f;
}

// the HUD's icon glyphs as SF Symbols
static NSString *PRSymbolFor(NSString *t) {
    static NSDictionary<NSString *, NSString *> *map;
    if (map == nil) map = @{ @"▲": @"arrowtriangle.up.fill", @"◀": @"arrowtriangle.left.fill", @"▶": @"arrowtriangle.right.fill",
                             @"↻": @"arrow.clockwise", @"⇥": @"forward.end.fill", @"›": @"chevron.right" };
    return map[t];
}

static NSAttributedString *PRAttributed(NSString *t, UIFont *f, UIColor *c) {
    NSString *sym = PRSymbolFor(t);
    if (sym != nil) {
        UIImageSymbolConfiguration *cfg = [UIImageSymbolConfiguration configurationWithPointSize:f.pointSize * 0.9 weight:UIImageSymbolWeightSemibold];
        UIImage *img = [UIImage systemImageNamed:sym withConfiguration:cfg];
        if (img != nil) {
            img = [img imageWithTintColor:c renderingMode:UIImageRenderingModeAlwaysOriginal];
            NSTextAttachment *a = [[NSTextAttachment alloc] init];
            a.image = img;
            CGSize s = img.size;
            a.bounds = CGRectMake(0, (f.capHeight - s.height) / 2.0, s.width, s.height);   // centred on the capitals
            return [NSAttributedString attributedStringWithAttachment:a];
        }
    }
    return [[NSAttributedString alloc] initWithString:t attributes:@{ NSFontAttributeName: f, NSForegroundColorAttributeName: c }];
}

extern "C" int PR_HudInit(void) {
    if (gRoot != nil) return 1;
    UIView *host = PRHost();
    if (host == nil) return 0;
    gRoot = [[PRHudContainer alloc] initWithFrame:host.bounds];
    gRoot.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
    gRoot.userInteractionEnabled = NO;
    gRoot.backgroundColor = UIColor.clearColor;
    gRoot.overrideUserInterfaceStyle = UIUserInterfaceStyleDark;
    [host addSubview:gRoot];
    gSlots = [NSMutableArray array];
    gFonts = [NSMutableDictionary dictionary];
    return 1;
}

extern "C" int PR_HudGlass(void) { return PRHasGlass() ? 1 : 0; }

extern "C" void PR_HudBegin(float pixelsWide) {
    if (gRoot == nil) return;
    UIView *host = PRHost();
    if (host != nil && gRoot.superview != host) { [gRoot removeFromSuperview]; gRoot.frame = host.bounds; [host addSubview:gRoot]; }
    else if (gRoot.superview != nil && gRoot.superview.subviews.lastObject != gRoot) [gRoot.superview bringSubviewToFront:gRoot];
    CGFloat w = gRoot.bounds.size.width;
    if (w > 0 && pixelsWide > 0) gScale = pixelsWide / w;
}

extern "C" void PR_HudBox(int slot, int type, int style, float x, float y, float w, float h, float radius,
                          float r, float g, float b, float a, float rot, float pvx, float pvy, float scale) {
    if (gRoot == nil || slot < 0) return;
    UIView *v = PRSlotView(slot, type, style);
    CGFloat s = gScale;
    CGRect f = CGRectMake(x / s, y / s, w / s, h / s);
    v.transform = CGAffineTransformIdentity;
    switch (type) {
        case kPRGlass: {
            PRGlass *gv = (PRGlass *)v;
            if (gv.style != style) { gv.style = style; gv.effect = PREffectFor(style); PRUpdateTint(gv); }
            v.frame = f; v.layer.cornerRadius = radius / s;
            break;
        }
        case kPRShape:
            v.backgroundColor = PRColor(r, g, b, a);
            v.frame = f; v.layer.cornerRadius = radius / s;
            break;
        case kPRBorder:
            v.backgroundColor = UIColor.clearColor;
            v.layer.borderColor = PRColor(r, g, b, a).CGColor;
            v.layer.borderWidth = MAX(1.0 / MAX(gRoot.traitCollection.displayScale, 1.0), 0.67);
            v.frame = f; v.layer.cornerRadius = radius / s;
            break;
        case kPRSwitch: {                                // its own size, right-aligned in the rect
            UISwitch *sw = (UISwitch *)v;
            BOOL on = style != 0;
            if (sw.isOn != on) [sw setOn:on animated:YES];
            sw.onTintColor = UIColor.systemGreenColor;
            CGSize z = [sw sizeThatFits:CGSizeZero];
            v.frame = CGRectMake(CGRectGetMaxX(f) - z.width, CGRectGetMidY(f) - z.height / 2.0, z.width, z.height);
            break;
        }
        default: v.frame = f; break;
    }
    PRApplyTransform(v, rot, pvx / s, pvy / s, scale);
}

extern "C" void PR_HudLabel(int slot, const char *utf8, int font, float sizePx, int align, float x, float baseline,
                            float r, float g, float b, float a, float rot, float pvx, float pvy, float scale) {
    if (gRoot == nil || slot < 0) return;
    PRLabel *l = (PRLabel *)PRSlotView(slot, kPRLabel, 0);
    CGFloat s = gScale, pt = sizePx / s;
    uint32_t rgba = ((uint32_t)lroundf(fminf(fmaxf(r, 0), 1) * 255) << 24) | ((uint32_t)lroundf(fminf(fmaxf(g, 0), 1) * 255) << 16)
                  | ((uint32_t)lroundf(fminf(fmaxf(b, 0), 1) * 255) << 8) | (uint32_t)lroundf(fminf(fmaxf(a, 0), 1) * 255);
    NSString *t = utf8 != NULL ? ([NSString stringWithUTF8String:utf8] ?: @"") : (l.raw ?: @"");
    UIFont *f = PRFontFor(font, pt);
    if (![t isEqualToString:l.raw ?: @""] || l.fontKind != font || l.pointSize != f.pointSize || l.rgba != rgba || l.attributedText == nil) {
        l.raw = t; l.fontKind = font; l.pointSize = f.pointSize; l.rgba = rgba;
        l.attributedText = PRAttributed(t, f, PRColor(r, g, b, a));
    }
    CGSize z = [l.attributedText size];
    CGFloat w = ceil(z.width) + 2.0, hgt = ceil(MAX(z.height, f.lineHeight)) + 1.0;
    CGFloat lx = x / s - (align < 0 ? 1.0 : align == 0 ? w / 2.0 : w - 1.0);
    l.transform = CGAffineTransformIdentity;
    l.frame = CGRectMake(lx, baseline / s - f.ascender, w, hgt);
    PRApplyTransform(l, rot, pvx / s, pvy / s, scale);
}

extern "C" void PR_HudEnd(int used) {
    if (gRoot == nil) return;
    for (int i = MAX(0, used); i < (int)gSlots.count; i++) gSlots[i].hidden = YES;
}

extern "C" float PR_HudMeasure(const char *utf8, int font, float sizePx) {
    if (utf8 == NULL) return 0;
    NSString *t = [NSString stringWithUTF8String:utf8] ?: @"";
    UIFont *f = PRFontFor(font, sizePx / gScale);
    return (float)([PRAttributed(t, f, UIColor.whiteColor) size].width * gScale);
}
