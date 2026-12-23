# Camevo visual identity

![Camevo on light and dark backgrounds with Windows icon samples](Preview.png)

The original landing-page wheel uses eight rounded orange segments set
45 degrees apart. The standalone mark uses transparent gaps between
segments so the wheel reads on light and dark backgrounds.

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
| Orange | #F45B25 |
| Charcoal | #211F1D |
| Paper | #FCFBF8 |

## Production

Camevo.svg and Wordmark.svg are the editable masters. The landing page
uses the original CSS wheel and DM Sans lettering. The app, favicon and
Store package use the exported wheel. To regenerate the assets, run these
commands from the repository root.

~~~sh
npm ci --prefix brand --ignore-scripts
npm run build --prefix brand
~~~
