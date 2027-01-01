# Signs & Decor: rendering spike (2027-01-01, checked in game)

- Text: 3D `TextMeshPro`, font `LiberationSans SDF` (`TMP_Settings.defaultFontAsset`), `richText = false`.
  Literal `<b>` shows and the text is depth-tested.
- Material: `new Material(Shader.Find("Universal Render Pipeline/Unlit"))`, colour property `_BaseColor`.
  A material borrowed from a scenery piece (`Shader Graphs/BackgroundElements`) ignores the tint, so don't clone one.
- Unlit has no shading: give cone and block faces slightly different shades.
- Solid layer: 0 (Default), where the road colliders are. Scenery props have no colliders to copy a layer from.
