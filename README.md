# Sequor

Sequor adapts a remote collaborator's avatar movement to the layout of your mixed reality space. This Unity project runs on two Meta Quest 3 headsets. [Installation](#installation) · [Room setup](#usage)

[**Paper (PDF)**](https://aochen-jiao.github.io/files/Sequor_CHI27.pdf) · [BibTeX](#publications)

## Video Figure

https://github.com/user-attachments/assets/7d47eca1-2fc7-4d60-9449-c4ef50cefd4c

[Watch on YouTube (HD)](https://youtu.be/zHR2Q_31yTo)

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

[Aochen Jiao](https://aochen-jiao.github.io) · The University of Sydney

## Requirements

- Two Meta Quest 3 headsets with controllers and Developer Mode enabled
- Unity `6000.3.9f1` with Android Build Support, SDK, NDK and OpenJDK
- [OpenCV for Unity](https://assetstore.unity.com/packages/tools/integration/opencv-for-unity-21088) `3.0.3` (separate purchase)
- [Photon Fusion](https://doc.photonengine.com/fusion/v2/getting-started/sdk-download) `2.0.12` (build `1861`) and a [Fusion 2 App ID](https://dashboard.photonengine.com/)

Unity restores Meta XR `83.0.0`, OpenXR `1.16.1`, Unity OpenXR Meta `2.4.0` and glTFast `6.18.0` from the package manifest.

## Installation

```sh
git clone https://github.com/aochen-jiao/Sequor-CHI27.git
```

1. In Unity Hub, open the cloned `Sequor-CHI27` folder. Wait for package import, then open **Sequor → Setup** and switch to **Android**.
2. Import **OpenCV for Unity** from **Window → Package Manager → My Assets**. Keep the default folder. Examples are optional.
3. In **Sequor → Setup**, download Fusion from Photon and import the full `.unitypackage`, including `PhotonLibs`. Wait for compilation, paste your **Fusion App ID**, then click **Save App ID**.
4. Click **Open Sequor scene**. In **File → Build Profiles**, build the Android APK and install the same APK on both headsets. Allow camera, spatial data and body tracking access when prompted.

## Usage

### Set up both rooms

1. Align both ChArUco boards consistently. Use `DICT_4X4_50` with a 5 × 4 grid of 50 mm squares and 30 mm markers.
2. Place 100 mm ArUco markers from the same dictionary in both rooms. Use IDs `0` and `1` for chairs, `2` for the table, `3` for the bin and `5` for the floor.

### Start motion sharing

1. Launch the app on both headsets in the same Photon region. Face the board and hold still for three seconds to calibrate.
2. Press **B** to scan the floor and objects. Press **B** again to save the layout.
3. Press **A** on both headsets to start sharing motion. Walk toward a marked object and check that the avatar approaches its counterpart in the other room. Press **A** again to stop. Motion logs are saved locally on each headset.

### Optional inference test

Install the .NET 10 SDK and Unity Editor `6000.3.9f1`. This test runs without a headset, OpenCV, Photon or Meta XR. From the repository root, run

```sh
dotnet run --project Tests/Inference.csproj
```

Expect five `PASS` lines. If Unity is installed outside the default Hub location, set `UNITY_CORE_MODULE` to the absolute path of the editor's `UnityEngine.CoreModule.dll` before running the command.

## Acknowledgments

The marker tracking code builds on [QuestArUcoMarkerTracking](https://github.com/TakashiYoshinaga/QuestArUcoMarkerTracking) by Takashi Yoshinaga. See [third-party notices](THIRD_PARTY_NOTICES.md).
