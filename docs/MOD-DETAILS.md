# Mod details

For people who want to edit style files by hand or know how the mod works. Most people only need the [main guide](../README.md).

## Switching styles

- **In game:** press **F6** / **F7** to go to the previous / next style. A picker shows the list. Clone Hero must be the active window.
- **Config:** edit `BepInEx\config\community.clonehero.ghmenustyles.cfg` and set `Style = gh3`, for example. The change applies live within about a second, with no restart.
- The same config file has toggles for the background, text colors, fonts and panels, and lets you rebind the hotkeys.
- `Logo = true` swaps the Clone Hero logo for the style's logo. Set it to `false` to keep the stock logo.
- `HideSocialLinks = true` (the default) hides the Discord / Twitter / website block in the top-left of the main menu, whatever the style. Set it to `false` to bring it back.

## Customizing / adding styles

Each style is a folder in `BepInEx\plugins\GHMenuStyles\Styles\<id>\`:

- `style.json` holds colors (`#RRGGBB` or `#RRGGBBAA`), the background recipe (gradient, glow, rays, beams, flames, halftone, stars, smoke, grain, vignette), and text settings (uppercase, bold, italic, spacing, outline, shadow, font list). Saving it in-game applies the change live.
- `background.png` / `.jpg` (optional) replaces the generated background with your own image.
- `logo.png` / `.jpg` (optional) replaces the main-menu logo. It keeps its aspect ratio, sits where the Clone Hero logo was and pulses with it. Use a PNG with transparency. Without one, the built-in styles show a placeholder card. Set `UseText` to `true` in the `Logo` section of `style.json` to draw a wordmark instead (styles you made yourself always do): `Text` (TMP rich text, e.g. `GUITAR HERO\n<size=140%>III</size>`), `Fonts`, `Top`/`Bottom` gradient colors, `OutlineWidth`/`OutlineColor`, `GlowColor`, `Tilt`, `Spacing`, `Italic`.
- **Fonts:** list Windows font names (`"Arial Black"`, `"Times New Roman Bold"`) or font files (`"myfont.ttf"`, looked up in the style folder first). The first one that loads wins. Labels containing characters the font lacks (such as Japanese song titles) automatically keep Clone Hero's own font.
- **Setlist (Song Select):** rows, section headers, the selected row and the scrollbar are recolored, and song/artist names use `Text.ListFonts`, a narrower font so long names fit. The `List` section of `style.json` (`Row`, `Header`, `Selected`, `Text`, `HeaderText`, `SelectedText`) overrides the colors. Leave a value empty to derive it from `Panel`, `Accent` and the text colors.
- **Setlist looks:** each built-in style recreates its game's song list: notebook paper for GH1/GH2/Encore, a legal pad for GH3/Aerosmith/Arcade, parchment for Metallica and Smash Hits, and matching row colours for World Tour, GH5, Band Hero, Warriors of Rock, Live, Rock Band 3 and Rock Band 4. `List.Page` picks the paper (`notebook`, `legal`, `parchment` or `""`), with `PageColor`, `LineColor` (rule under each row) and `MarginColor`. `ArtistText`, `SelectedArtistText` and `ScoreText` colour those columns, and `List.Fonts` sets the setlist font. A style file without `Page` gets its built-in look, unless you've edited its List colours, which are kept. All colours are checked for contrast against what's behind them.
- **Settings and pause menu:** menu buttons use the same `List` colors as the setlist (`Row` for buttons, `Selected` and `SelectedText` for the highlighted one). The pause screen's title, section name and song details use the style's font.
- **GHLarp sync:** with GHLarp installed, switching style also sets GHLarp's gameplay theme (the `"theme"` field in `ghlarp\config.json`; no other GHLarp setting is touched). Defaults: GH1/GH2 → `GH2`, GH3 → `GH3`, World Tour → `GHWT`, GH5/Warriors of Rock → `GHWoR`, every Rock Band style → `RB4 Style`, GH Live → `GHL Style`.
- **Drawn GHLarp themes:** GHLarp has no Rock Band 4 or Guitar Hero Live theme, so `themes\make-themes.ps1` draws original look-alikes into `ghlarp\themes` (Studio's Setup runs it for you; to run it yourself use Windows PowerShell. It needs GHLarp installed: pieces it doesn't draw, such as hit flames, fall back to GHLarp's own GH3 theme, and GH Live's blue flares are a recolour of them made on your PC. Nothing from GHLarp is shipped with Studio). `RB4 Style`: glossy bar gems, white-topped HOPOs, silver overdrive phrases, dark strikeline pads. `GHL Style` follows GH Live's TV mode (GHTV): black guitar-pick notes with a white rim and pick icon (not colour-coded, as in GH Live), white halos on hammer-ons, cyan Hero Power notes, a silver strike bar that flashes cyan, silver strings and fret-wire beat lines. `GHL Style Color` keeps the earlier version with picks ringed in lane colour, for anyone who wants colour cues. The script also writes `Custom\Highways\GH Live Fretboard.png`, a dark wooden fretboard to pair with GHL Style. The script also writes `Custom\Highways\GH Live See-Through.png` (in Documents\Clone Hero): a mostly clear highway board so the background video shows through, as in GH Live. Clone Hero's highway image is chosen per player in game, not by GHLarp; GHL Style turns off GHLarp's own GH3 board so that image shows. `themes\make-ghl-hud.ps1` (run by make-themes.ps1) redraws GHLarp's GH3 side gauges for GHL Style: flat see-through rock meter with a thin white edge, blue-white Hero Power cells, and a dark multiplier circle with plain white "x2"-style digits. GHLarp still places them in GH3's layout. `themes\preview-themes.ps1` writes a preview sheet of any themes side by side. Change it per style with `GHLarpTheme` in `style.json` (any folder name in `ghlarp\themes`, or `""` to leave GHLarp alone), or turn it off with `[GHLarp] SyncTheme = false`. GHLarp reads its theme at startup, so the new theme shows after a game restart, or pick it right away in GHLarp's F10 menu. The style picker shows which GHLarp theme was set, or why none was ("no matching theme", "sync is off"), and says when a restart is needed. The chosen menu style itself is saved on every switch, so Clone Hero starts in the style you last picked.
- **News panel:** `[Parts] HideNews = true` hides the News feed on the right of the main menu. The NEWS button still opens it.
- **Style order:** Guitar Hero styles come first, then Rock Band, each sorted by the year `Era` starts with, so added styles slot into release order.
- **New style:** copy a folder, rename it, change `Id`/`Name`, and it shows up in the F6/F7 cycle.

Deleting a built-in style's folder regenerates its defaults on the next launch.

## How it works / update safety

Clone Hero's method names are obfuscated and change between builds, so the plugin patches none of them.
It only reads named fields (`BaseMenu.defaultColor`, `highlightColor`, `textObjects`, `useUppercase`, `MenuBackground.backgroundImage`) and uses standard Unity callbacks.
After a Clone Hero update, BepInEx regenerates its interop files on the next launch. Rebuild the plugin only if a field it uses is renamed.

