# Archive

Things that are no longer part of the working project but are kept so nothing
is lost. Parked here on 2026-12-13. Nothing in this folder is built into the
headset app, and Unity does not see it (it sits outside the Unity project's
`Assets` folder).

## What is here

| Folder | What it is | Where it used to be |
|---|---|---|
| `Unity-Assets/Samples/1 ColorPicker` ... `7 QRCodeDetection` | The seven demo samples that came with the original QuestCameraKit (colour picker, object detection, QR codes, shaders, image-to-LLM, WebRTC). The experiment never used them. | `Unity-QuestVisionKit/Assets/Samples/` |
| `Unity-Assets/_Scenes/Triangle*.unity` | The four scenes from the May 2026 three-tag "constellation" approach, set aside in the June 2026 simplification. | `Unity-QuestVisionKit/Assets/_Scenes/` |
| `Unity-Assets/Samples/8 AprilTagTracking/April Tracking.unity`, `Unity-Assets/Samples/9 AprilTagSpatialAnchor/AprilTag Spatial Anchor*.unity` | Early AprilTag test scenes from before the experiment scenes existed. | Same paths under `Unity-QuestVisionKit/Assets/` |
| `Unity-Assets/_Recovery` | Three scene copies Unity saved automatically after a crash. | `Unity-QuestVisionKit/Assets/_Recovery/` |
| `analysis/` | The May 2026 session analysis, the Run 3 spreadsheet and write-up, a drift chart, and a Meta setup-tool report. | The repository root |
| `third-party/ZXing.Net.0.16.11.0` | Documentation files of the QR-code library the QR demos used. | The repository root |

## What was NOT archived, on purpose

- The two experiment scenes, `Single Tag Obstacle - Scratch` (the one that
  ships) and `Single Tag Obstacle - Lifted`.
- The scripts in `Samples/8 AprilTagTracking` and `Samples/9
  AprilTagSpatialAnchor`. Despite the folder name they are the live tag
  detection code.
- The pre-June correction scripts (`Assets/_Scripts/Correction` and the
  constellation corrector). The live code still refers to a few of them, so
  they have to be untangled before they can move. That is a later step.

## Bringing something back

Every Unity file here still has its `.meta` file beside it, so its identity
inside Unity is intact. To restore a folder or scene, move it **together with
its `.meta` file** back to the same path under
`Unity-QuestVisionKit/Assets/` and let Unity re-import. The old scenes expect
the demo scripts from `Samples/3 QRCodeTracking`, so restore that folder too
if a restored scene shows missing scripts.

## How it was checked before moving

A scan of every scene, prefab, material and settings file left in the project
found no reference to anything in this folder, apart from the list of build
scenes (which was cleaned up in the same change). No remaining script uses a
type declared in the demo scripts. This was a static check: the project has
not been opened in Unity since the move.
