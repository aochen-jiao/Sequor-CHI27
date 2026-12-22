# Sequor

## Requirements

- Two Meta Quest 3 headsets with controllers
- Unity `6000.3.9f1` with Android Build Support
- Meta XR All-in-One SDK `83.0.0`
- OpenXR Plugin `1.16.1`, Unity OpenXR Meta `2.4.0` and Unity UI `2.0.0`
- [OpenCV for Unity](https://assetstore.unity.com/packages/tools/integration/opencv-for-unity-21088) `3.0.3` — **purchase and import separately**
- [Photon Fusion](https://doc.photonengine.com/fusion/v2/getting-started/sdk-download) `2.0.12` and your own Fusion App ID

## Installation

1. Create a Unity Android project. Install the dependencies above and merge this repository's `Assets/` into your project's `Assets/`.
2. Add a Meta XR rig with controller input, a camera tagged `MainCamera` and `PassthroughCameraAccess`. Request `horizonos.permission.HEADSET_CAMERA`.
3. Add `ChArUcoTrackingAppCoordinator`. Assign `ChArUcoMarkerTracking`, `ArUcoMarkerTracking`, the passthrough camera and an empty GameObject for **Ar Object**.
4. Set your Fusion App ID in **PhotonAppSettings**. Include `Assembly-CSharp` in **Assemblies to Weave**.
5. Optionally assign a humanoid prefab to `RemoteAvatarVisualizer`. The default is a cube.

## Application Execution

1. Install the same Android build on both headsets. Use the same Photon region and session.
2. Align both ChArUco boards consistently. Use `DICT_4X4_50` with a 5 × 4 grid of 50 mm squares and 30 mm markers.
3. Place 100 mm ArUco markers from the same dictionary in both rooms. Use IDs `0` and `1` for chairs, `2` for the table, `3` for the bin and `5` for the floor.
4. Launch the app and face the board until calibrated. Press **B** to scan the floor and objects, then **B** again to save.
5. Press **A** on both headsets to start or stop motion sharing.

### Optional inference test

With .NET 10 SDK installed, set `UNITY_CORE_MODULE` to the full path of Unity's `UnityEngine.CoreModule.dll` and run from the repository root.

```sh
dotnet run --project Tests/Inference.csproj
```
