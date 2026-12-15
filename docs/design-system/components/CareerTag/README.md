# CareerTag

A small dark tag with a gold edge over the pixel art: the date, cash and dailies left at the top right, the way back ("Close", "Back home", "Exit") at the top left, the mail count, and a hotspot's name.

- Game: `CareerStyle.Tag` (`career-tag-fill`, 2px `career-gold`, radius 8, padding 14px × 6px), text 20px `career-tag-text`. Placed 20px from the window's corners. Text: "Sat Dec 12   ·   $29.63   ·   1 daily left".
- Hotspots glow in `career-gold` (layers 18/12/7/4/2px, pulsing 0.75 + 0.25·sin(4t)); their name tag is the same tag at 22px.
- The tour bubble is paper (`career-paper`, 3px `career-paper-edge`, radius 10, 16px padding) with a 112px round portrait.
