# Sequor

**On-the-Fly Avatar Movement Adaptation Across Heterogeneous MR Spaces**

Sequor adapts a remote user's movement to a room with a different layout. The source headset estimates a probability for each possible destination. The receiver matches objects by marker ID and combines those probabilities with current motion to steer an avatar through the local room.

This repository contains the **Unity runtime source and deployed model weights**. You can run the [inference check](#check-inference-without-a-headset) with a Unity installation and .NET. The two-headset system requires a host Unity scene, SDKs and a Photon Fusion app. Scenes, avatar models, animations, credentials, training data and participant recordings are excluded.

## How Sequor works

Section 3.3 and Figure 4 of the paper describe three stages. The implementation details are in Appendices A.1 and A.3.

### 1. Source-side inference

[OnlineFeatureExtractor](Assets/Sequor/IntentPrediction/OnlineFeatureExtractor.cs) keeps up to 160 frames of head motion and computes 10 features per candidate and 8 global motion features. [IntentInferenceEngine](Assets/Sequor/IntentPrediction/IntentInferenceEngine.cs) scores candidates using learned target statistics. A neural network estimates the probability of navigating toward a goal. A hidden Markov model combines this evidence across frames using a forward update and exponential smoothing.

The [prediction result](Assets/Sequor/IntentPrediction/IntentPredictionResult.cs) reports idle probability separately from the destination probabilities, which sum to one. **Confidence** describes how strongly the distribution favors one destination. **Directedness** combines evidence of navigation, concentration of the destination probabilities, current motion and recent stability. The receiver uses directedness to steer the avatar. Confidence is available for diagnostics.

### 2. Cross-space mapping

[ChArUcoTrackingAppCoordinator](Assets/Sequor/ChArUcoTrackingAppCoordinator.cs) registers the local room and averages observations of each object marker. [SyncDataBridge](Assets/Sequor/Network/SyncDataBridge.cs) sends the target map over Photon Fusion's reliable channel. [AvatarDataSender](Assets/Sequor/Network/AvatarDataSender.cs) and [FusionMotionFrameRelay](Assets/Sequor/Network/FusionMotionFrameRelay.cs) share the latest motion, target probabilities, idle probability, confidence, entropy, directedness and walking gate state. The relay supports up to 16 destinations.

The receiver matches marker IDs and renormalizes probabilities over shared destinations. A chair can be on the left in one room and on the right in the other. For initial placement, each room's center is the centroid of its targets. Its scale is their mean horizontal distance from that center. The receiver scales the user's offset from the source center by the receiver-to-source scale ratio and adds it to the local center (Equation 9).

### 3. Receiver-side avatar locomotion

[RemoteAvatarVisualizer](Assets/Sequor/Network/RemoteAvatarVisualizer.cs) combines directions to local targets, weighted by their probabilities. Directedness scales this cue. A smoothed walking gate blends it with the source user's horizontal velocity (Equations 10–11). This lets the avatar start moving before a route is selected.

With the default settings, a leading target needs 1.5 seconds of accumulated support to trigger local planning. Support builds when its probability is at least 0.45, idle probability is below 0.6 and directedness exceeds 0.05. A sustained change of leader or weak support can release the route after 0.5 seconds. The planner takes a clear direct path or searches a local roadmap with A*. If the search fails, it steers toward the goal with local obstacle avoidance.

The avatar adjusts its speed using the estimated time the source user needs to reach the leading target. Directedness controls the strength of this adjustment. The visualizer also handles sitting and object interactions. [RemoteAvatarHumanoidLookAtIK](Assets/Sequor/Network/RemoteAvatarHumanoidLookAtIK.cs) retargets the head, upper body and hands.

## Check inference without a headset

Install the .NET 10 SDK and Unity 6000.3.9f1. Set `UNITY_CORE_MODULE` to the absolute path of the editor's managed `UnityEngine.CoreModule.dll`. On macOS with the default Unity Hub path, run these commands from the repository root.

```sh
export UNITY_CORE_MODULE="/Applications/Unity/Hub/Editor/6000.3.9f1/Unity.app/Contents/Resources/Scripting/Managed/UnityEngine/UnityEngine.CoreModule.dll"
dotnet run --project Tests/Inference.csproj
```

The [check](Tests/Inference.cs) feeds synthetic head poses into the feature extractor and inference engine using the [shipped weights](Assets/StreamingAssets/intent_model_weights.json). Expect five `PASS` lines for 1, 2, 4, 5 and 16 candidates. It checks initial idle detection, probability ranges, normalization and the selected destination during forward motion. This small check covers inference only. The Monte Carlo evaluation in Section 3.2 and Appendix A.2 used a separate protocol. Its simulation scripts and study data are outside this release.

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

**Orient the ChArUco boards consistently in both rooms.** The receiver interprets source velocity along its own axes without applying a cross-room rotation. The direction toward a destination comes from its local marker position (Appendix A.3.2).

Use the `DICT_4X4_50` dictionary. The default ChArUco board is 5 × 4 squares, with 50 mm squares and 30 mm markers. The separate ArUco object markers are 100 mm wide. Match marker IDs across rooms.

Study 1 used four objects in each room. The default configuration assigns IDs 0 and 1 to the two chairs, 2 to the round table and 3 to the trash bin. ID 4 is available for an optional extra target. Place ID 5 flat on the floor in each room. It provides a local height reference and is excluded from destination inference.

1. In each room, face the board and hold still until calibration completes.
2. Press **B** to inspect the room. Scan the floor marker and at least one shared target. For chairs, center the marker on the seat with the top edge toward the chair back. Press **B** again to save the room layout.
3. Press **A** on both devices to start capture and transmission. Walk toward a shared object and check the remote avatar in the other room. Press **A** again to stop capture.

**Keep the target set fixed during a session.** Appendix A.3.1 describes resetting the feature history and belief when target identities or counts change. The released [IntentPredictionManager](Assets/Sequor/IntentPrediction/IntentPredictionManager.cs) allocates its shared buffer at startup and does not reliably reset when the set changes. If you change the targets, save the new inspection and restart the app before capture.

The launcher connects automatically. While capture is active the system shares marker poses, tracked motion and intent estimates through Fusion. The application stores `RoomSetting.json` and diagnostic CSV logs under `Application.persistentDataPath`. Use a dedicated session and obtain consent before recording or sharing motion.

## License

Sequor is released under the [MIT License](LICENSE). The tracking components incorporate work from [QuestArUcoMarkerTracking](https://github.com/TakashiYoshinaga/QuestArUcoMarkerTracking) by Takashi Yoshinaga. See [third-party notices](THIRD_PARTY_NOTICES.md). External SDKs and art assets retain their respective licenses.
