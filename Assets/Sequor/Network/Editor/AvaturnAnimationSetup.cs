#if SEQUOR_SDK
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace TryAR.Network.Editor
{
    public static class AvaturnAnimationSetup
    {
        private const string AvatarGlbPath = "Assets/Avaturn/Avatar_Aochen.glb";
        private const string AnimationFolder = "Assets/Avaturn/Animation";
        private const string GeneratedFolder = "Assets/Avaturn/Generated";
        private const string GeneratedClipFolder = GeneratedFolder + "/Clips";
        private const string ControllerPath = GeneratedFolder + "/RemoteAvatarPose.controller";
        private const string PrefabPath = GeneratedFolder + "/RemoteAvatar_Aochen.prefab";
        private const string HumanAvatarPath = GeneratedFolder + "/RemoteAvatar_Aochen_Humanoid.asset";
        private const string PoseStateParameter = "PoseState";

        private static readonly (string StateName, int PoseValue, string AssetPath)[] PoseClips =
        {
            ("Standing", 0, AnimationFolder + "/Standing Idle.fbx"),
            ("Sitting", 1, AnimationFolder + "/Sitting Idle.fbx"),
            ("Walking", 2, AnimationFolder + "/Walking.fbx"),
        };

        [MenuItem("Tools/Avaturn/Inspect Animation Compatibility")]
        public static void InspectCompatibility()
        {
            GameObject avatarAsset = AssetDatabase.LoadAssetAtPath<GameObject>(AvatarGlbPath);
            if (avatarAsset == null)
            {
                Debug.LogError($"[AvaturnSetup] Avatar GLB asset not found at {AvatarGlbPath}");
                return;
            }

            GameObject instance = Object.Instantiate(avatarAsset);
            instance.name = "AvaturnCompatibilityProbe";
            try
            {
                Transform animationRoot = FindAnimationRoot(instance.transform);
                HashSet<string> avatarPaths = CollectTransformPaths(animationRoot);
                Debug.Log(
                    $"[AvaturnSetup] Avatar root={instance.name}, animationRoot={animationRoot.name}, " +
                    $"transformPaths={avatarPaths.Count}");

                foreach ((string stateName, _, string assetPath) in PoseClips)
                {
                    AnimationClip clip = LoadMainAnimationClip(assetPath);
                    if (clip == null)
                    {
                        Debug.LogError($"[AvaturnSetup] Missing clip for {stateName}: {assetPath}");
                        continue;
                    }

                    EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                    int total = 0;
                    int exact = 0;
                    int remapped = 0;
                    List<string> missingExamples = new List<string>();

                    foreach (EditorCurveBinding binding in bindings)
                    {
                        if (string.IsNullOrEmpty(binding.path))
                            continue;

                        total++;
                        if (avatarPaths.Contains(binding.path))
                        {
                            exact++;
                            continue;
                        }

                        string mappedPath = RemapMixamoPath(binding.path, avatarPaths);
                        if (avatarPaths.Contains(mappedPath))
                        {
                            remapped++;
                            continue;
                        }

                        if (missingExamples.Count < 8)
                            missingExamples.Add(binding.path);
                    }

                    Debug.Log(
                        $"[AvaturnSetup] Clip {clip.name} ({stateName}) bindings={total}, " +
                        $"exact={exact}, remapped={remapped}, missing={total - exact - remapped}. " +
                        $"Examples: {string.Join(" | ", missingExamples)}");
                }
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [MenuItem("Tools/Avaturn/Create Remote Avatar Animator Assets")]
        public static void CreateRemoteAvatarAnimatorAssets()
        {
            EnsureFolder("Assets/Avaturn", "Generated");
            EnsureFolder(GeneratedFolder, "Clips");

            GameObject avatarAsset = AssetDatabase.LoadAssetAtPath<GameObject>(AvatarGlbPath);
            if (avatarAsset == null)
            {
                Debug.LogError($"[AvaturnSetup] Avatar GLB asset not found at {AvatarGlbPath}");
                return;
            }

            Dictionary<int, Motion> motions = new Dictionary<int, Motion>();
            foreach ((string stateName, int poseValue, string assetPath) in PoseClips)
            {
                ConfigureHumanoidAnimationImporter(assetPath, stateName);
                AnimationClip sourceClip = LoadMainAnimationClip(assetPath);
                if (sourceClip == null)
                {
                    Debug.LogError($"[AvaturnSetup] Missing clip for {stateName}: {assetPath}");
                    return;
                }

                if (!sourceClip.humanMotion)
                {
                    Debug.LogError(
                        $"[AvaturnSetup] Clip for {stateName} is not Humanoid motion after import: {assetPath}. " +
                        "Humanoid LookAt IK requires Humanoid animation clips, not generic transform clips.");
                    return;
                }

                motions[poseValue] = sourceClip;
            }

            AnimatorController controller = CreateAnimatorController(motions);
            GameObject prefab = CreateRemoteAvatarPrefab(avatarAsset, controller);
            if (prefab == null)
                return;

            AssignPrefabToSceneVisualizer(prefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();

            Debug.Log(
                $"[AvaturnSetup] Created animator controller {ControllerPath}, prefab {PrefabPath}, " +
                "and assigned it to the scene RemoteAvatarVisualizer.");
        }

        [MenuItem("Tools/Avaturn/Inspect Generated Avatar Height")]
        public static void InspectGeneratedAvatarHeight()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[AvaturnSetup] Generated prefab not found at {PrefabPath}");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = "AvaturnHeightProbe";

            try
            {
                Transform avatarRoot = instance.transform.Find("Avatar");
                if (avatarRoot == null)
                    avatarRoot = instance.transform;

                Transform hips = FindDeepChild(avatarRoot, "Hips");
                Transform leftFoot = FindDeepChild(avatarRoot, "LeftFoot");
                Transform rightFoot = FindDeepChild(avatarRoot, "RightFoot");
                Transform leftToe = FindDeepChild(avatarRoot, "LeftToeBase");
                Transform rightToe = FindDeepChild(avatarRoot, "RightToeBase");

                StringBuilder report = new StringBuilder();
                report.AppendLine("[AvaturnSetup] Generated avatar height sample:");

                foreach ((string stateName, _, _) in PoseClips)
                {
                    AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                        $"{GeneratedClipFolder}/{stateName.Replace(" ", "")}.anim");
                    if (clip == null)
                    {
                        report.AppendLine($"  {stateName}: generated clip missing");
                        continue;
                    }

                    float[] sampleTimes =
                    {
                        0f,
                        clip.length * 0.25f,
                        clip.length * 0.5f,
                        clip.length * 0.75f,
                    };

                    foreach (float time in sampleTimes)
                    {
                        clip.SampleAnimation(avatarRoot.gameObject, time);
                        float meshMinY = GetBakedMeshMinY(avatarRoot);
                        report.AppendLine(
                            $"  {stateName}@{time:F2}s " +
                            $"meshMinY={meshMinY:F3} " +
                            $"hipsY={GetWorldY(hips):F3} " +
                            $"leftFootY={GetWorldY(leftFoot):F3} rightFootY={GetWorldY(rightFoot):F3} " +
                            $"leftToeY={GetWorldY(leftToe):F3} rightToeY={GetWorldY(rightToe):F3}");
                    }
                }

                Debug.Log(report.ToString());
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        private static AnimationClip CreateRemappedClip(
            AnimationClip source,
            string stateName,
            HashSet<string> avatarPaths,
            IReadOnlyDictionary<string, Vector3> avatarLocalPositions)
        {
            string clipPath = $"{GeneratedClipFolder}/{stateName.Replace(" ", "")}.anim";
            if (File.Exists(clipPath))
                AssetDatabase.DeleteAsset(clipPath);

            AnimationClip clip = new AnimationClip
            {
                name = stateName,
                frameRate = source.frameRate,
                wrapMode = WrapMode.Loop,
            };

            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(source);
            settings.loopTime = true;
            settings.loopBlend = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            settings.keepOriginalOrientation = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            int copied = 0;
            int skipped = 0;
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(source))
            {
                if (!TryRemapBinding(binding, avatarPaths, out EditorCurveBinding remapped))
                {
                    skipped++;
                    continue;
                }

                AnimationCurve curve = AnimationUtility.GetEditorCurve(source, binding);
                curve = ApplyRetargetPositionOffset(curve, binding, remapped, avatarLocalPositions);
                AnimationUtility.SetEditorCurve(clip, remapped, curve);
                copied++;
            }

            foreach (EditorCurveBinding binding in AnimationUtility.GetObjectReferenceCurveBindings(source))
            {
                if (!TryRemapBinding(binding, avatarPaths, out EditorCurveBinding remapped))
                {
                    skipped++;
                    continue;
                }

                ObjectReferenceKeyframe[] curve = AnimationUtility.GetObjectReferenceCurve(source, binding);
                AnimationUtility.SetObjectReferenceCurve(clip, remapped, curve);
                copied++;
            }

            AssetDatabase.CreateAsset(clip, clipPath);
            Debug.Log($"[AvaturnSetup] Created remapped clip {clipPath}: copied={copied}, skipped={skipped}");
            return clip;
        }

        private static void ConfigureHumanoidAnimationImporter(string assetPath, string stateName)
        {
            ModelImporter importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError($"[AvaturnSetup] Animation asset is not a model importer for {stateName}: {assetPath}");
                return;
            }

            bool dirty = false;
            if (!importer.importAnimation)
            {
                importer.importAnimation = true;
                dirty = true;
            }

            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                dirty = true;
            }

            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                dirty = true;
            }

            ModelImporterClipAnimation[] clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
                clips = importer.defaultClipAnimations;

            if (clips != null && clips.Length > 0)
            {
                for (int i = 0; i < clips.Length; i++)
                {
                    if (!clips[i].loopTime)
                    {
                        clips[i].loopTime = true;
                        dirty = true;
                    }

                    if (!clips[i].loopPose)
                    {
                        clips[i].loopPose = true;
                        dirty = true;
                    }
                }

                importer.clipAnimations = clips;
            }

            if (dirty)
            {
                Debug.Log($"[AvaturnSetup] Reimporting {assetPath} as Humanoid animation for {stateName}.");
                importer.SaveAndReimport();
            }
        }

        private static AnimationCurve ApplyRetargetPositionOffset(
            AnimationCurve sourceCurve,
            EditorCurveBinding sourceBinding,
            EditorCurveBinding remappedBinding,
            IReadOnlyDictionary<string, Vector3> avatarLocalPositions)
        {
            if (remappedBinding.path != "Hips" || !TryGetLocalPositionAxis(remappedBinding.propertyName, out int axis))
                return sourceCurve;

            if (!avatarLocalPositions.TryGetValue(remappedBinding.path, out Vector3 bindLocalPosition))
                return sourceCurve;

            // Mixamo stores most of the character height on the skipped Armature root. After remapping
            // Armature_1/Hips -> Hips, add the Avaturn bind-pose pelvis offset back to avoid grounding the waist.
            float offset = axis == 0 ? bindLocalPosition.x : axis == 1 ? bindLocalPosition.y : bindLocalPosition.z;
            if (Mathf.Approximately(offset, 0f))
                return sourceCurve;

            AnimationCurve adjusted = OffsetCurve(sourceCurve, offset);
            Debug.Log(
                $"[AvaturnSetup] Added {offset:F4}m bind-pose offset to {remappedBinding.path}.{remappedBinding.propertyName} " +
                $"while remapping {sourceBinding.path}.{sourceBinding.propertyName}");
            return adjusted;
        }

        private static bool TryGetLocalPositionAxis(string propertyName, out int axis)
        {
            if (propertyName.EndsWith(".x", System.StringComparison.Ordinal))
            {
                axis = 0;
                return propertyName.Contains("Position");
            }

            if (propertyName.EndsWith(".y", System.StringComparison.Ordinal))
            {
                axis = 1;
                return propertyName.Contains("Position");
            }

            if (propertyName.EndsWith(".z", System.StringComparison.Ordinal))
            {
                axis = 2;
                return propertyName.Contains("Position");
            }

            axis = -1;
            return false;
        }

        private static AnimationCurve OffsetCurve(AnimationCurve source, float offset)
        {
            Keyframe[] keys = source.keys;
            for (int i = 0; i < keys.Length; i++)
                keys[i].value += offset;

            AnimationCurve adjusted = new AnimationCurve(keys)
            {
                preWrapMode = source.preWrapMode,
                postWrapMode = source.postWrapMode,
            };
            return adjusted;
        }

        private static float GetWorldY(Transform transform)
        {
            return transform != null ? transform.position.y : float.NaN;
        }

        private static float GetBakedMeshMinY(Transform root)
        {
            float minY = float.PositiveInfinity;
            Mesh bakedMesh = new Mesh();
            try
            {
                foreach (SkinnedMeshRenderer renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (renderer == null || !renderer.enabled)
                        continue;

                    renderer.BakeMesh(bakedMesh);
                    Vector3[] vertices = bakedMesh.vertices;
                    Matrix4x4 localToWorld = renderer.transform.localToWorldMatrix;
                    for (int i = 0; i < vertices.Length; i++)
                        minY = Mathf.Min(minY, localToWorld.MultiplyPoint3x4(vertices[i]).y);
                }
            }
            finally
            {
                Object.DestroyImmediate(bakedMesh);
            }

            return float.IsPositiveInfinity(minY) ? float.NaN : minY;
        }

        private static bool TryRemapBinding(
            EditorCurveBinding binding,
            HashSet<string> avatarPaths,
            out EditorCurveBinding remapped)
        {
            remapped = binding;

            // Keep the remote avatar root under script control. Mixamo root curves would otherwise fight
            // the network retargeting position/rotation.
            if (binding.path == "Armature_1" || binding.path == "Armature")
                return false;

            if (string.IsNullOrEmpty(binding.path) || avatarPaths.Contains(binding.path))
                return true;

            string mappedPath = RemapMixamoPath(binding.path, avatarPaths);
            if (!string.IsNullOrEmpty(mappedPath) && avatarPaths.Contains(mappedPath))
            {
                remapped.path = mappedPath;
                return true;
            }

            return false;
        }

        private static AnimatorController CreateAnimatorController(Dictionary<int, Motion> motions)
        {
            if (File.Exists(ControllerPath))
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter(PoseStateParameter, AnimatorControllerParameterType.Int);
            AnimatorControllerLayer[] layers = controller.layers;
            if (layers.Length > 0)
            {
                layers[0].iKPass = true;
                controller.layers = layers;
            }

            AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
            for (int i = stateMachine.states.Length - 1; i >= 0; i--)
                stateMachine.RemoveState(stateMachine.states[i].state);

            AnimatorState standing = CreateState(stateMachine, "Standing", motions[0], new Vector3(240, 120, 0));
            AnimatorState sitting = CreateState(stateMachine, "Sitting", motions[1], new Vector3(480, 40, 0));
            AnimatorState walking = CreateState(stateMachine, "Walking", motions[2], new Vector3(480, 200, 0));
            stateMachine.defaultState = standing;

            AddPoseTransition(standing, sitting, 1);
            AddPoseTransition(standing, walking, 2);
            AddPoseTransition(sitting, standing, 0);
            AddPoseTransition(sitting, walking, 2);
            AddPoseTransition(walking, standing, 0);
            AddPoseTransition(walking, sitting, 1);

            return controller;
        }

        private static AnimatorState CreateState(
            AnimatorStateMachine stateMachine,
            string name,
            Motion motion,
            Vector3 position)
        {
            AnimatorState state = stateMachine.AddState(name, position);
            state.motion = motion;
            state.writeDefaultValues = true;
            return state;
        }

        private static void AddPoseTransition(AnimatorState from, AnimatorState to, int poseValue)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.duration = 0.18f;
            transition.canTransitionToSelf = false;
            transition.AddCondition(AnimatorConditionMode.Equals, poseValue, PoseStateParameter);
        }

        private static GameObject CreateRemoteAvatarPrefab(GameObject avatarAsset, RuntimeAnimatorController controller)
        {
            if (File.Exists(PrefabPath))
                AssetDatabase.DeleteAsset(PrefabPath);

            GameObject root = new GameObject("RemoteAvatar");
            GameObject avatarInstance = (GameObject)PrefabUtility.InstantiatePrefab(avatarAsset);
            avatarInstance.name = "Avatar";
            avatarInstance.transform.SetParent(root.transform, false);

            Transform animationRoot = FindAnimationRoot(avatarInstance.transform);
            Avatar humanoidAvatar = CreateHumanoidAvatar(avatarInstance, animationRoot);
            if (humanoidAvatar == null)
            {
                Object.DestroyImmediate(root);
                return null;
            }

            Animator animator = animationRoot.GetComponent<Animator>();
            if (animator == null)
                animator = animationRoot.gameObject.AddComponent<Animator>();

            animator.avatar = humanoidAvatar;
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            if (animationRoot.GetComponent<RemoteAvatarHumanoidLookAtIK>() == null)
                animationRoot.gameObject.AddComponent<RemoteAvatarHumanoidLookAtIK>();

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static Avatar CreateHumanoidAvatar(GameObject avatarInstance, Transform animationRoot)
        {
            if (File.Exists(HumanAvatarPath))
                AssetDatabase.DeleteAsset(HumanAvatarPath);

            Dictionary<HumanBodyBones, string> boneMap = new Dictionary<HumanBodyBones, string>
            {
                { HumanBodyBones.Hips, "Hips" },
                { HumanBodyBones.Spine, "Spine" },
                { HumanBodyBones.Chest, "Spine1" },
                { HumanBodyBones.UpperChest, "Spine2" },
                { HumanBodyBones.Neck, "Neck" },
                { HumanBodyBones.Head, "Head" },
                { HumanBodyBones.LeftUpperLeg, "LeftUpLeg" },
                { HumanBodyBones.LeftLowerLeg, "LeftLeg" },
                { HumanBodyBones.LeftFoot, "LeftFoot" },
                { HumanBodyBones.LeftToes, "LeftToeBase" },
                { HumanBodyBones.RightUpperLeg, "RightUpLeg" },
                { HumanBodyBones.RightLowerLeg, "RightLeg" },
                { HumanBodyBones.RightFoot, "RightFoot" },
                { HumanBodyBones.RightToes, "RightToeBase" },
                { HumanBodyBones.LeftShoulder, "LeftShoulder" },
                { HumanBodyBones.LeftUpperArm, "LeftArm" },
                { HumanBodyBones.LeftLowerArm, "LeftForeArm" },
                { HumanBodyBones.LeftHand, "LeftHand" },
                { HumanBodyBones.RightShoulder, "RightShoulder" },
                { HumanBodyBones.RightUpperArm, "RightArm" },
                { HumanBodyBones.RightLowerArm, "RightForeArm" },
                { HumanBodyBones.RightHand, "RightHand" },
            };

            List<HumanBone> humanBones = new List<HumanBone>();
            foreach (KeyValuePair<HumanBodyBones, string> pair in boneMap)
            {
                Transform bone = FindDeepChild(animationRoot, pair.Value);
                if (bone == null)
                {
                    Debug.LogError($"[AvaturnSetup] Cannot build Humanoid avatar: missing bone '{pair.Value}' for {pair.Key}.");
                    return null;
                }

                humanBones.Add(new HumanBone
                {
                    humanName = HumanTrait.BoneName[(int)pair.Key],
                    boneName = bone.name,
                    limit = new HumanLimit { useDefaultValues = true },
                });
            }

            HumanDescription description = new HumanDescription
            {
                human = humanBones.ToArray(),
                skeleton = CollectSkeletonBones(avatarInstance.transform).ToArray(),
                armStretch = 0.05f,
                legStretch = 0.05f,
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                feetSpacing = 0f,
                hasTranslationDoF = false,
            };

            Avatar avatar = AvatarBuilder.BuildHumanAvatar(avatarInstance, description);
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                Debug.LogError("[AvaturnSetup] AvatarBuilder failed to create a valid Humanoid avatar.");
                if (avatar != null)
                    Object.DestroyImmediate(avatar);
                return null;
            }

            AssetDatabase.CreateAsset(avatar, HumanAvatarPath);
            AssetDatabase.SaveAssets();
            Avatar savedAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(HumanAvatarPath);
            if (savedAvatar == null)
            {
                Debug.LogError($"[AvaturnSetup] Failed to save Humanoid avatar at {HumanAvatarPath}.");
                return null;
            }

            Debug.Log($"[AvaturnSetup] Created Humanoid avatar {HumanAvatarPath} valid={savedAvatar.isValid} human={savedAvatar.isHuman}");
            return savedAvatar;
        }

        private static List<SkeletonBone> CollectSkeletonBones(Transform root)
        {
            List<SkeletonBone> bones = new List<SkeletonBone>();
            CollectSkeletonBones(root, bones);
            return bones;
        }

        private static void CollectSkeletonBones(Transform transform, List<SkeletonBone> bones)
        {
            bones.Add(new SkeletonBone
            {
                name = transform.name,
                position = transform.localPosition,
                rotation = transform.localRotation,
                scale = transform.localScale,
            });

            for (int i = 0; i < transform.childCount; i++)
                CollectSkeletonBones(transform.GetChild(i), bones);
        }

        private static void AssignPrefabToSceneVisualizer(GameObject prefab)
        {
            RemoteAvatarVisualizer visualizer = Object.FindFirstObjectByType<RemoteAvatarVisualizer>();
            if (visualizer == null)
            {
                Debug.LogWarning("[AvaturnSetup] RemoteAvatarVisualizer not found in open scene; prefab was created but not assigned.");
                return;
            }

            SerializedObject serialized = new SerializedObject(visualizer);
            serialized.FindProperty("_avatarPrefab").objectReferenceValue = prefab;
            serialized.FindProperty("_avatarPrefabLocalPosition").vector3Value = Vector3.zero;
            serialized.FindProperty("_avatarPrefabLocalEulerAngles").vector3Value = Vector3.zero;
            serialized.FindProperty("_avatarPrefabLocalScale").vector3Value = Vector3.one;
            serialized.ApplyModifiedProperties();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(visualizer.gameObject.scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(visualizer.gameObject.scene);
        }

        private static AnimationClip LoadMainAnimationClip(string assetPath)
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            return assets
                .OfType<AnimationClip>()
                .FirstOrDefault(clip => !clip.name.StartsWith("__preview__", System.StringComparison.Ordinal));
        }

        private static Transform FindAnimationRoot(Transform root)
        {
            Transform armature = FindDeepChild(root, "Armature");
            if (armature != null)
                return armature;

            Transform armature1 = FindDeepChild(root, "Armature_1");
            if (armature1 != null)
                return armature1;

            return root;
        }

        private static Transform FindDeepChild(Transform root, string name)
        {
            if (root.name == name)
                return root;

            for (int i = 0; i < root.childCount; i++)
            {
                Transform match = FindDeepChild(root.GetChild(i), name);
                if (match != null)
                    return match;
            }

            return null;
        }

        private static HashSet<string> CollectTransformPaths(Transform root)
        {
            HashSet<string> paths = new HashSet<string>();
            CollectTransformPaths(root, root, paths);
            return paths;
        }

        private static void CollectTransformPaths(Transform root, Transform current, HashSet<string> paths)
        {
            if (current != root)
                paths.Add(AnimationUtility.CalculateTransformPath(current, root));

            for (int i = 0; i < current.childCount; i++)
                CollectTransformPaths(root, current.GetChild(i), paths);
        }

        private static Dictionary<string, Vector3> CollectLocalPositions(Transform root)
        {
            Dictionary<string, Vector3> positions = new Dictionary<string, Vector3>();
            CollectLocalPositions(root, root, positions);
            return positions;
        }

        private static void CollectLocalPositions(
            Transform root,
            Transform current,
            Dictionary<string, Vector3> positions)
        {
            if (current != root)
                positions[AnimationUtility.CalculateTransformPath(current, root)] = current.localPosition;

            for (int i = 0; i < current.childCount; i++)
                CollectLocalPositions(root, current.GetChild(i), positions);
        }

        private static string RemapMixamoPath(string sourcePath, HashSet<string> avatarPaths)
        {
            if (sourcePath.StartsWith("Armature_1/", System.StringComparison.Ordinal))
            {
                string withoutRoot = sourcePath.Substring("Armature_1/".Length);
                if (avatarPaths.Contains(withoutRoot))
                    return withoutRoot;

                return "Armature/" + withoutRoot;
            }

            if (sourcePath == "Armature_1")
                return string.Empty;

            if (sourcePath.StartsWith("Armature/", System.StringComparison.Ordinal))
                return sourcePath.Substring("Armature/".Length);

            return sourcePath;
        }

        private static void EnsureFolder(string parentFolder, string childFolder)
        {
            string path = parentFolder + "/" + childFolder;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parentFolder, childFolder);
        }
    }
}
#endif
