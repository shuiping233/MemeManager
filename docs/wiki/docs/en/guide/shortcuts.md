# Keyboard Shortcuts

Except for the global summon shortcut, these shortcuts work only while the main window is active.

## Global shortcut

| Shortcut | Action |
| --- | --- |
| `Ctrl`+`Alt`+`.` | Show or hide the main window (default; configurable in Settings) |

## Main window shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl`+`F` | Focus the image search box |
| `Ctrl`+`Shift`+`F` | Focus the category search box (left `Shift`) |
| `Ctrl`+`↑` / `Ctrl`+`↓` | Switch to the previous / next category |
| `Ctrl`+`E` | Enter or exit edit mode |
| `Ctrl`+`V` | Paste an image from the clipboard into the current category |
| `Ctrl`+`N` | Create a category |
| `Ctrl`+`A` | Select all images; in normal mode this enters edit mode first |
| `Ctrl`+`I` | Open or close Settings |
| `Ctrl`+`T` | Toggle always-on-top |
| `F5` | Refresh |
| `F2` | Rename the current category; in edit mode, batch rename selected images |
| `Delete` | Delete the current category; in edit mode, delete selected images |
| `Esc` | Exit edit mode or close Settings |
| `Enter` | Apply settings |

## Mouse actions

- Hover an image: show the large preview
- Click an image: send it to the focused input
- `Shift`+click an image: enter edit mode and select it
- `Ctrl`+click an image: invert selection in the default multi-select mode
- Drag an image onto a category: move it there
- Drag selected images: batch reorder
- Drag a category: reorder categories

## Known conflicts

`Ctrl`+`↑` / `Ctrl`+`↓` currently conflict with focus on native WinUI Tab controls. When a Tab control has focus (white highlight border), these shortcuts may not work. Click an empty area and try again.

If the global shortcut is taken by another app, the main window may not appear. Choose a different combination in Settings.
