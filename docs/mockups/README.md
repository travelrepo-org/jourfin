# UI mockups

Static HTML boards of the Jourfin desktop UI, 1440 × 900 each, as discussed on 15 Nov 2026. They are
design references for `docs/JOURFIN_UX.md`, not application code: open any `*.dc.html` in a browser
(the `support.js` reference and the `x-dc`/`helmet` wrappers belong to the design tool and are harmless
when missing). The same boards live in a private claude.ai Design artifact
(https://claude.ai/artifact/KLnRcipVXJxBhcE6DvFQ5x); this folder is the copy the implementing agent reads.

| Board | Shows |
| --- | --- |
| `Start.dc.html` | Start screen: project library, new project, the bar after `--from-trip` |
| `Main.dc.html` | Shell with the Photos library; the bell's "Things to check / Working" flyout open |
| `Import.dc.html` | Import browser over all sources with filters |
| `Timeline.dc.html` | Timeline with Plan / Tracks / Photos lanes, day map, camera calibration |
| `Storyboard.dc.html` | Chapters with chosen and suggested photos |
| `Editor.dc.html`, `EditorDark.dc.html` | Page editor, light and dark; media tray and filmstrip at the bottom |
| `Calendar.dc.html` | Calendar month page and month strip |
| `Produce.dc.html` | Outputs page with the export dialog |
| `About.dc.html` | About dialog in Jourfold's layout |
| `Free.dc.html` | Free order: a project without trip or times |
| `Logos.dc.html` | The eight mark candidates, the chosen one, the kind marks |

Photos are flat colour placeholders. Chrome measurements that matter: sidebar 236 px, inspector 384 px,
two-line header, toolbar row on the app background, tokens and type as `docs/BRAND.md`.
