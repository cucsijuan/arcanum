# Switch

A switch picks one of a few options: a dark strip with the options side by side; the chosen one is the `highlight` fill alone (no lines, so it never reads as a button), the others only their text; mouse hover and controller focus on an unchosen option give the `highlight-dim` fill. All options have the same width, and choosing one never moves the others.

- Game: `RoundStyle.Switch(labels, size, chosen, titles, height)`, `SetSwitch`; options are styled by `StyleSwitchOption` (`RoundKind.Chosen` / `Flat`). Header tabs use `titles: true` (Bebas 19, 40px tall on PC; 17 / 36 on handheld) with ZL / ZR keys beside them on handheld.
- Mockups: `.fc` strip with `.sw` options, `.sw-on` the chosen one.
