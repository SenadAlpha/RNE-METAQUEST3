**생각보다 구림. 근데 코드가 이렇게 긴 이유는 MR anchoring 기반 camera 연동과 다른것들 tutorial 보고 막 난리떠느라 늘어남... 최적화 안되어있음!**
**UI도 구림. 이게 제일 큰 문제**

# MR Manager / Execute structure

`MRAppManager` -> 전체적으로 하는거
`MRAppExecute` 프론트엔드
`MRAppBootstrap` -> connect

## Frontend API

- `CreatePanel(...)`
- `AddButton(...)`
- `AddLabel(...)`
- `Animate(...)`
- manager commands such as `CreateText()`, `BeginScan()`, `CaptureScan()`,
  `ToggleSelectedRotation()`, `ChangeSelectedAlpha()`, and `SnapSelectedToWall()`

## Quest controls

- Right A (버튼): show/hide the contextual menu
- Right trigger: select note / press button
- Right grip: move menu or an unanchored note
- Grip + right stick Y: resize (zoom) a note
- **ROT LOCK / ROT FREE**: choose whether controller rotation affects a grabbed note
- **WALL** or right **B** while menu is closed: snap to an MRUK wall and save a spatial anchor
- **SCAN**: start document detection; reopen with A if the menu auto-hides, then choose
  촬영 or 취소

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
(출처: github project-
https://github.com/immersive-insiders/StarterProject_MetaSDK_URP
https://github.com/dilmerv/InteractionSDKSamples
https://github.com/oculus-samples/Unity-InteractionSDK-Samples?tab=readme-ov-file
)
