# Edit Mode & Batch Actions

Edit mode is for organizing images in batches: multi-select, rename, move, delete, and reorder.

![Edit mode](/images/image-edit-mode.webp)

## Enter and exit

Ways to enter edit mode:

- Click **Edit** in the toolbar
- Press `Ctrl`+`E`
- Hold `Shift` and click an image in normal mode
- Press `Ctrl`+`A` (enters edit mode and selects all images in the current category)
- Right-click an image and choose **Multi-select**

Ways to exit:

- Press `Esc`
- Click **Done**

## Multi-select

The default is checkbox-style selection:

- Click an image to toggle its selection
- `Ctrl`+click to invert the selection
- `Shift` selection and inversion have some limitations

Enable **Explorer-style multi-select mode** in Settings to use:

- Click to select one image
- `Ctrl`+click to add or remove individual images
- `Shift`+click to select or deselect a range

`Ctrl`+`A` selects or deselects all images. The **Select all** button at the bottom does the same.

## Batch action bar

In edit mode, a bar appears at the bottom:

- **Select all**: select every image in the current category
- **Batch import**: choose multiple images to import
- **Batch export**: export selected images to a folder
- **Batch rename**: edit each image name in a dialog
- **Batch move**: move selected images to a target category; you can also create a new category
- **Delete**: delete selected images after confirmation

`Delete` deletes the selected images; it does nothing when nothing is selected. `F2` runs batch rename on the selected images.

### Batch import

![Batch import window](/images/image-batch-import.webp)

The batch import window groups items into duplicates and new items. You can edit each name, choose a target category, run OCR, and choose whether to overwrite or skip duplicates.

### Batch rename

![Batch rename window](/images/image-batch-rename.webp)

Batch rename supports per-image renaming and OCR. It only changes the `Title` in metadata, not the file name on disk.

## Drag and drop

Edit mode supports the full drag and drop workflow:

- Drag one or more images to a new position to reorder them; the selection is inserted at the drop position
- Drag selected images onto a category on the left to move them there
- You can also drag images onto a category outside edit mode
- Categories themselves can be dragged to reorder

## Batch move and duplicates

![Batch move window](/images/image-batch-move.webp)

Batch move moves selected images to a target category. Its dialog groups items into duplicates and new items and supports per-image renaming, OCR, category selection, and move policy.

If the target category already contains the same image, the batch move dialog lets you choose:

- Skip or overwrite the name of the duplicate in the target category
- Keep or remove the duplicate in the source category (keep by default)

You can change the default in **Default batch move policy** in Settings, and switch it temporarily in the batch move dialog.
