using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace MobilePublisher
{
    internal static class Transfer
    {
        static string FindGh()
        {
            string name = Path.DirectorySeparatorChar == '\\' ? "gh.exe" : "gh";
            return (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator).Where(Path.IsPathRooted)
                .Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
        }

        public static bool HasClient => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("UMP_GITHUB_TOKEN"))
            || FindGh() != null;

        private static string Command(string exe, string args, string workingDirectory, string failure)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) throw new IOException(failure);
            var info = new ProcessStartInfo(exe, args) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = workingDirectory
            };
            info.EnvironmentVariables.Remove("UMP_GITHUB_TOKEN");
            using (var child = Process.Start(info))
            {
                var output = child.StandardOutput.ReadToEndAsync();
                var error = child.StandardError.ReadToEndAsync();
                if (!child.WaitForExit(args.StartsWith("auth") ? 30000 : 1800000))
                {
                    child.Kill();
                    throw new TimeoutException(failure);
                }
                Task.WaitAll(output, error);
                if (child.ExitCode != 0) throw new IOException(failure);
                return output.Result.Trim();
            }
        }

        public static string Token()
        {
            string token = Environment.GetEnvironmentVariable("UMP_GITHUB_TOKEN");
            if (string.IsNullOrWhiteSpace(token))
                token = Command(FindGh(), "auth token --hostname github.com", Path.GetTempPath(),
                    "GitHub CLI authentication failed. Check gh auth status or set UMP_GITHUB_TOKEN.");
            if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Missing GitHub token.");
            return token.Trim();
        }

        // Reject obvious key material and links before archiving. Custom export scripts still need review.
        public static void InspectFolder(string root)
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked export folders are unsupported.");
            foreach (string path in Directory.EnumerateFileSystemEntries(root))
            {
                var attr = File.GetAttributes(path);
                string leaf = Path.GetFileName(path).ToLowerInvariant();
                string[] blocked = { ".p12", ".p8", ".key", ".pem", ".pfx", ".jks", ".keystore", ".mobileprovision" };
                if ((attr & FileAttributes.ReparsePoint) != 0 || leaf == ".git" || leaf == ".env" ||
                    leaf.StartsWith(".env.") || blocked.Contains(Path.GetExtension(leaf)))
                    throw new IOException("Remove keys, environment files, source control data and links from the export.");
                if ((attr & FileAttributes.Directory) != 0) InspectFolder(path);
            }
        }

        public static string Pack(ReleasePlan plan)
        {
            if (plan.Target == Platform.Android) return plan.Player;
            InspectFolder(plan.Player);
            string tar = Path.DirectorySeparatorChar == '\\'
                ? Path.Combine(Environment.SystemDirectory, "tar.exe") : "/usr/bin/tar";
            string name = "export-" + Guid.NewGuid().ToString("N") + ".tar.gz";
            string output = Path.Combine(plan.OutputDir, name);
            try
            {
                Command(tar, "-czf " + name + " -C Xcode .", plan.OutputDir,
                    "Cannot pack Xcode. Check system tar and available disk space.");
                return output;
            }
            catch
            {
                File.Delete(output);
                throw;
            }
        }

        public static string Digest(Stream stream)
        {
            if (stream.Length <= 0 || stream.Length >= 2147483648L)
                throw new IOException("GitHub transfer requires a nonempty file under 2 GiB.");
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(stream);
                stream.Position = 0;
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
