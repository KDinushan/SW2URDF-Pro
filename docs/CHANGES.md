# Changes from SW2URDF 1.6.1

SW2URDF Pro is developed and modified by Kaushika Dinushan. It is a fork of
https://github.com/ros/solidworks_urdf_exporter by Stephen Brawner (MIT). Same UI and workflow as 1.6.x.
It runs next to an installed 1.6.x (own GUID, own menu item).
Log: `%USERPROFILE%\sw2urdf_logs\sw2urdf_pro.log`.

## What is different from 1.6.1
Joint direction and position (2026-12-30)
- Direction of a reference axis: SolidWorks axes have no reliable direction, 1.6.1 copied a random one. Now the joint always
  turns about the +Y side of its coordinate system (+Z, then +X, if the axis is square to Y).
- "Reverse direction" box on the joint page turns one joint the other way. It is saved with the link tree.
- Position: the joint sits on the picked axis. If the coordinate system is off the axis, the joint, mesh and mass move to
  the closest point on the axis, and the checks warn with the distance (error above 10 mm: probably the wrong axis).
- Meshes are saved in assembly coordinates and moved into the link frame by the exporter.
- Changing coordinate system, axis or type on the joint page recalculates origin, axis and mass at once.

Changing many links at once (2026-12-30)
- Tick boxes in both trees, "Tick all" and "Tick none".
- Links page: "Mesh fine", "Mesh coarse", "Copy color + material" for all ticked links. Fine links show [fine].
- Joints page: "Copy limits" (with effort and velocity) and "Copy damping + friction" from the selected joint.
- Mesh detail is remembered. 1.6.1 forgot it every time the tree was loaded.

Data loss and speed (2026-12-30)
- A link no longer loses its mass, inertia and color (or gets those of another link) when you change between the two export pages.
- Each page opens with a link or joint already selected, never with empty boxes.
- Much faster mass step: SolidWorks weighs the whole assembly once, not once or more per link. Meshes are faster too.

Other fixes (2026-12-30)
- Unticking "Mimic Other Joint" really removes the mimic.
- The last edit before "Export" is saved. Closing the export window with X asks to save.
- Package name without .SLDASM. One message at the end instead of one at the start; failed meshes are listed.
- A link without parts no longer points to a mesh file that does not exist.

Accuracy
- Joint axis can be an axis of the joint's own coordinate system: `CS +X ... CS -Z` (default `CS +Y`). Exact, no reference axis needed.
- "Assembly Origin" can be picked as a coordinate system (no feature is created).
- Automatic generation (Origin_/Axis_ features, mate-based joint detection) is off by default. If a link still uses it, you are asked first, because it changes the model.
- A deleted coordinate system or axis now stops the export with a message. 1.6.1 silently switched it to automatic generation.
- Fixed: roll/pitch/yaw was wrong when a child frame is rotated exactly +-90 deg about Y against its parent.
- Fixed: the export form rounded joint origin and axis to 5 digits (G5) and wrote the rounded values. Unedited values now keep full precision.
- Fixed: auto-generated sketches could snap to nearby geometry (AddToDB).
- Origins are no longer rounded to 0.01 mm (only 1e-12 noise is removed).
- Your "save as coordinate system" setting is restored after the STL export.

Parts and mass
- Most specific pick wins: if link A holds a sub-assembly and link B holds one part of it, that part is removed from A's mesh and mass.
- Mass via MassProperty2 (respects mass overrides). The inertia product sign is verified per link from principal moments/axes.
- Every export checks the coordinate-system transform direction against SolidWorks (COM computed two ways).

Checks before export (dialog, also in `export_report.txt` in the package)
- Joint origin vs nearest parallel hole/pin axis (OK <= 0.05 mm and 0.1 deg; error up to 2 mm off or tilted).
- Coordinate system off its reference axis (the joint is placed on the axis).
- Limits must include 0 (catches absolute SolidWorks angles), lower < upper, effort/velocity set.
- Mimic: target exists, not itself, not fixed, no chains.
- Empty links, zero mass, non-physical inertia.
- Parts in no link, parts picked for two links.
- Coordinate system or axis inside a flexible sub-assembly (SolidWorks gives the pose of the sub-assembly file).
- Total mass vs SolidWorks assembly mass.
- Joint origin in the form vs the coordinate systems (catches hand edits / model changed).

Closed loops (four-bar)
- Add one reference point per side of each closing pivot, in the top assembly, named `LOOP_<loop>__<link>`
  (two underscores before the link name). Example: `LOOP_index_bar__index_middle` and `LOOP_index_bar__index_coupler`.
- Same position: written as `type="pin"`. Different positions: `type="rod"` with the length.
- Written as `<closed_loop>` tags (standard URDF tools ignore them).

Not losing work in the property manager page
- Esc no longer closes the page.
- Closing the page any other way than the green check (red X, another command) asks: save, discard, or keep the page open.
- The link tree is stored inside the assembly file. The assembly is now saved to disk after the green check and
  right before the export starts, so a crash cannot lose the tree.

## Compatibility
- Uses the same saved configuration as 1.6.x (attribute "URDF Export Configuration (v1.4)"), so existing link trees load.
- A tree saved with the new options (`CS +Y`, `Assembly Origin`) will not be understood by 1.6.x.

## Version 2.0.0
- First public version, with an installer.
- Fixed version number (1.6.1 made a new one with every build).
- `solidworkstools.dll` is no longer needed.

## What is verified
All in SolidWorks 2025, with the test tool in `SwTest` (usage at the top of `SwTest\Program.cs`).
- 3-link finger: links, checks, meshes, joint and link pages. Mesh volumes match SolidWorks within 0.2 %, and the inertia and
  coordinate-system self-checks pass.
- 12-link hand: 0 errors, all joints 0.000 mm from their pin, a positive angle moves all four fingers the same way, mesh points
  match a SolidWorks-placed export within 0.00001 mm. Whole export about 20 s.

Not tested yet: closed loops, automatic generation, a coordinate system inside a component, and the questions on
closing a page or window (need clicks).
