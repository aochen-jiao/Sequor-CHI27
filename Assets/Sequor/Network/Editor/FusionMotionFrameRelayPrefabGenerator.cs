#if SEQUOR_SDK
#if UNITY_EDITOR
using Fusion;
using UnityEditor;
using UnityEngine;

namespace TryAR.Network.Editor
{
    [InitializeOnLoad]
    public static class FusionMotionFrameRelayPrefabGenerator
    {
        private const string ResourcesFolder = "Assets/Resources";
        private const string NetworkFolder = "Assets/Resources/Network";
        private const string PrefabPath = "Assets/Resources/Network/FusionMotionFrameRelay.prefab";

        static FusionMotionFrameRelayPrefabGenerator()
        {
            EditorApplication.delayCall += EnsurePrefabExists;
        }

        [MenuItem("Tools/TryAR/Rebuild Fusion Motion Relay Prefab")]
        public static void EnsurePrefabExists()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            EnsureFolder("Assets", "Resources");
            EnsureFolder(ResourcesFolder, "Network");

            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            {
                var temp = new GameObject("FusionMotionFrameRelay", typeof(NetworkObject), typeof(FusionMotionFrameRelay));
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(temp, PrefabPath);
                }
                finally
                {
                    Object.DestroyImmediate(temp);
                }
            }

            string guid = AssetDatabase.AssetPathToGUID(PrefabPath);
            if (string.IsNullOrEmpty(guid))
            {
                Debug.LogError($"[MotionRelayPrefab] Could not resolve {PrefabPath}");
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                bool changed = false;
                if (!root.TryGetComponent<NetworkObject>(out _))
                {
                    root.AddComponent<NetworkObject>();
                    changed = true;
                }
                if (!root.TryGetComponent(out FusionMotionFrameRelay relay))
                {
                    relay = root.AddComponent<FusionMotionFrameRelay>();
                    changed = true;
                }

                var serialized = new SerializedObject(relay);
                var field = serialized.FindProperty("_prefabGuid");
                if (field.stringValue != guid)
                {
                    field.stringValue = guid;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    changed = true;
                }

                if (changed)
                    PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void EnsureFolder(string parentFolder, string folderName)
        {
            string path = $"{parentFolder}/{folderName}";
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parentFolder, folderName);
        }
    }
}
#endif
#endif
