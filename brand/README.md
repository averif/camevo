# Camevo visual identity

![Camevo on light and dark backgrounds with Windows icon samples](Preview.png)

The chameleon faces forward with a small smile. Three white breaks divide its
outer curl into four sections, referencing the conversion wheel. The plum inner
coil keeps the silhouette readable on a light background.

## Use

- Use Camevo-on-Light.svg on paper or light surfaces and Camevo-on-Dark.svg
  on charcoal. The lettering is drawn as paths and needs no installed font.
- Use the symbol alone for compact controls and icons. Keep the horizontal
  logo at least 112 px wide. Allow clear space of a quarter of the symbol
  height around a standalone logo. Do not stretch, recolor or add shadows.
- Use Camevo.ico for Windows. It includes transparent frames at 16, 20, 24,
  32, 40, 48, 64, 96, 128 and 256 px. Icon.png, StoreLogo.png and Tile.png
  are the 44, 50 and 150 px Store manifest assets.
- Use DM Sans for website copy and the system typeface for Windows UI.

## Palette

| Role | Color |
| --- | --- |
| Amber | #FFAE00 |
| Tangerine | #FF5411 |
| Vermilion | #E82319 |
| Raspberry | #B80048 |
| Plum | #69074E |
| Charcoal | #211F1D |
| Paper | #FCFBF8 |

## Production

Camevo.svg and Wordmark.svg are the editable masters. The production paths
were drawn from an imagegen concept. The website and app use checked-in
exports. To regenerate after editing either master, run these commands
from the repository root.

~~~sh
npm ci --prefix brand --ignore-scripts
npm run build --prefix brand
~~~
