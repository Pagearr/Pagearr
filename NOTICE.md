# Third-party notices

Pagearr is licensed under [GPL-3.0-or-later](LICENSE).

## Sonarr

The web interface contains code adapted from [Sonarr](https://github.com/Sonarr/Sonarr) v5
(`develop`, commit `f8e9c8e`), licensed under
[GPL-3.0](https://github.com/Sonarr/Sonarr/blob/develop/LICENSE.md). Copyright 2010-2025 Sonarr.

| Pagearr (`frontend/src`) | Sonarr (`frontend/src`) |
| --- | --- |
| `styles/themes.css`, `styles/tokens.css` | `Styles/Themes/themes.css`, `Styles/Variables/variables.css` |
| `components/*.module.css` | `Components/Link`, `Components/Form`, `Components/Modal`, `Components/Table`, `Components/Page`, `Components/Menu`, `Components/Alert`, `Components/Label`, `Components/FieldSet` |
| `app/AppShell.*`, `app/HeaderSearch.*`, `app/navigation.ts` | `Components/Page/Header`, `Components/Page/Sidebar` |
| `features/library/*` | `Series/Index`, `Series/Details` |

Changes made in December 2026: rewritten as plain CSS and Pagearr's own React components, Sonarr's
colors replaced with Pagearr's own palette, own title font and cover style, and series and episodes replaced with books, audiobooks and podcasts.

Pagearr is a separate project. It is not affiliated with or endorsed by Sonarr, and does not use its
name or logo as its own.

## Fonts

[Inter](https://github.com/rsms/inter), [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono) and
[Literata](https://github.com/googlefonts/literata), all under the SIL Open Font License 1.1.
