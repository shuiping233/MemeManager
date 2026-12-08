# Data & Backup

MemeManager keeps settings, images, metadata, and logs in separate locations. Once you know where they are, backup and migration are straightforward.

## Default locations

| Content | Default path |
| --- | --- |
| Settings | `%LOCALAPPDATA%\MemeManager\config.json` |
| Data directory | `%USERPROFILE%\Pictures\MeMeManagerData` |
| Logs | `<data directory>\log` |
| Drag-out cache | Shadow copies in the system temp folder; open or clear them from Settings |

If the system Pictures library is unavailable, the data directory falls back to `%LOCALAPPDATA%`. You can change the data directory in Settings.

:::warning
Changing **Meme storage path** only switches where the app reads from. It does not move existing files. Copy the data directory manually before migrating.
:::

## Directory layout

```text
├── .metadata.json
├── Default
│   ├── .metadata.json
│   ├── 34c03106eddb4f358348e234cb1860a690d2a78769927292cac05b018b1331cf.jpg
│   └── ffef5d8cc2467225014781964100beb122acca20afcd40ead270c1a76b0b1ede.png
├── log
│   ├── crash.log
│   └── debug.log
└── test
    ├── .metadata.json
    ├── 25a1afb13214ef965f5c086f3daa6ff75d16287824075331cb6bdd1a47dccf9c.gif
    └── fa779d7d485fae8366d53e102ded5258131378eb02b95175c813b018748a570c.jpg
```

- The `.metadata.json` at the data directory root records the category list and category priority
- Each category is a folder whose name is the category name
- The `.metadata.json` inside a category folder records image titles, tags, and priority
- Image files are stored as `sha256` + the original extension

## Metadata

Category metadata example:

```json
{
    "Categories": {
        "Owl": {
            "Priority": 2
        },
        "test": {
            "Priority": 1
        }
    }
}
```

Image metadata example:

```json
{
    "Items": {
        "64e9e9e7a967517f711410628a3c8746906f94985e5989589153030d08bc230e.jpg": {
            "Title": "Owl Image 1",
            "Tags": [],
            "Priority": 2
        },
        "e3ebf937c2ddae3376c11db6b31f5c0b5ef2a6c4826faf1f87ed260ae19aedec.webp": {
            "Title": "Snipaste_2026-07-11_16-00-51",
            "Tags": [],
            "Priority": 1
        }
    }
}
```

- Higher `Priority` values appear first. Drag-reordering updates this field
- `Title` is the name used for display and search. Renaming an image changes only this field
- `Tags` is reserved for future use and has no editing UI yet

Exit the app and make a backup before editing metadata manually. Invalid JSON can make the corresponding category metadata unreadable.

## Image naming and duplicates

On import, images are copied into the data directory and renamed to `sha256` + the original extension. As a result:

- Renaming in the app does not change the file name on disk
- Importing the same image into the same category again is detected and skipped
- The same content with a different extension is treated as a different file

## Logs

- `debug.log`: normal runtime log, written only when **Save log file** is enabled. It is cleared and restarted after 5 MB
- `crash.log`: special log produced after a crash

When reporting a problem, include `crash.log` or the relevant part of `debug.log`.

## Backup and migration

To back up:

1. Exit completely from the tray menu
2. Copy the entire data directory to a backup location
3. To keep settings, also copy `%LOCALAPPDATA%\MemeManager\config.json`

To restore or migrate:

1. Exit the app
2. Copy the backed-up data directory to the target location
3. Launch the app and point **Meme storage path** to that directory
4. If the path is unavailable, the app falls back to the default data directory

Copying the data directory preserves categories, images, titles, and ordering. `config.json` mainly stores window, theme, shortcut, and other app settings.
