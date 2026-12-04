# Component reference

Generated from the component registry (`skiamator components` prints the same list, `skiamator schema` prints JSON Schema).
Props are written in camelCase in YAML. Colours accept theme tokens such as `$primary` or `$navy/40`.

## Scenes

### CallToAction

Closing scene: logo, headline, a call-to-action button that a cursor clicks, and the website address.

Category: brand. Default length: 5.5s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `lines` | list of String | `["Make something.","Make it move."]` | Headline lines. |
| `highlight` | list of Int32 | `[1]` | Indexes of lines in the accent colour. |
| `button` | text | `"Get started"` | Button label. |
| `url` | text | `"example.com"` | Website shown under the button. |
| `showLogo` | bool | `true` | Show the logo above the headline. |
| `cursor` | bool | `true` | Animate a cursor clicking the button. |
| `dark` | bool | `false` | Light text for dark backgrounds. |

### LogoReveal

Brand opener: the logo mark pops in, the wordmark letters rise one by one, then the tagline appears word by word.

Category: brand. Default length: 4.6s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `tagline` | text | `"Write. Render. Share."` | Tagline under the logo. Full stops are drawn in the accent colour. |
| `subtitle` | text | `"Document-first motion graphics"` | Small uppercase line under the tagline. |
| `dark` | bool | `true` | Light logo for dark backgrounds. |
| `logoHeight` | number | `230` | Logo height. |

### Placeholder

Shown when a scene has no valid component yet.

Category: general. Default length: 5s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `message` | text | `"Placeholder"` | Message to show. |

### BulletReveal

A title with a short list revealed item by item, each with a check badge.

Category: text. Default length: 4.8s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `title` | text | `"Why it matters"` | Heading above the list. |
| `items` | list of String | `["First point","Second point","Third point"]` | List items (keep them short). |
| `stagger` | number | `0.45` | Seconds between items. |
| `dark` | bool | `false` | Use light text for dark backgrounds. |

### Statement

Kinetic headline: lines of large text rise in word by word, with chosen lines in the brand accent colour. Optional eyebrow above and body below.

Category: text. Default length: 3.8s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `eyebrow` | text | `` | Small uppercase label above the headline. |
| `lines` | list of String | `["Say one thing.","Say it clearly."]` | Headline lines, each on its own row. |
| `highlight` | list of Int32 | `[1]` | Indexes of lines drawn in the accent colour (0-based). Empty for none. |
| `body` | text | `` | Optional supporting sentence under the headline. |
| `size` | number | `104` | Headline size. |
| `align` | center \| left | `0` | Layout alignment. |
| `dark` | bool | `false` | Use light text for dark backgrounds. |
| `accent` | text | `"$primary"` | Accent colour for highlighted lines. |

### TitleCard

Simple centred title with an optional subtitle. Fades in and settles.

Category: text. Default length: 3s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `title` | text | `"Title"` | Main title. |
| `subtitle` | text | `` | Optional subtitle. |
| `size` | number | `120` | Title size. |
| `color` | text | `"$ink"` | Title colour. |
| `subtitleColor` | text | `"$body"` | Subtitle colour. |

## Backgrounds

### AuroraBackground

Dark navy background with a slow shader-driven aurora (SkSL). Good for intros, outros and statements.

Category: background. Default length: 10s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `base` | text | `"$navyDeep"` | Base colour. |
| `tint1` | text | `"$primary"` | Main aurora colour. |
| `tint2` | text | `"$purple"` | Secondary aurora colour. |
| `intensity` | number | `0.75` | Aurora strength from 0 to 1. |
| `speed` | number | `1` | Animation speed (1 = default). |
| `dots` | bool | `true` | Overlay the brand dot grid. |

### FlowField

Procedural flow-field lines: particles drift along a curl-noise field leaving soft trails. Fully deterministic.

Category: background. Default length: 10s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `count` | int | `650` | Number of particles. |
| `color` | text | `"$primary/55"` | Line colour. |
| `color2` | text | `"$purple/40"` | Second line colour, mixed in randomly. |
| `width` | number | `1.6` | Line width. |
| `speed` | number | `70` | Flow speed in units per second. |
| `scale` | number | `0.0016` | Noise scale: smaller values give broader, calmer swirls. |
| `life` | number | `4.5` | Particle lifetime in seconds. |
| `trail` | int | `26` | Trail length in steps. |
| `opacity` | number | `1` | Overall opacity from 0 to 1. |
| `fill` | text | `` | Fill the frame with a background colour first (empty for transparent). |

### SoftBackground

Light brand background: soft drifting colour glows and a gently pulsing dot grid.

Category: background. Default length: 10s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `base` | text | `"$bg"` | Base fill colour. |
| `glow1` | text | `"$primarySoft"` | First glow colour. |
| `glow2` | text | `"$purpleSoft"` | Second glow colour. |
| `dots` | bool | `true` | Draw the dot grid. |
| `dotColor` | text | `"$primary/14"` | Dot colour (use an alpha suffix such as /10). |
| `dotSpacing` | number | `38` | Spacing of the dot grid. |
| `drift` | number | `1` | How fast the glows drift (1 = default). |

### SolidBackground

A flat colour or two-colour vertical gradient.

Category: background. Default length: 5s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `color` | text | `"$bg"` | Top colour. |
| `color2` | text | `` | Optional bottom colour for a gradient. |

## Overlays

### ProgressLine

Thin progress bar along the bottom edge for the whole video.

Category: overlay. Default length: 5s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `color` | text | `"$primary"` | Bar colour. |
| `thickness` | number | `5` | Bar thickness. |

### Watermark

Small logo in a corner for the whole video.

Category: overlay. Default length: 5s.

| Prop | Type | Default | Description |
|---|---|---|---|
| `corner` | text | `"bottomRight"` | Corner: topLeft, topRight, bottomLeft, bottomRight. |
| `color` | text | `"$navy/55"` | Logo colour. |
| `height` | number | `34` | Logo height. |
