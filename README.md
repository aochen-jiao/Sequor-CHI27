# Sequor

Sequor adapts a remote collaborator's avatar movement to the layout of your mixed reality space. This repository includes Unity scripts and model weights. To run Sequor on two Quest 3 headsets, [set up a Unity scene](#installation). To test prediction on a computer, run the [inference test](#optional-inference-test).

[**Paper (PDF)**](https://aochen-jiao.github.io/files/Sequor_CHI27.pdf) · [BibTeX](#publications)

## Video Figure

https://github.com/user-attachments/assets/7d47eca1-2fc7-4d60-9449-c4ef50cefd4c

## Publications

**[Sequor: On-the-Fly Avatar Movement Adaptation Across Heterogeneous MR Spaces](https://aochen-jiao.github.io/files/Sequor_CHI27.pdf)**<br>
Aochen Jiao, Diyu Zhou, Nima Sabzeh, Yuxuan Li, Brandon Victor Syiem, and Eduardo Velloso<br>
*Proceedings of the 2027 CHI Conference on Human Factors in Computing Systems (CHI '27)*<br>
May 10–14, 2027 · Pittsburgh, PA, USA · ACM · 27 pages · DOI `10.1145/3856830.3875883`

<details>
<summary>Copy BibTeX</summary>

```bibtex
@inproceedings{jiao2027sequor,
  author     = {Jiao, Aochen and
                Zhou, Diyu and
                Sabzeh, Nima and
                Li, Yuxuan and
                Syiem, Brandon Victor and
                Velloso, Eduardo},
  title      = {{Sequor}: On-the-Fly Avatar Movement Adaptation Across Heterogeneous {MR} Spaces},
  booktitle  = {Proceedings of the 2027 CHI Conference on Human Factors in Computing Systems},
  series     = {CHI '27},
  year       = {2027},
  location   = {Pittsburgh, PA, USA},
  publisher  = {Association for Computing Machinery},
  address    = {New York, NY, USA},
  numpages   = {27},
  doi        = {10.1145/3856830.3875883}
}
```

</details>

## Contact person

[Aochen Jiao](https://github.com/aochen-jiao) · The University of Sydney

## Requirements for Quest

- Two Meta Quest 3 headsets with controllers
- Unity `6000.3.9f1` with Android Build Support
- Meta XR All-in-One SDK `83.0.0`
- OpenXR Plugin `1.16.1`, Unity OpenXR Meta `2.4.0` and Unity UI `2.0.0`
- [OpenCV for Unity](https://assetstore.unity.com/packages/tools/integration/opencv-for-unity-21088) `3.0.3` — **purchase and import separately**
- [Photon Fusion](https://doc.photonengine.com/fusion/v2/getting-started/sdk-download) `2.0.12` and your own Fusion App ID

## Installation

1. Create a Unity project with Android as the build target. Install the dependencies above. Copy `Assets/Sequor/` and `Assets/StreamingAssets/intent_model_weights.json` into the same paths in your project, including their `.meta` files.
2. Add a Meta XR rig with controller input, a camera tagged `MainCamera` and `PassthroughCameraAccess`. Enable OpenXR for Android and passthrough for Quest. Declare `horizonos.permission.HEADSET_CAMERA` in the Android manifest and request it at runtime.
3. Add `ChArUcoTrackingAppCoordinator`. Assign `ChArUcoMarkerTracking`, `ArUcoMarkerTracking`, the passthrough camera and an empty GameObject for **Ar Object**.
4. Set your Fusion App ID in **PhotonAppSettings**. Include `Assembly-CSharp` in **Assemblies to Weave**. If the relay prefab is missing, run **Tools → TryAR → Rebuild Fusion Motion Relay Prefab**.
5. Optionally assign a humanoid prefab to `RemoteAvatarVisualizer`. The default is a cube.

## Usage

### Set up both rooms

1. Add the scene to the Android build profile and install the same APK on both headsets. Use the same Photon region and session.
2. Align both ChArUco boards consistently. Use `DICT_4X4_50` with a 5 × 4 grid of 50 mm squares and 30 mm markers.
3. Place 100 mm ArUco markers from the same dictionary in both rooms. Use IDs `0` and `1` for chairs, `2` for the table, `3` for the bin and `5` for the floor.

### Start motion sharing

1. Launch the app on each headset and face the board until calibration completes.
2. Press **B** to scan the floor and objects. Press **B** again to save the layout.
3. Press **A** on both headsets to start sharing motion. Walk toward a marked object and check that the avatar approaches its counterpart in the other room. Press **A** again to stop.

### Optional inference test

Install the .NET 10 SDK and Unity Editor `6000.3.9f1`. This test runs without a headset, OpenCV, Photon or Meta XR. From the repository root, run

```sh
dotnet run --project Tests/Inference.csproj
```

Expect five `PASS` lines. If Unity is installed outside the default Hub location, set `UNITY_CORE_MODULE` to the absolute path of the editor's `UnityEngine.CoreModule.dll` before running the command.

## Acknowledgments

The marker tracking code builds on [QuestArUcoMarkerTracking](https://github.com/TakashiYoshinaga/QuestArUcoMarkerTracking) by Takashi Yoshinaga. See [third-party notices](THIRD_PARTY_NOTICES.md).
