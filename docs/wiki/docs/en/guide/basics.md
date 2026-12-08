# Main Window & Basics

The main window consists of a category sidebar, a top toolbar, and an image grid. Most everyday work can be done with drag and drop.

![MemeManager main window](/images/image-main-window.webp)

## Layout

- **Category sidebar**: **All Memes** at the top, followed by categories ordered by priority. The number in each row is the image count. The `+` button at the bottom creates a category.
- **Top toolbar**: image search, plus **Always on top**, **Edit / Done**, **Refresh**, **Mini**, and **Settings**.
- **Image grid**: shows the current category. Hover to preview, click to send, right-click for actions.

**All Memes** aggregates images from every category. If you import images while **All Memes** is selected, they go into **Uncategorized**; in a normal category view they go into the current category.

## Categories

### Create a category

- Right-click an empty area in the category sidebar and choose **Create new category**
- Click the `+` button at the bottom of the sidebar
- Press `Ctrl`+`N`

### Rename or delete

- Right-click a category and choose **Rename**, or select it and press `F2`
- Right-click a category and choose **Delete**, or press `Delete`

:::warning
Deleting a category also deletes its folder and every image inside it. This cannot be undone.
:::

The context menu also has **Open containing folder**, which opens the category folder in the data directory.

### Order and width

- Drag categories to reorder them; the order is saved in the category metadata's `Priority` field
- Drag the splitter between the sidebar and the grid to change the sidebar width; the default is 160
- If you do not need the splitter, disable **Category list splitter** in Settings, or reset the width

## Import images

Common ways to import:

- Drag one or more images into the main window
- Copy an image and press `Ctrl`+`V`
- Click **Batch import** in edit mode

A rename dialog or batch import window may appear. The rename dialog lets you edit the image name; the batch import window also lets you choose a target category and decide how duplicates are handled. Whether the dialog appears is controlled by **Show rename dialog on image import** in Settings.

![Dragging images from File Explorer in bulk](/images/800-image-import.avif)

Images are stored by content hash. Importing the same image into the same category again is detected as a duplicate and skipped. In the batch import window you can choose to overwrite the existing name. Batch imports calculate hashes and copy files in parallel, so speed depends mainly on disk performance.

Common formats such as PNG, JPG, GIF, WebP, BMP, and TIFF can be imported directly. AVIF, HEIC, and similar formats depend on the image extensions installed in Windows.

## Export images

- **Single image**: drag it to File Explorer or another app
- **Batch export**: enter edit mode, select images, click **Batch export**, then choose a target folder
- **Original file**: right-click an image and choose **Open containing folder**

Batch export copies images; it does not move or delete the originals in the data directory.

## Send memes

There are three common ways:

1. **Click an image**: the image is copied to the clipboard and pasted into the currently focused input box. Focus the chat input first.
2. **Drag an image**: drop it on the chat input. Enable **StorageFile drag support (drag out as file)** in Settings (on by default) so GIFs are dragged as files and keep their animation.
3. **Right-click and copy**: choose **Copy**, then paste manually into the target input.

![Dragging an image into a chat window](/images/drag-action.avif)

:::tip
Click-to-send depends on the target input having focus. If nothing happens, click the input once and try again, or use drag and drop or copy.
:::

## Image context menu

The image context menu contains:

- Open (with the default image viewer)
- Open containing folder
- Copy
- Multi-select
- Rename
- Move to another category
- Delete

In edit mode you can select multiple images and move or delete them in batches.

## Preview and search

- **Hover preview**: after 500 ms by default, a popup shows the full image and title. Right-clicking the image or closing the window dismisses it. You can change the delay and maximum preview resolution in Settings; the default maximum is 640 × 480.
- **Image search**: searches the `Title` field of images in the current category only. It supports fuzzy matching, Chinese pinyin, and initials. Press `Ctrl`+`F` to focus it.
- **Category search**: filters only the normal category list on the left; it does not affect **All Memes** or the image grid. Press `Ctrl`+`Shift`+`F` to focus it (left `Shift`).
- Renaming an image only changes the `Title` in metadata, not the file name on disk. Search and preview both use `Title`.

![Fuzzy search and hover preview](/images/image-fuzzy-search.webp)

## Tray and single instance

- Closing the main window hides it to the system tray; the app keeps running
- The tray menu provides **Show main window**, **Settings**, **Restart**, **Switch window mode**, and **Exit**
- Launching the app again does not start a second instance; it brings up the running window
- **Always on top** applies only to the current session; it resets after a restart

To exit completely, use **Exit** in the tray menu or **Exit program** in Settings.
