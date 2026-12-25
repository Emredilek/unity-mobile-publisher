using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MobilePublisher
{
    internal enum Platform { Other, Android, IOS }
    internal enum Delivery { Local, Verify, Upload }

    internal sealed class ReleasePlan
    {
        public Platform Target;
        public Delivery Mode;
        public string Version, Build, Identifier, Repository, Root;
        public string[] Scenes;
        public bool CanBuild, SignedAndroid, Busy, HasToken, Reuse;
        public bool Remote => Mode != Delivery.Local;
        public string Key => Target == Platform.IOS ? "ios" : "android";
        public string Destination => Mode == Delivery.Local ? "Local disk" :
            Mode == Delivery.Verify ? "Private signing check" :
            Target == Platform.IOS ? "TestFlight" : "Google Play internal testing";
        public string OutputDir => Path.Combine(Root, Key, Identifier, Build);
        public string Player => Path.Combine(OutputDir, Target == Platform.IOS ? "Xcode" : "game.aab");

        public static bool ValidRepo(string value)
        {
            return value != null && Regex.IsMatch(value,
                @"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,99}\z")
                && !value.EndsWith(".git", StringComparison.OrdinalIgnoreCase);
        }

        public bool ValidId => Identifier != null && Identifier.Length <= 255 &&
            Regex.IsMatch(Identifier, Target == Platform.IOS
                ? @"\A[A-Za-z0-9][A-Za-z0-9-]*(\.[A-Za-z0-9][A-Za-z0-9-]*)+\z"
                : @"\A[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+\z");

        public static bool ValidBuild(string number)
        {
            return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                && n > 0 && n <= 2100000000 && number[0] != '0';
        }

        // Count existing folders as reserved, even after an interrupted build.
        public string Next(string current, string previous)
        {
            long floor = 0;
            foreach (var candidate in new[] { current, previous })
                if (ValidBuild(candidate)) floor = Math.Max(floor, long.Parse(candidate, CultureInfo.InvariantCulture));
            if (ValidId)
            {
                string parent = Path.Combine(Root, Key, Identifier);
                if (Directory.Exists(parent))
                    foreach (string path in Directory.EnumerateDirectories(parent))
                    {
                        string n = Path.GetFileName(path);
                        if (ValidBuild(n)) floor = Math.Max(floor, long.Parse(n, CultureInfo.InvariantCulture));
                    }
            }
            return (floor + 1).ToString(CultureInfo.InvariantCulture);
        }

        public IEnumerable<string> Problems()
        {
            if (Busy) yield return "Wait for Unity to finish compiling, importing or playing.";
            if (Target == Platform.Other) yield return "Select Android or iOS in File > Build Profiles.";
            else if (!CanBuild) yield return "Install build support for the active platform in Unity Hub.";
            if (Scenes == null || Scenes.Length == 0) yield return "Enable at least one scene in Build Profiles.";
            else if (Scenes.Any(p => !File.Exists(p))) yield return "Fix missing scenes in the active scene list.";
            if (!ValidId) yield return "Set a valid application identifier in Player Settings.";
            if (Version == null || !Regex.IsMatch(Version, @"\A[0-9]+(\.[0-9]+){2}\z"))
                yield return "Enter a three-part release version, for example 1.2.0.";
            if (!ValidBuild(Build)) yield return "Build must be a whole number from 1 to 2100000000.";
            else if (ValidId && Reuse && (!Remote || !(Target == Platform.IOS ? Directory.Exists(Player) : File.Exists(Player))))
                yield return "The previous build is unavailable for transfer.";
            else if (ValidId && !Reuse && (Directory.Exists(OutputDir) || File.Exists(OutputDir)))
                yield return "That output already exists. Choose Next or change the build number.";
            if (Target == Platform.Android && Remote && !SignedAndroid)
                yield return "Configure the custom upload keystore, alias and both passwords in Publishing Settings.";
            if (Remote && !ValidRepo(Repository)) yield return "Enter a private repository as owner/name.";
            if (Remote && !HasToken) yield return "Set UMP_GITHUB_TOKEN before starting Unity or sign in with GitHub CLI.";
        }
    }
}
