# OCR Naming

MemeManager includes local OCR powered by [Sdcb.SimdPaddleOCR](https://github.com/sdcb/SimdPaddleOCR) with the lightweight Chinese model `ChineseV6Tiny`. Recognition runs entirely on your machine and does not require a network connection.

## Where OCR is used

- Automatically recognize text and fill in the name when a single image is imported and the rename dialog appears
- Click **OCR and fill** in the rename dialog
- Click **OCR selected** in the batch import, batch rename, or batch move window, or **OCR** on an individual image

**Use OCR automatically when importing images** is enabled by default. If you turn it off, you can still trigger OCR manually in the rename or batch dialogs.

## Tips

- OCR works best on screenshots, subtitle images, and chat logs with clear text; purely graphical memes have no text to recognize
- If the result is not what you want, adjust **Default OCR post-processing rules** in Settings
- During batch import, run OCR on selected images first, then review or edit each name

## Post-processing rules

Settings provides the following rules. All are off by default:

| Rule | Effect |
| --- | --- |
| Remove all spaces | Delete spaces from OCR output |
| Remove English punctuation | Delete English punctuation |
| Remove Chinese punctuation | Delete Chinese punctuation |
| Remove English letters | Delete English letters, upper and lower case |
| Remove digits | Delete Arabic numerals |

Rules are applied in order. Enabling too many can wipe out the entire result, so turn on only what you need.

## Performance

- Measured throughput is about 25 - 30 images per second, depending on CPU and image size
- Loading the model adds roughly 200 MB of working set; the model is not loaded when OCR is unused
- **Efficiency mode (EcoQoS)** in Settings reduces CPU usage and power draw during background OCR and imports without affecting UI responsiveness
