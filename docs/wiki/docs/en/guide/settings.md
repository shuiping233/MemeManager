# Settings

Press `Ctrl`+`I` to open or close Settings. Press `Esc` to close it and `Enter` to apply changes.

Defaults below reflect the current version and may change in future releases.

## Interface and interaction

| Setting | Description | Default |
| --- | --- | --- |
| Theme | Follow system, light, or dark | Follow system |
| Image stretch | Thumbnail stretch mode: none, fill, uniform, or uniform-to-fill | Uniform-to-fill |
| Language | Follow system, Simplified Chinese, or English | Follow system |
| Meme storage path | Data directory. Changing it switches the read location; it does not move existing files | `%USERPROFILE%\Pictures\MeMeManagerData` |
| Invocation hotkey | Global shortcut to show the main window. Click **Record** and press a new combination | `Ctrl`+`Alt`+`.` |
| Preview max resolution | Larger previews are scaled down proportionally | 640 × 480 |
| Preview trigger delay (ms) | Milliseconds to wait after hover before showing the preview | 500 |
| Category splitter | Allow dragging to resize the category sidebar, with a reset button | On, width 160 |
| Explorer-style multi-select mode | Off uses checkbox-style selection; on uses Explorer-style click and `Shift` selection | Off |

## Import, OCR, and background

| Setting | Description | Default |
| --- | --- | --- |
| Show rename dialog on image import | Two checkboxes: show the rename dialog on single-image import and the batch import dialog on multi-image import. When neither appears and auto OCR is on, OCR runs silently in the background | Single: off; batch: on |
| Auto OCR on image import | Fill in the name automatically when the single-image rename dialog opens | On |
| Default OCR post-processing rules | Remove spaces, English punctuation, Chinese punctuation, English letters, or digits | All off |
| Default batch move duplicate policy | When the target category already has the same image, keep or remove the duplicate in the source category | Keep duplicates in source category |
| StorageFile drag support (drag out as file) | Drag images out as files so animated GIFs work in QQ and other apps | On |
| Save log file | Write runtime logs to `log/debug.log` in the data directory; clears after 5 MB | Off |
| Efficiency mode (EcoQoS) | Apply Windows efficiency mode to background worker threads to reduce CPU and power use during scans and imports | On |
| Aggressive background memory reclaim | Run a forced GC and working set trim 5 seconds after the main window closes; disable if summoning feels slow | On |
| Launch at startup | Run in the background after sign-in, tray only, without showing the main window | Off |
| Allow Mini compact mode | When off, the **Mini** button and the tray's **Toggle window mode** are unavailable | On |
| Check for updates at startup | Check silently in the background and show a badge on **Download New Version** | Off |

## Quick actions

The top of Settings provides:

- **Open settings folder**: opens `%LOCALAPPDATA%\MemeManager`
- **Open log folder**: opens `log` in the data directory
- **Open app folder**: opens the folder containing `MemeManager.exe`
- **Open cache folder / Clear cache data**: cache holds temporary copies created when dragging images out; clearing it does not affect originals in the data directory
- **Feedback**: opens the GitHub Issues page
- **Download new version**: checks for updates and provides GitHub / CNB download links
- **About**: shows the version and third-party dependencies
- **Exit program**: quits the app completely

## Configuration file

Settings are stored in:

```text
%LOCALAPPDATA%\MemeManager\config.json
```

Imported images and logs are stored in the data directory selected by **Meme storage path**. See [Data & Backup](/en/guide/data) for the directory layout, metadata, and backup steps.

## UI reference

![Full settings page](/images/image-settings-all.png)

The screenshot shows the layout only; actual toggle states depend on your configuration.
