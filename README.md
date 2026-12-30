# SW2URDF Pro - SolidWorks to URDF exporter

SW2URDF Pro is a SolidWorks 2025 add-in that converts an assembly into a complete URDF robot package: links, joints, masses,
inertias, meshes and launch files. It is made for robots where accuracy matters, such as multi-finger hands and arms with
many small joints.

**Developed and modified by [Kaushika Dinushan](https://github.com/KDinushan).**
Based on [SW2URDF 1.6.1](https://github.com/ros/solidworks_urdf_exporter) by Stephen Brawner. See [Credits](#credits).

## Why this project exists

A simulation is only as good as its robot model. A joint axis that is off by a few millimeters, or a link with zero mass,
can make a simulated robot move incorrectly or become unstable. Such errors are hard to see in the exported files.

I met these problems while exporting a multi-finger robotic hand with the original exporter. Correcting the URDF by hand after
every design change was slow and led to new mistakes, so I fixed the causes in the exporter itself.

| Problem in SW2URDF 1.6.1 | Solution in SW2URDF Pro |
|---|---|
| Joint axes could point in a random direction, so similar joints turned opposite ways | The direction always follows the joint's own coordinate system |
| A joint was shifted when its coordinate system was not exactly on the axis | The joint is placed exactly on the selected axis |
| Links could lose their mass, inertia and color, or get the values of another link | Values are only saved to the link they belong to |
| Large assemblies exported slowly, because the full assembly was weighed again for each link | The assembly is weighed once. A 12-link hand exports in about 20 seconds |
| Modeling mistakes were only found later, in the simulation | Axes, limits, masses and missing parts are checked before export, with a saved report |
| Mesh and joint settings had to be changed one link at a time | Settings can be applied to many links at once |

The basic workflow is the same as in the original exporter, and link trees saved with SW2URDF 1.6.x load without changes.

## More features
- **Closed loops (four-bar linkages)** are written as `<closed_loop>` tags from reference points. Standard URDF tools ignore this tag.
- **Safer editing:** Esc no longer closes the page and discards the link tree.

All changes and details: [docs/CHANGES.md](docs/CHANGES.md).

## Install
1. Download `SW2URDF_Pro_Setup_x.y.z.exe` from [Releases](https://github.com/KDinushan/SW2URDF-Pro/releases/latest).
2. Close SolidWorks and run the setup. It needs administrator rights.
   The setup is not code-signed, so Windows may show "Windows protected your PC": click **More info > Run anyway**.
3. Start SolidWorks, open an assembly, choose **Tools > Export as URDF (Pro)**.

If the menu item is missing: Tools > Add-Ins, tick **SW2URDF Pro** on both sides.

Needs Windows 10 or 11 (64-bit) and SolidWorks 2025. Newer versions should work but are not tested.
It can be installed next to the original SW2URDF; untick the old one in Tools > Add-Ins while you use this one.
Remove it in Windows Settings > Apps.

## Use
1. In the assembly, make one coordinate system per joint, on the joint axis. **+Y is the turning axis** by default.
2. Tools > Export as URDF (Pro). Build the link tree: for every link pick its parts, its coordinate system and joint type.
3. Press **Preview and Export**. Set the joint limits, check the links, then export.
4. Read the check list. Errors (wrong axis, limits without 0, empty links, forgotten parts) are shown before anything is written.
   The same list is saved in the package as `export_report.txt`.

The basic workflow is the same as in the original exporter: [ROS wiki tutorials](http://wiki.ros.org/sw_urdf_exporter/Tutorials).
Link trees saved with SW2URDF 1.6.x load without changes.

## What is better than in 1.6.1
- **Joint axes:** no random direction, no offset. The joint sits exactly on the picked axis.
- **No lost data:** masses, colors and mesh settings stay with their link. Esc no longer throws the link tree away.
- **Speed:** SolidWorks weighs the assembly once, not once or more per link. A 12-link hand exports in about 20 s.
- **Checks before export**, with a report file.
- **Many links at once:** mesh detail, material, limits, damping.
- **Closed loops (four-bar linkages)** as `<closed_loop>` tags from reference points. Standard URDF tools ignore this tag.

All changes and details: [docs/CHANGES.md](docs/CHANGES.md).

## Limits
- Not fully tested: closed loops, automatic generation of axes and coordinate systems, coordinate systems inside a sub-assembly.
- Always look at the exported robot in a viewer before you use it in a simulation.

Found a problem? Open an [issue](https://github.com/KDinushan/SW2URDF-Pro/issues) and add `export_report.txt` and the log
`%USERPROFILE%\sw2urdf_logs\sw2urdf_pro.log`. Both can contain file and part names of your model.

## Build from source
Needs SolidWorks 2025 and the [.NET SDK](https://dotnet.microsoft.com/download) (Visual Studio is not needed).

| File | What it does |
|---|---|
| `build.bat` | Builds the add-in |
| `register.bat`, `unregister.bat` | Adds or removes your own build in SolidWorks (run as administrator) |
| `build_installer.bat` | Builds the setup file (also needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)) |

| Folder | Content |
|---|---|
| `SW2URDF` | The add-in. New code: `URDFExport/ExportPro.cs`, `URDFExport/ProFrames.cs`, `UI/*Pro*.cs` |
| `SwTest` | Test tool that drives a real SolidWorks. Usage at the top of `Program.cs` |
| `INSTALL` | Installer script |
| `examples` | Example assemblies of the original project |
| `TestRunner`, `SW2URDF/Test` | Tests of the original project. Not part of the build and not updated |

The first commit is the unchanged source of SW2URDF 1.6.1, so every change made here is visible in the history.

## Credits
- **Kaushika Dinushan**: author of this version, development and modifications.
- **Stephen Brawner**: author of the original [SW2URDF](https://github.com/ros/solidworks_urdf_exporter).
  Past supporters named by the original project: PickNik Consulting, Verb Surgical, Open Robotics, Willow Garage.
- Libraries: Apache log4net, CsvHelper, Math.NET Numerics. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## License
[MIT](LICENSE), the same license as the original.
SOLIDWORKS is a trademark of Dassault Systemes. This project is not affiliated with Dassault Systemes or Open Robotics.
