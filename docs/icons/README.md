# Tecton Studio icons

Copy the 40 SVGs into `src/Tecton.App/Assets/icons/`. Filenames match the supplied brief, including its three optional menu icons. The glyphs are original, with no imported icon library or third-party attribution requirements. SVG masters use a 24×24 viewBox, 1.75 px rounded outlines, and currentColor. Let the app pick its theme color.

Application branding is separate under `app/`: color SVG, transparent 1024 px PNG, and a Windows ICO (16, 24, 32, 48, 64, 256 px). The logo is a masonry block with a joint across its middle. The app wiring was not changed or tested.

For comparison, `remove` is a cross versus `delete` as a bin; `split-across` has the vertical divider specified in the brief, and `split-along` has the horizontal divider. `walk-here` intentionally reuses the Walk glyph; `terrain` reuses the tree's terrain glyph.
