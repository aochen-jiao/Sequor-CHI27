using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sequor.Editor
{
    // This window must compile even when the two external SDKs are absent.
    public sealed class SequorSetup : EditorWindow
    {
        internal const string ScenePath = "Assets/Scenes/Sequor.unity";
        const string FusionUrl = "https://doc.photonengine.com/fusion/v2/getting-started/sdk-download#fusion-2-0-sdk-downloads";
        const string OpenCvUrl = "https://assetstore.unity.com/packages/tools/integration/opencv-for-unity-21088";
        const string Dashboard = "https://dashboard.photonengine.com/";
        const string Symbol = "SEQUOR_SDK";
#if SEQUOR_SDK
        [NonSerialized] string appId = "";
#endif

        static bool OpenCv => File.Exists("Assets/OpenCVForUnity/EnoxSoftware.OpenCVForUnity.asmdef");
        static bool Fusion => File.Exists("Assets/Photon/Fusion/Assemblies/Fusion.Runtime.dll") &&
                              File.Exists("Assets/Photon/PhotonLibs/netstandard2.0/Photon3Unity3D.dll");

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            EditorApplication.delayCall += () =>
            {
                EnableDependencies();
                if (!Application.isBatchMode && !SessionState.GetBool("Sequor.SetupShown", false))
                {
                    SessionState.SetBool("Sequor.SetupShown", true);
                    if (!Configured) ShowWindow();
                }
            };
        }

        // Unity keeps compiler symbols separately for each build target.
        static void EnableDependencies()
        {
            if (!OpenCv || !Fusion) return;
            var group = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
            var target = NamedBuildTarget.FromBuildTargetGroup(group);
            PlayerSettings.GetScriptingDefineSymbols(target, out string[] symbols);
            var required = new[] { Symbol, "FUSION_WEAVER", "FUSION2" };
            if (required.Except(symbols).Any())
                PlayerSettings.SetScriptingDefineSymbols(target, symbols.Union(required).ToArray());
        }

        static bool Valid(string value) => Guid.TryParse(value, out var id) && id != Guid.Empty;
        internal static bool Configured
        {
            get
            {
#if SEQUOR_SDK
                return OpenCv && Fusion && global::Fusion.Photon.Realtime.PhotonAppSettings.TryGetGlobal(out var settings)
                    && Valid(settings.AppSettings.AppIdFusion);
#else
                return false;
#endif
            }
        }

#if SEQUOR_SDK
        internal static void SaveAppId(string value)
        {
            if (!Valid(value)) throw new ArgumentException("A Fusion App ID is required.");
            var settings = global::Fusion.Photon.Realtime.PhotonAppSettings.Global;
            settings.AppSettings.AppIdFusion = value.Trim();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
        }
#endif

        [MenuItem("Sequor/Setup")]
        static void ShowWindow()
        {
            var window = GetWindow<SequorSetup>("Sequor Setup");
            window.minSize = new Vector2(425, 335);
        }

        void OnGUI()
        {
            GUILayout.Space(10);
            GUILayout.Label("Sequor  /  Meta Quest 3", EditorStyles.boldLabel);
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
                GUILayout.Button("Switch to Android"))
                EditorUserBuildSettings.SwitchActiveBuildTargetAsync(BuildTargetGroup.Android, BuildTarget.Android);

            GUILayout.Space(10);
            GUILayout.Label(OpenCv ? "OpenCV for Unity installed" : "1. Import OpenCV for Unity 3.0.3", EditorStyles.boldLabel);
            if (!OpenCv)
            {
                if (GUILayout.Button("Open Unity Asset Store")) Application.OpenURL(OpenCvUrl);
                if (GUILayout.Button("Open Package Manager")) UnityEditor.PackageManager.UI.Window.Open("");
            }

            GUILayout.Space(10);
            GUILayout.Label(Fusion ? "Photon Fusion installed" : "2. Install Photon Fusion 2.0.12", EditorStyles.boldLabel);
            if (!Fusion)
            {
                if (GUILayout.Button("Download Fusion 2.0.12 (build 1861) from Photon")) Application.OpenURL(FusionUrl);
                if (GUILayout.Button("Import downloaded Fusion package"))
                {
                    var path = EditorUtility.OpenFilePanel("Choose the Photon Fusion SDK", "", "unitypackage");
                    if (!string.IsNullOrEmpty(path)) AssetDatabase.ImportPackage(path, true);
                }
            }
            GUILayout.Space(10);
            GUILayout.Label("3. Fusion App ID", EditorStyles.boldLabel);
            if (GUILayout.Button("Open Photon Dashboard")) Application.OpenURL(Dashboard);
#if SEQUOR_SDK
            if (Configured) EditorGUILayout.HelpBox("Fusion App ID saved in local Photon settings.", MessageType.Info);
            appId = EditorGUILayout.TextField("New Fusion App ID", appId);
            using (new EditorGUI.DisabledScope(!Valid(appId)))
            {
                if (GUILayout.Button("Save App ID"))
                {
                    SaveAppId(appId);
                    appId = "";
                }
            }
            using (new EditorGUI.DisabledScope(!Configured))
            {
                if (GUILayout.Button("Open Sequor scene") && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    EditorSceneManager.OpenScene(ScenePath);
            }
#else
            EditorGUILayout.HelpBox("Import both SDKs and wait for Unity to finish compiling.", MessageType.Info);
            if (OpenCv && Fusion && GUILayout.Button("Refresh setup")) EnableDependencies();
#endif
        }
    }

    public sealed class SequorBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;
        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android || !SequorSetup.Configured)
                throw new BuildFailedException("Open Sequor > Setup and finish Android, SDK and Fusion App ID setup.");
            if (!EditorBuildSettings.scenes.Any(s => s.enabled && s.path == SequorSetup.ScenePath))
                throw new BuildFailedException("Enable the Sequor scene in Build Profiles.");
        }
    }
}
