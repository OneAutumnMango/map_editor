# Signs & Decor: rendering spike (2027-01-01, checked in game)

- Text: 3D `TextMeshPro`, font `LiberationSans SDF` (`TMP_Settings.defaultFontAsset`), `richText = false`.
  Literal `<b>` shows and the text is depth-tested.
- Material: `new Material(Shader.Find("Universal Render Pipeline/Unlit"))`, colour property `_BaseColor`.
  A material borrowed from a scenery piece (`Shader Graphs/BackgroundElements`) ignores the tint, so don't clone one.
- Unlit has no shading: give cone and block faces slightly different shades.
- Solid layer: 16 (RoadCombined) only (corrected after the in-game test). Cars collide with nothing else; a collider on
  layer 0 is driven through, and counts as road because 0 is in the car's `floorLayerMask` (see poc-findings.md,
  "Collision layers"). The collider takes its mesh from the MeshFilter on its own object (`sharedMesh` is stripped).
