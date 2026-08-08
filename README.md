# MR Manager / Execute structure

`MRAppManager` owns app behavior and controller input. `MRAppExecute` only composes the
frontend. `MRAppBootstrap` creates and connects both at runtime, so no extra Inspector
references are required.

## Frontend API

Build screens in `MRAppExecute` with:

- `CreatePanel(...)`
- `AddButton(...)`
- `AddLabel(...)`
- `Animate(...)`
- manager commands such as `CreateText()`, `BeginScan()`, `CaptureScan()`,
  `ToggleSelectedRotation()`, `ChangeSelectedAlpha()`, and `SnapSelectedToWall()`

This keeps visual layout and product behavior independent.

## Quest controls

- Right A (버튼): show/hide the contextual menu
- Right trigger: select note / press button
- Right grip: move menu or an unanchored note
- Grip + right stick Y: resize (zoom) a note
- **ROT LOCK / ROT FREE**: choose whether controller rotation affects a grabbed note
- **WALL** or right **B** while menu is closed: snap to an MRUK wall and save a spatial anchor
- **SCAN**: start document detection; reopen with A if the menu auto-hides, then choose
  촬영 or 취소

The scan capture is enabled by behavior only after a document contour is detected. Each
photo or scan creates a separate note and owns its own texture.

## Interaction feedback

- Hover, press, selection, grab, and release use separate visual states.
- The selected note keeps a persistent blue outline; hover uses a thinner cyan outline.
- Anchored notes show a `PINNED` state and cannot be manipulated.
- Scan capture remains disabled until the green document contour is valid.
- Controller interactions provide short hover/select/grab haptic pulses.
- The dock opens at 0.75 m to reduce angular size and accidental ray misses.

## Reference implementation policy

The linked GitHub projects contain old Meta SDK v62/v69 imported examples. Their scenes
are design references only. Production code must use the installed Interaction SDK 205
equivalents (`UISet`, `PointableCanvas`, `OVRComprehensiveInteractionRig`,
`PanelWithManipulators`, and `GrabFreeTransformer`) instead of copying those serialized
assets into this Unity 6 project.
