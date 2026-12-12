# SketchLab

Immersive VR application for visualizing and customizing an apartment floor plan at 1:1 scale, built for MAC0623 – 3D Interaction in Mixed Realities (IME-USP, 2026).
Team: Lucas Antonio P. dos Santos and Fernando Ramos Takara.

In SketchLab you walk through the apartment at true scale, move furniture, raise, lower or remove masonry walls (structural walls are locked), and change the date and time to see where real sunlight falls. Undo, redo and "restore original" let you compare before and after.

## Requirements

- **Unity 6000.6.7f1** (Unity 6), with the **Android Build Support** module (OpenJDK, Android SDK and NDK).
- **HTC Vive Focus** headset (Android, standalone), with developer mode enabled and a USB cable.
- **Packages:** resolved automatically from `Packages/manifest.json` on first open. The VIVE OpenXR plugin comes from the scoped registry `https://npm-registry.vive.com` (scope `com.htc.upm`), already declared in the manifest. Main packages:
  - URP 17.6
  - XR Interaction Toolkit 3.6.1
  - OpenXR 1.18
  - VIVE OpenXR 2.2.0
  - Input System

## Opening and running in the editor

1. Open the project folder in Unity Hub with Unity 6000.6.7f1. The first import takes several minutes, because the `Library/` folder is not included.
2. `Assets/Scenes/SampleScene.unity` opens automatically on first load (via `Assets/Editor/OpenMainSceneOnLoad.cs`); if it does not, open it manually.
3. Choose how to test:
   - **Without a headset:** enable the XR Interaction Simulator (Project Settings > XR Plug-in Management > XR Interaction Toolkit > Use XR Interaction Simulator in scenes) and press Play.
   - **With a headset streaming to the PC:** select the OpenXR runtime of your streaming software (e.g. SteamVR / VIVE Streaming) and press Play.

## Building and installing on the HTC Vive Focus

1. **File > Build Profiles > Android > Switch Platform.**
2. **Project Settings > XR Plug-in Management > Android tab:** check that **OpenXR** and the **VIVE XR Support** feature group are enabled, with the **VIVE Focus 3 controller** interaction profile (already configured in this repository).
3. **Check the Player settings** (already set in the project):
   - Minimum API Level 32;
   - IL2CPP, ARM64;
   - custom launcher manifest at `Assets/Plugins/Android/LauncherManifest.xml`. It resolves the content-provider conflict between the VIVE and Unity OpenXR loaders, so keep it.
4. Connect the headset over USB, allow USB debugging inside the headset, and confirm `adb devices` lists it.
5. **Build And Run.** Alternatively, build the APK and run `adb install -r SketchLab.apk`. The app appears in the headset's library.

## Controls

| Hand | Input | Action |
| --- | --- | --- |
| Right | Joystick | Teleport (pillar shows the landing spot) |
| Right | Trigger (half / full) | Point with the laser / grab furniture or a masonry wall |
| Right | Move controller (holding furniture) | Move it along the floor |
| Right | Twist wrist (holding furniture) | Rotate it |
| Right | Push / pull (holding a masonry wall) | Change the wall height (5 cm steps, up to the ceiling) |
| Right | Hold A for 1 s on a masonry wall | Remove the wall |
| Left | Joystick left / right | Time of day (15 min steps, hold to speed up) |
| Left | Joystick up / down | Date (7-day steps) |
| Left | Y | Undo |
| Left | Hold Y for 1.5 s | Restore the original plan (undoable) |
| Left | X | Redo |
| Left | Hold grip | Highlight structural walls |

Structural walls cannot be edited. Aiming at one shows a red laser, a padlock and a short vibration.

## Project structure

```
Assets/
  Scripts/      runtime code
    User.cs             selection, laser, furniture and wall manipulation, structural lock
    UndoManager.cs      undo / redo / restore original (command pattern)
    WallRemover.cs      hold-A wall removal
    WallInfo.cs         structural vs. masonry classification
    CeilingWalls.cs     fixed ceiling, wall heights in meters
    SunController.cs    NOAA solar position from latitude, longitude, date and time
    SkyController.cs    procedural sky, ambient light, moon, night lights
    WristClock.cs       date/time readout above the left wrist
    StatusToast.cs, StructuralLegend.cs
    WallGroup.cs        legacy, not used in the scene
  Editor/       tools under the menu Tools > MAC0693, used to prepare the imported model
    MoveableNormalizer.cs, MakeMoveable.cs, WallSplitter.cs, WallCutter.cs, WallGapFiller.cs, CeilingTool.cs
  Models/       apartment model (apartment_3d_floor_plan.fbx)
  Scenes/       SampleScene.unity (main scene)
```

## Configuration

- **Location and orientation:** on the `Directional Light`, the **Sun Controller** component holds the latitude, longitude, UTC offset and `northOffset`. Defaults are Tatuapé, São Paulo: −23.54, −46.576, UTC−3.
- **Wall types:** set per wall with the **Wall Info** component, or via **Tools > MAC0693 > Paredes > Marcar como Estrutural / Alvenaria**.
- **Making an object movable:** select it and run **Tools > MAC0693 > Tornar Selecionados Móveis**.
