# Sequor

**On-the-Fly Avatar Movement Adaptation Across Heterogeneous MR Spaces**

Sequor adapts a remote user's movement to a room with a different layout. The source headset estimates a probability for each possible destination. The receiver matches objects by marker ID and combines those probabilities with current motion to steer an avatar through the local room.

This repository contains the **Unity runtime source and deployed model weights**. You can run the [inference check](#check-inference-without-a-headset) with a Unity installation and .NET. The two-headset system requires a host Unity scene, SDKs and a Photon Fusion app. Scenes, avatar models, animations, credentials, training data and participant recordings are excluded.

## How it works

| Stage | Entry points |
| --- | --- |
| Room registration | [ChArUcoTrackingAppCoordinator](Assets/Sequor/ChArUcoTrackingAppCoordinator.cs) establishes a local origin, inspects markers and sets the targets. |
| Source inference | [OnlineFeatureExtractor](Assets/Sequor/IntentPrediction/OnlineFeatureExtractor.cs) computes 10 features per target and 8 motion features. [IntentInferenceEngine](Assets/Sequor/IntentPrediction/IntentInferenceEngine.cs) scores destinations and updates a hidden Markov model with a forward filter. |
| Live updates | [AvatarDataSender](Assets/Sequor/Network/AvatarDataSender.cs) samples motion. [SyncDataBridge](Assets/Sequor/Network/SyncDataBridge.cs) sends room registration data and [FusionMotionFrameRelay](Assets/Sequor/Network/FusionMotionFrameRelay.cs) replicates the latest state, with up to 16 targets. |
| Local movement | [RemoteAvatarVisualizer](Assets/Sequor/Network/RemoteAvatarVisualizer.cs) matches IDs, smooths updates, blends motion and intent, and runs local A* planning once a goal has sustained support. It also handles sitting and object interactions. |
| Embodiment | [RemoteAvatarHumanoidLookAtIK](Assets/Sequor/Network/RemoteAvatarHumanoidLookAtIK.cs) retargets the head, upper body and hands. |

The [prediction result](Assets/Sequor/IntentPrediction/IntentPredictionResult.cs) reports the idle probability separately from the destination probabilities, which sum to one. The receiver renormalizes probabilities across matched targets. This allows the same chair to be on the left in one room and on the right in the other.

## Check inference without a headset

Install the .NET 10 SDK and Unity 6000.3.9f1. Set `UNITY_CORE_MODULE` to the absolute path of the editor's managed `UnityEngine.CoreModule.dll`. On macOS with the default Unity Hub path, run these commands from the repository root.

```sh
export UNITY_CORE_MODULE="/Applications/Unity/Hub/Editor/6000.3.9f1/Unity.app/Contents/Resources/Scripting/Managed/UnityEngine/UnityEngine.CoreModule.dll"
dotnet run --project Tests/Inference.csproj
```

The [check](Tests/Inference.cs) feeds synthetic head poses into the feature extractor and inference engine using the [shipped weights](Assets/StreamingAssets/intent_model_weights.json). Expect five `PASS` lines for 1, 2, 4, 5 and 16 candidates. It checks initial idle detection, probability ranges, normalization and the selected destination during forward motion. It does not exercise tracking, networking or avatar rendering.

## Integrate with a Quest scene

The source project used Unity 6000.3.9f1 with Android support, Meta Quest 3, Meta XR All-in-One SDK 83.0.0, OpenXR 1.16.1, Meta OpenXR 2.4.0, Unity UI 2.0.0, OpenCV for Unity 3.0.3 and Photon Fusion 2.0.12. Install dependencies separately in your host project.

1. Copy the contents of `Assets/` into the host project's `Assets/` folder. Keep the weights in `StreamingAssets/`. Use one copy of each marker tracking class. The adapted classes here already include the tracking code.
2. Configure your own Fusion App ID and include `Assembly-CSharp` in Fusion's assemblies to weave. Both devices must use the same build, region and session. To set a session name, add a `NetworkLauncher` to a root GameObject and edit **Session Name**. The default is `sequor-demo`.
3. Wait for the editor to generate `Assets/Resources/Network/FusionMotionFrameRelay.prefab`. To regenerate it, use **Tools → TryAR → Rebuild Fusion Motion Relay Prefab**. Verify that Fusion lists the prefab before building.
4. In the startup scene, use a Meta XR rig with a camera tagged `MainCamera`, controller input and `PassthroughCameraAccess`. Enable headset camera access and request `horizonos.permission.HEADSET_CAMERA`. Configure hand and body tracking on the rig when using those features.
5. Add `ChArUcoMarkerTracking`, `ArUcoMarkerTracking` and `ChArUcoTrackingAppCoordinator`. Assign both trackers and the passthrough camera to the coordinator. Assign an empty world-space GameObject to **Ar Object** for the board pose. The debug mesh renderer is optional.
6. Add `RemoteAvatarVisualizer` and assign a humanoid prefab, or leave the prefab empty to see a cube. A humanoid Animator uses an integer `PoseState` parameter for standing (0), sitting (1) and walking (2). Enable IK Pass on its animation layer. The optional [Avaturn setup tool](Assets/Sequor/Network/Editor/AvaturnAnimationSetup.cs) expects your own `Assets/Avaturn/Avatar.glb` and three humanoid FBX clips in `Assets/Avaturn/Animation/` named `Standing Idle.fbx`, `Sitting Idle.fbx` and `Walking.fbx`.
7. Build the scene for Android and install the same build on both headsets. [NetworkRuntimeBootstrap](Assets/Sequor/Network/NetworkRuntimeBootstrap.cs) creates missing networking, sender, display and visualization components at startup when the coordinator is present.

### Calibrate and connect

Use the `DICT_4X4_50` dictionary. The default ChArUco board is 5 × 4 squares, with 50 mm squares and 30 mm markers. The separate ArUco object markers are 100 mm wide. Match IDs across rooms. The default layout uses chairs 0 and 1, round table 2, rectangular bin 3, optional target 4 and local floor reference 5. The floor is excluded from destination inference.

1. In each room, face the board and hold still until calibration completes.
2. Press **B** to inspect the room. Scan the floor marker and at least one shared target. For chairs, center the marker on the seat with the top edge toward the chair back. Press **B** again to save the room layout.
3. Press **A** on both devices to start capture and transmission. Walk toward a shared object and check the remote avatar in the other room. Press **A** again to stop capture.

The launcher connects automatically. While capture is active the system shares marker poses, tracked motion and intent estimates through Fusion. The application stores `RoomSetting.json` and diagnostic CSV logs under `Application.persistentDataPath`. Use a dedicated session and obtain consent before recording or sharing motion.

## License

Sequor is released under the [MIT License](LICENSE). The tracking components incorporate work from [QuestArUcoMarkerTracking](https://github.com/TakashiYoshinaga/QuestArUcoMarkerTracking) by Takashi Yoshinaga. See [third-party notices](THIRD_PARTY_NOTICES.md). External SDKs and art assets retain their respective licenses.
