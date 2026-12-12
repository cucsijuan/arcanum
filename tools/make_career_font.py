#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Builds the career's pixel font: Pixelify Sans (regular) with the digits and the dollar sign of Tiny5.

Pixelify's 5 reads as an S or an 8 at every size, so the career's prices and counts take Tiny5's figures instead.
Tiny5's figures are scaled to Pixelify's figure height and baseline (Pixelify's sit 12 units under it), keep Tiny5's
equal widths (prices line up) and get Pixelify's side bearings.

    python3 tools/make_career_font.py            (needs fontTools: pip install fonttools)

Inputs: fonts/pixelify-sans/PixelifySans.ttf, fonts/tiny5/Tiny5-Regular.ttf. Output: fonts/career-pixel/CareerPixel.ttf.
Both fonts are under the SIL Open Font License 1.1; so is the result (fonts/career-pixel/OFL.txt).
"""
import os

from fontTools.pens.boundsPen import BoundsPen
from fontTools.pens.recordingPen import DecomposingRecordingPen
from fontTools.pens.transformPen import TransformPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASE = os.path.join(ROOT, "fonts/pixelify-sans/PixelifySans.ttf")
DIGITS = os.path.join(ROOT, "fonts/tiny5/Tiny5-Regular.ttf")
OUT = os.path.join(ROOT, "fonts/career-pixel/CareerPixel.ttf")
FAMILY = "Career Pixel"
CHARS = "0123456789$"


def bounds(font, glyph):
    pen = BoundsPen(font.getGlyphSet())
    font.getGlyphSet()[glyph].draw(pen)
    return pen.bounds


def main():
    base = instancer.instantiateVariableFont(TTFont(BASE), {"wght": 400})
    digits = TTFont(DIGITS)
    base_cmap, digit_cmap = base.getBestCmap(), digits.getBestCmap()

    # Scale: Tiny5's figure height onto Pixelify's; shift: Pixelify's figures start 12 units under the baseline.
    _, b_bottom, _, b_top = bounds(base, base_cmap[ord("0")])
    _, d_bottom, _, d_top = bounds(digits, digit_cmap[ord("0")])
    scale = (b_top - b_bottom) / (d_top - d_bottom)
    shift_y = b_bottom - d_bottom * scale
    left = base["hmtx"][base_cmap[ord("0")]][1]  # Pixelify's left side bearing on its figures
    zero_box = bounds(digits, digit_cmap[ord("0")])
    right = base["hmtx"][base_cmap[ord("0")]][0] - left - (bounds(base, base_cmap[ord("0")])[2] - bounds(base, base_cmap[ord("0")])[0])
    advance = round(left + (zero_box[2] - zero_box[0]) * scale + right)

    glyf, hmtx, digit_set = base["glyf"], base["hmtx"], digits.getGlyphSet()
    for ch in CHARS:
        name = base_cmap[ord(ch)]
        recording = DecomposingRecordingPen(digit_set)
        digit_set[digit_cmap[ord(ch)]].draw(recording)
        pen = TTGlyphPen(None)
        recording.replay(TransformPen(pen, (scale, 0, 0, scale, left, shift_y)))
        glyph = pen.glyph()
        glyph.recalcBounds(glyf)
        glyf[name] = glyph
        hmtx[name] = (advance, glyph.xMin if hasattr(glyph, "xMin") else left)

    # A new name: the font is no longer Pixelify Sans.
    for record in base["name"].names:
        if record.nameID in (1, 16):
            record.string = FAMILY
        elif record.nameID == 4:
            record.string = FAMILY + " Regular"
        elif record.nameID == 6:
            record.string = FAMILY.replace(" ", "") + "-Regular"
        elif record.nameID == 3:
            record.string = "1.000;" + FAMILY.replace(" ", "") + "-Regular"
        elif record.nameID == 0:
            record.string = str(record) + "; digits: " + str(digits["name"].getDebugName(0))
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    base.save(OUT)
    print(f"{OUT}: digits scaled {scale:.4f}, advance {advance}")


if __name__ == "__main__":
    main()
