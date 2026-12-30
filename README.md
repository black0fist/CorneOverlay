# CorneOverlay

A Windows tray overlay for Vial keyboards (built for a Corne 6x4): live key highlights, layer badge, HUD canvas, a usage heatmap and a WPM counter. It reads the keymap from a saved Vial `.vil` file and the physical key matrix over HID.

![preview](docs/preview.png)

## Download

Get `CorneOverlay.exe` from the [latest release](https://github.com/black0fist/CorneOverlay/releases/latest) (Windows x64, no .NET installation needed) and put it in a folder of its own, because it keeps its settings in a `Data` folder beside it. The program is not code-signed, so Windows SmartScreen may warn you the first time. The release page lists the file's SHA-256, or you can build it yourself.

## Tested hardware

It has only been tested on one keyboard: a Corne with 60 keys and two encoders, running Vial protocol 6. Other Vial keyboards may work, because the layout is read from the keyboard, but they are untested. Please open an issue with what you find.

## Privacy

- The app installs a Windows low-level keyboard hook to see which keys are held, for Shift legends, shortcut detection and the highlight fallback.
- It keeps only the current held-key state in memory.
- Usage counts and WPM are stored as aggregates per physical position in the `Data` folder.
- No typed text, key sequence or timestamps are stored or sent anywhere, and the app makes no network calls. The only browser link it opens is vial.rocks, on request.
- It only opens the keyboard's vendor-defined raw HID interface (usage page 0xFF60).

## Build

```
dotnet publish CorneOverlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

The optional firmware layer bridge is in `firmware/`.

## Usage

```text
CORNE OVERLAY

Run CorneOverlay.exe. No .NET installation is required (Windows x64).
Open .vil chooses the saved Vial layout to watch. Save/export to that same file
from Vial after editing your keyboard; unsaved changes inside Vial are not in
the file. The overlay automatically reloads valid saved changes and keeps the
previous layout if a save is temporarily incomplete.

The keyboard is matched by the exact UID in the chosen .vil file. All layers,
macro text, tap-dance tap/hold assignments, and encoder assignments are read
from that file. Transparent keys display their inherited assignments. The
physical geometry is read directly from the matching keyboard's Vial
definition and cached in definition-UID.json. This includes column stagger,
rotated thumb keys, nonstandard key sizes, and circular encoder positions.
The .vil file supplies changing assignments; it does not contain geometry.
Both encoder directions are drawn at their Vial positions with current labels,
but encoder rotation is not animated. If a definition is unavailable, the app
falls back to a matrix grid. A corrupt geometry cache is fetched again.

LIVE HIGHLIGHTING
The connected keyboard's raw physical matrix supplies highlights, including
macro keys and layer keys. The keyboard must be unlocked in Vial, because
Vial firmware protects matrix reads. This app never unlocks the keyboard or
changes its settings. If another app holds the HID connection, close Vial
after saving and unlocking; the overlay will retry automatically.

LAYER STATE
Standard Vial does not expose a current-layer query. Without the optional
firmware bridge, select the layer that is currently active once at startup.
The overlay then follows ordinary MO, TG, TO, and DF switch events and simple
tap-dance tap/hold layer actions. Its status explicitly says "inferred".
Double-tap dances, tap-toggle/one-shot layers, combos, custom firmware logic,
missed short presses, disconnects, and a mismatch between the saved file and
the keyboard can leave inferred state out of sync. Select the correct layer
again if that happens. Layer buttons affect the display only.

The optional firmware/firmware-layer-bridge.c in the source code exposes
authoritative layer/default-layer masks through a read-only HID query. It
must be integrated into the correct keyboard firmware source and compiled
for that board. It is NOT a standalone file to flash. The app itself never
flashes or changes the keyboard. With that bridge the app automatically
shows "verified layer" and recovers actual state after reconnecting.

If the keyboard is unavailable or locked, Windows output-key events provide
limited highlighting, and layers are manually selected. This fallback cannot
identify physical macros, layer-only keys, or which duplicate key was pressed.

CONTROLS
The overlay is split into seven independently movable windows: left keys,
right keys, left thumbs, right thumbs, left encoder, right encoder, layer badge.
The badge starts above the gap between the keyboard halves.
Tray > HUD mode: separate canvas opens an independent HUD window, initially
containing only the live layer badge. Turn HUD mode off to restore the keyboard.
Tray > Edit HUD canvas opens the canvas editor. Use + Add item to add any keyboard
area or layer badge; drag items to arrange, resize from their lower-right corner,
and click an item's x to remove it. The top HUD canvas bar moves the whole window.
Done hides the editor controls and leaves a transparent, click-through HUD.
HUD contents, positions, and sizes are saved separately from keyboard areas.
Tray > Show / hide areas toggles each area independently.
Tray > Move / resize reveals a drag handle and resize corner on each area.
Tray > Move all together links every area: drag any handle and the entire
layout moves with its spacing preserved, including currently hidden areas.
Choose Move / resize again to return to independent movement.
Move any area anywhere on screen without moving the others.
Tray > Show move / resize handles is a checked toggle for all area handles.
Tray > Hide all handles: lock overlay hides every handle and enables click-through. Positions, sizes, and visibility are saved.
Tray > Settings panel opens the global opacity/file controls.
Look for the mint keyboard icon in the Windows system tray, beside the clock.
It may be inside the ^ overflow menu. No F-keys are required.
Right-click it for show/hide, move/resize, hide all handles, center on screen,
opacity, size, current layer, file selection, and exit.
Double-click the tray icon to show the overlay with its controls visible.
The background is fully transparent. In click-through mode only keys appear.
Ctrl+Alt+F12 reveals the controls again.
The Key opacity slider adjusts the keys from 15% to 100% opacity.
Drag the lower-right triangle handle to resize freely while controls are shown.
Drag the title to move the overlay.
Right-click the title to choose 60%, 80%, 100%, or 125% size.
Ctrl+Alt+F12 toggles click-through. Use it again to make controls clickable.
Ctrl+Alt+F11 shows/hides the overlay.
The X closes the app. File choice, size, position, opacity and click-through
mode are saved on exit.

PERSONAL USAGE HEATMAP
Right-click the tray icon and select Show heatmap. Each key displays its press
count. More-used positions turn orange; unused positions retain their normal
color. The default scope is all layers. Enable Heatmap: current layer only
to examine an individual layer. The regular live press highlight stays mint.

Count Corne key presses pauses/resumes collection. Collection continues while
the overlay is hidden and starts enabled. Only physical presses reported by
the matching Corne are counted; Windows fallback input is never recorded.
Held keys count once, with no auto-repeat inflation. The first matrix after
startup or a disconnect establishes a baseline, without counting held keys.
The matrix is sampled, so very short presses between polls can be missed.
Knob rotations are not counted by the physical key matrix.

Counts and settings are stored in the Data folder beside CorneOverlay.exe.
Keep this folder with the executable when moving the app. Existing usage/settings are copied
there on first upgrade, without overwriting existing app-data files. They are
saved atomically every 15 seconds and on normal exit. No typed text, key sequence, press timestamps,
window titles, or application history is stored or sent anywhere.

Export usage CSV writes aggregate rows for each physical position and per-layer
counts. Assignments in the export describe the CURRENT saved layout; counts
remain attached to positions when you remap keys. All-layer position totals
are independent of layer inference. Per-layer attribution follows the same
inferred/verified state shown by the overlay.

POSSIBLE CORRECTIONS AND SHIFT SYMBOLS
Enable Heatmap: possible correction rate in the tray menu to color positions
by estimated corrections rather than frequency. A single Backspace within
one second of a text-producing key counts as one possible correction for that
key. Repeated Backspaces, Ctrl/Alt/Win shortcuts, navigation, layer switches,
disconnects, and ambiguous simultaneous presses do not generate attributions.
Only one position and monotonic time are kept briefly in memory; no ordered
input history is stored. Corrections and evaluated text-press totals persist.
The rate denominator starts with this feature, so older usage totals cannot
dilute it. This is a heuristic, not proof of a typing error. Small samples are
noisy; hover a key with controls shown to see the numerator and denominator.
A dash means no evaluated sample. CSV exports include both counts and rates.

Show Shift symbols displays secondary US keyboard legends such as 1 / ! and
[ / {. Holding Shift displays the shifted symbol. Keypad digits keep their
own legends. Shift is a modifier, not a Vial layer. This option is saved along
with the heatmap view, scope, counting toggle, opacity, size, and position.

VALIDATION
Tested against a Vial protocol 6 Corne.
Unlocked physical matrix reads confirmed.
21 model checks and UI checks passed for physical geometry, layer-toggle
tracking, key press/release, file reload, invalid save preservation, opacity,
transparent pixels, resizing, tray menu actions, and control visibility.
Exact firmware layer reporting is implemented but has not been tested on a
real keyboard yet, because the test board's firmware does not include that bridge.

Source references:
https://github.com/vial-kb/vial-qmk/blob/vial/quantum/via.c
https://github.com/vial-kb/vial-qmk/blob/vial/quantum/vial.c
https://github.com/vial-kb/vial-gui/blob/master/src/main/python/protocol/keyboard_comm.py

REMAPPING IN VIAL
Tray > Remap in Vial releases the keyboard connection, then opens vial.rocks.
The overlay stays open; physical tracking and counting pause.
Save/export changes to your watched .vil file, disconnect Vial or close its
tab, then choose Resume keyboard connection in the tray.
Sync the displayed layer if you changed layers while disconnected.

WPM COUNTER
Tray > Show WPM counter toggles a small movable counter. In HUD mode it adds
or removes the counter in the HUD canvas. You can also use + Add item there.
The counter shows estimated live WPM and your lifetime active-typing average.
Five eligible typing-key presses count as one word. Live WPM uses up to ten
seconds of recent activity and returns to zero after five idle seconds.
Idle gaps of five seconds or more are excluded from the average; each new
burst starts with one second of typing time. Macros, navigation, modifiers,
shortcut chords, held repeats and Backspace do not count. Short tap-dance
space taps count; this is a physical typing estimate, not a text accuracy test.
Only aggregate characters and active milliseconds are saved, alongside the
computed average in Data\wpm-UID.json. No text is stored.
Hiding the counter keeps measuring; Count Corne key presses pauses both
usage and WPM measurement. Vial remap mode pauses physical measurement.


CONFIGURATION RECOVERY
All launch methods use the same portable Data folder. First run imports the
most complete available configuration from older storage locations. Settings
changes keep overlay-settings.json.bak. If JSON becomes unreadable, the backup
is recovered; without a valid backup, the original is protected from overwrite.
Tray > Open saved data folder opens this directory.
```

## License

MIT, see [LICENSE](LICENSE). Licenses of the software included in the .exe are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
