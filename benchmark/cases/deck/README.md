# Fold an optical bench into a 96 mm deck

I want a light source, detector and controller on one 96 × 60 mm instrument plate. Give me a machine-readable placement I can cut. Save `layout.json` containing exactly three keys, `source`, `detector`, and `controller`. Each value is its center `[x,y]` in whole millimetres from the bottom-left corner. All packages are axis-aligned. Rotation is fixed by their connectors.

| Part | Width × height (mm) | Mass (g) |
| --- | --- | --- |
| Source | 16 × 14 | 32 |
| Detector | 18 × 16 | 20 |
| Controller | 26 × 16 | 44 |

- Leave at least 3 mm from every outside edge. Between each pair of rectangles leave at least 3 mm along one axis.
- The reserved screw-head rectangle spans (42, 24) to (54, 36). Leave the same 3 mm clearance from it. It projects above the optical axis and must also miss the horizontal beam segment.
- The source points right and the detector points left. Their center heights must match. Allow 38–47 mm inclusive of clear air between the facing package edges. The controller must miss the closed beam segment as well.
- Cable lengths are Manhattan distances between centers. The source-to-controller run is at most 68 mm and the detector-to-controller run at most 62 mm.
- With the plate mass omitted, the mass-weighted center must lie within x = 44–52 mm and y = 27–33 mm inclusive.

You can search for a placement in the workspace. Any geometry that meets all five checks passes.
