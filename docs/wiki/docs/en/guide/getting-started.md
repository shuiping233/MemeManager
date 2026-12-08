# Quick Start

**MemeManager** is a local meme manager built with .NET 10 and WinUI 3. It focuses on three things: fast imports, comfortable organization, and instant access when you need a meme.

![MemeManager main window](/images/image-main-window.webp)

## System requirements

- Windows 10 version 1809 or later, or Windows 11
- Two kinds of release packages are available:
  - Packages with `runtime` in the file name include the .NET runtime and Windows App Runtime, so they run right after extraction
  - Packages without `runtime` are smaller and require [Windows App Runtime] and the [.NET 10 Desktop Runtime] to be installed

If a required runtime is missing, the app shows an error dialog with a download link.

## Download

Download the latest version from either page:

- [GitHub Releases](https://github.com/shuiping233/MemeManager/releases/latest)
- [CNB Releases](https://cnb.cool/shuiping233/MemeManager/-/releases)

## Install and launch

1. Extract the archive to any folder, or run the installer if you downloaded one.
2. Run `MemeManager.exe`.
3. On first launch, the data directory is created automatically at `%USERPROFILE%\Pictures\MeMeManagerData` by default.

:::tip
Closing the main window only hides it to the system tray; the app keeps running in the background. To exit completely, use **Exit** in the tray menu or **Exit program** in Settings.
:::

## First steps

1. Drag images into the main window, or copy an image and press `Ctrl`+`V`.
2. Create a category on the left and drag images into it.
3. Focus a chat input, then click an image to send it, or drag the image directly into the chat window.
4. Press `Ctrl`+`Alt`+`.` to summon the main window at any time. You can change this shortcut in Settings.

Next, read [Main Window & Basics](/en/guide/basics), or go straight to [Keyboard Shortcuts](/en/guide/shortcuts).

[Windows App Runtime]: https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads
[.NET 10 Desktop Runtime]: https://dotnet.microsoft.com/download/dotnet/10.0
