using System;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace MobilePublisher
{
    internal static class MobileBuild
    {
        public static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "MobilePublisher"));
        public static string Pref => "MobilePublisher." + Hash128.Compute(Application.dataPath) + ".";
        static string Counter(ReleasePlan plan) => Pref + plan.Key + "." + plan.Identifier;

        public static ReleasePlan Inspect()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            bool apple = target == BuildTarget.iOS;
            bool android = target == BuildTarget.Android;
            var id = apple ? PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.iOS)
                : android ? PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android) : "";
            return new ReleasePlan
            {
                Target = apple ? Platform.IOS : android ? Platform.Android : Platform.Other,
                CanBuild = (apple || android) && BuildPipeline.IsBuildTargetSupported(
                    apple ? BuildTargetGroup.iOS : BuildTargetGroup.Android, target),
                Root = Root, Identifier = id, Version = PlayerSettings.bundleVersion,
                Scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                Busy = EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                    EditorApplication.isUpdating || BuildPipeline.isBuildingPlayer,
                SignedAndroid = android && PlayerSettings.Android.useCustomKeystore &&
                    !string.IsNullOrEmpty(PlayerSettings.Android.keystoreName) &&
                    !string.IsNullOrEmpty(PlayerSettings.Android.keyaliasName) &&
                    !string.IsNullOrEmpty(PlayerSettings.Android.keystorePass) &&
                    !string.IsNullOrEmpty(PlayerSettings.Android.keyaliasPass)
            };
        }

        public static string Next(ReleasePlan plan) => plan.Next(
            plan.Target == Platform.IOS ? PlayerSettings.iOS.buildNumber :
            PlayerSettings.Android.bundleVersionCode.ToString(CultureInfo.InvariantCulture),
            EditorPrefs.GetInt(Counter(plan), 0).ToString(CultureInfo.InvariantCulture));

        public static void Build(ReleasePlan plan)
        {
            var issue = plan.Problems().FirstOrDefault();
            if (issue != null) throw new InvalidOperationException(issue);
            bool android = plan.Target == Platform.Android;
            var target = android ? BuildTarget.Android : BuildTarget.iOS;
            if (EditorUserBuildSettings.activeBuildTarget != target)
                throw new InvalidOperationException("Target changed. Refresh the release plan.");
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                throw new OperationCanceledException("Build cancelled.");
            Directory.CreateDirectory(plan.OutputDir);
            var oldVersion = PlayerSettings.bundleVersion;
            var oldIos = PlayerSettings.iOS.buildNumber;
            var oldCode = PlayerSettings.Android.bundleVersionCode;
            bool oldBundle = EditorUserBuildSettings.buildAppBundle;
            bool oldExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            var oldDevice = PlayerSettings.iOS.sdkVersion;
            try
            {
                PlayerSettings.bundleVersion = plan.Version;
                if (android)
                {
                    PlayerSettings.Android.bundleVersionCode = int.Parse(plan.Build, CultureInfo.InvariantCulture);
                    EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                    EditorUserBuildSettings.buildAppBundle = true;
                }
                else
                {
                    PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
                    PlayerSettings.iOS.buildNumber = plan.Build;
                }
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    target = target, scenes = plan.Scenes, locationPathName = plan.Player,
                    options = BuildOptions.None
                });
                if (report == null || report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException("Build failed or stopped. See the Unity Console.");
                if (android ? !File.Exists(plan.Player) :
                    !File.Exists(Path.Combine(plan.Player, "Unity-iPhone.xcodeproj", "project.pbxproj")))
                    throw new IOException("Unity did not create the requested AAB or Xcode project.");
                int built = int.Parse(plan.Build, CultureInfo.InvariantCulture);
                EditorPrefs.SetInt(Counter(plan), Math.Max(built, EditorPrefs.GetInt(Counter(plan), 0)));
            }
            finally
            {
                PlayerSettings.bundleVersion = oldVersion;
                if (android)
                {
                    PlayerSettings.Android.bundleVersionCode = oldCode;
                    EditorUserBuildSettings.buildAppBundle = oldBundle;
                    EditorUserBuildSettings.exportAsGoogleAndroidProject = oldExport;
                }
                else
                {
                    PlayerSettings.iOS.buildNumber = oldIos;
                    PlayerSettings.iOS.sdkVersion = oldDevice;
                }
            }
        }
    }
}
