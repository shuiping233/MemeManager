# FAQ

## The app says a runtime is missing, or it will not start

Packages without `runtime` require [Windows App Runtime] and the [.NET 10 Desktop Runtime]. Install the runtimes, or download a package with `runtime` in its file name.

If the app shows an error dialog, follow the download link in the dialog.

## Clicking an image does not send it

Click-to-send copies the image to the clipboard and performs a paste, so the target input must have focus:

1. Click the chat input once
2. Return to MemeManager and click the image

If nothing happens, drag the image instead, or right-click it and choose **Copy** to paste manually.

## A GIF becomes static after dragging it into QQ

Enable **StorageFile drag support (drag out as file)** in Settings. With it enabled, images are dragged as files and animated GIFs work correctly.

When the option is off, images are dragged only as bitmap streams; GIFs become static in QQ and dragging to NTQQ is not supported.

## Ctrl + ↑ / ↓ does not switch categories

This is a known focus conflict with native WinUI Tab controls. When a Tab control has focus (white highlight border), the shortcut may not work. Click the image grid or an empty area and try again.

## The app keeps running after I close the window

This is expected. Closing the main window hides it to the system tray, and the app keeps running. To exit completely, use **Exit** in the tray menu or **Exit program** in Settings.

## The file name on disk did not change after renaming

This is expected. Renaming changes the `Title` field in `.metadata.json`; the file on disk keeps its `sha256` name. Search and preview also use `Title`.

## Some images are skipped during import

Importing the same image into the same category again is detected as a duplicate and skipped. In the batch import window you can overwrite the name or skip the duplicate.

## How do I back up or migrate my data?

Exit the app and copy the entire data directory. See [Data & Backup](/en/guide/data) for the layout and migration steps.

## Why does the app still use over 100 MB in the background?

WinUI 3 / Windows App SDK has a baseline commit size of well over 100 MB. Closing the main window releases most UI controls, and the default **Aggressive background memory reclaim** policy performs a forced GC and working set trim after a delay. If summoning feels slow, disable the policy in Settings.

## OCR returns no text

OCR can only recognize text. Purely graphical memes, very small text, or low-contrast images may return an empty result. Also check **Default OCR post-processing rules**; enabling too many rules can remove every character.

## The global shortcut does not work

The default is `Ctrl`+`Alt`+`.`. If another app has taken that combination, registration may fail. Choose another combination in Settings. The global shortcut can also be disabled entirely.

## Which image formats are supported?

Common formats such as PNG, JPG, GIF, WebP, BMP, and TIFF can be imported. AVIF, HEIC, and similar formats depend on the image decoding extensions installed in Windows.

[Windows App Runtime]: https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads
[.NET 10 Desktop Runtime]: https://dotnet.microsoft.com/download/dotnet/10.0
